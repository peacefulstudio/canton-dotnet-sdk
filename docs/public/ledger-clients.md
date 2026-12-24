# Ledger clients

What the `Canton.Ledger.*` client libraries offer and how to use them: ledger and admin clients, PQS, generated types and authentication.

Back to the [README](../../README.md).

## Client Features

### Ledger Client (`Canton.Ledger.Grpc.Client`, `Canton.Ledger.Rest.Client`)
- Create contracts from generated Daml template types
- Exercise choices on contracts
- Submit batched commands atomically
- Stream transactions and active-contract snapshots as typed events
- Read a contract's disclosure by id (`GetDisclosureAsync<T>`) to attach it to a submission
- Convert a synchronizer's record time to a ledger offset (`ConvertRecordTimeToOffsetAsync`)
- Look up the transaction and the completions of an externally signed submission by its prepared transaction hash (`GetUpdateByHashAsync`, `GetCompletionByHashAsync`)
- Read the JSON Web Keys a participant holds for a party on a synchronizer (`GetJwksAsync`)
- One failure contract on both transports: `LedgerOperationException` from throwing calls, `ExerciseOutcome<T>` from `Try*` calls, a terminal `StreamError` from streams
- Full async/await support
- Typed gRPC coverage of every Ledger API RPC except the three of the experimental `PartyManagementAlphaService` (`GeneratePartyTopologyUpdate`, `AuthorizePartyUpdate`, `GetAddPartyStatus`), which stay reachable through the raw stubs

### Admin Client (`Canton.Ledger.Grpc.Client`, `Canton.Ledger.Rest.Client`)
- Allocate and manage parties
- Create and manage users
- Grant and revoke user rights

### PQS Client (`Canton.Ledger.Pqs.Client`)
- Query active contracts by template type
- Type-safe filters using C# expressions — field names derived from generated bindings
- Parameterized SQL queries — no SQL injection by construction
- Composable `Filter.Or` / `Filter.And` combinators
- OpenTelemetry tracing via `ActivitySource`

The PQS client is tested against PQS 3.7.0, built for Canton 3.7, reading a Canton 3.7 participant.

### Client kernel (`Canton.Ledger.Kernel`)
- `Authentication`: OAuth2 client-credentials flow with thread-safe TTL token caching and automatic refresh
- Static token and unauthenticated modes behind a single `ITokenProvider` abstraction
- `IServiceCollection` integration with options validation at startup
- `Telemetry`: the shared `ActivitySource` naming convention; `Resilience`: the opt-in Polly retry pipeline

## Ledger Client Usage

The clients are entered through dependency injection: register them on an `IServiceCollection`, then
resolve the transport-neutral `ICantonLedgerClient` and `IAdminClient`. The container owns the gRPC
channel and the client lifetime, binds and validates `LedgerClientOptions` at startup, and injects
whichever `ITokenProvider` is registered.

```csharp
using Canton.Ledger.Abstractions;
using Canton.Ledger.Grpc.Client;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Microsoft.Extensions.DependencyInjection;
using IouContract = Iou.Iou;

var services = new ServiceCollection();
services.AddLedgerClient(options => options.GrpcAddress = "https://localhost:5001");
services.AddAdminClient(options => options.GrpcAddress = "https://localhost:5001");

await using var provider = services.BuildServiceProvider();
var ledgerClient = provider.GetRequiredService<ICantonLedgerClient>();
var adminClient = provider.GetRequiredService<IAdminClient>();

var party = await adminClient.AllocatePartyAsync("alice");
var submitter = party.Party;

var outcome = await ledgerClient.TryCreateAsync(
    new IouContract(Issuer: submitter, Owner: submitter, Currency: "USD", Amount: 100m),
    submitter);

var contractId = outcome switch
{
    ExerciseOutcome<ContractId<IouContract>>.One ok => ok.Result,
    ExerciseOutcome<ContractId<IouContract>>.DamlError err => throw new InvalidOperationException(err.ErrorId),
    _ => throw new InvalidOperationException(outcome.GetType().Name),
};
```

`TryCreateAsync(payload, submitter)` is the client's own method and works for any template;
the generated `TryCreateAsync(payload)` overload from the [generated code example](codegen.md#generated-code-example) derives
the submitter for you. A host that reads its settings from configuration can register both
clients and their authentication in one call with `services.AddCantonLedger(configuration)`,
which reads the `Canton:Ledger` and `Canton:Auth` sections; with no `ITokenProvider` registered
the clients run unauthenticated, which suits a local participant with open access.

## Handling Failures

The gRPC and JSON Ledger API clients report failure the same way, so code written against `ICantonLedgerClient` handles both without a transport-specific `catch`:

- A throwing call raises `LedgerOperationException` carrying the participant's `Category`, `ErrorId` and `Metadata`, the transport's `Status` and the original exception as `InnerException`. It is never `RpcException`, `HttpRequestException` or `TaskCanceledException`.
- A `Try*` call returns an `ExerciseOutcome<T>`; a stream ends with a terminal `StreamError`.
- Only your own `CancellationToken` surfaces as `OperationCanceledException`.
- A failing `ITokenProvider` is inside that contract on both transports. A provider that throws, returns a blank token or, over the JSON Ledger API, outlasts the call's timeout before anything was sent means the participant received nothing: a throwing call raises `LedgerOperationException` with `TransportStatus.NoResponse` and `CommitState.NotCommitted`, a `Try*` call returns `InfraError`, and a stream ends with a terminal `StreamError`. Each carries a `TokenAcquisitionException` whose `InnerException` is what your provider raised, so look for that type to tell an authentication failure from a participant failure. A token that cannot be fetched for a retry, after an earlier attempt went out and failed, reports that earlier attempt's failure instead. Retry does not retry a token failure, and `ClientCredentialsProvider` cools down after one: calls made within a window that starts at 500 ms and doubles to 30 s, each window shortened by a random amount of up to half its length, fail at once with the same `TokenAcquisitionException`, without calling the identity provider (`ClientCredentialsOptions.TokenFailureCooldown` tunes or disables it). The cooldown never re-sends a ledger call or a token request.

`CommitState` says whether retrying is safe: `NotCommitted` for a failed read and for most rejected writes, `Committed` when the ledger already applied the command (a `DUPLICATE_COMMAND` rejection, unless its `accepted` metadata is `"false"`), and `Unknown` when a write may have reached the participant without an answer, including a `SUBMISSION_ALREADY_IN_FLIGHT` rejection and one whose category leaves the request state unknown.

A write that the opt-in `Retry` pipeline re-sent after a transient failure is `Unknown` unless the participant answered `DUPLICATE_COMMAND`: the first attempt may have committed before its response was lost, and a rejection of the retry does not say otherwise. A consuming exercise whose first attempt committed comes back from the retry as `CONTRACT_NOT_FOUND`, which would otherwise look like a command that never ran. A throwing call reports it as `LedgerOperationException` with `CommitState.Unknown`; a `Try*` call returns `InfraError`, which keeps the rejection's status, category and message but not its error id or metadata. A read is `NotCommitted` whatever happened.

When a write fails with `CommitState.Unknown`, do not resubmit it. `LedgerOperationException.CommandId` names the command id of the failed write, including an id the SDK minted for you, and every `ExerciseOutcome<T>` a `Try*` call returns carries the id in `CommandId`. Look that id up on the completion stream (`CompletionStreamAsync`) to learn whether the command committed: a resubmitted consuming exercise that already committed is rejected with `CONTRACT_NOT_FOUND`, not deduplicated.

```csharp
using Daml.Ledger.Abstractions;
using Daml.Ledger.Abstractions.Extensions;

try
{
    await ledgerClient.ExerciseAsync(command, owner);
}
catch (LedgerOperationException ex) when (ex.CommitState == CommitState.NotCommitted)
{
    Console.WriteLine($"Rejected with {ex.Category}; safe to retry");
}
```

## Streams and Retry

The opt-in `Retry` option treats a stream differently on each transport.

- **gRPC:** a stream is never retried. A transient fault such as a participant restart ends it with a terminal `StreamError`, and you resume by reopening from the last offset you persisted.
- **JSON Ledger API:** a followed read is a series of bounded windows, each a `POST` that starts after the last offset the previous window delivered. With `Retry:Enabled`, a window request whose connection is refused, reset or fails DNS before any response is re-sent unchanged, with the same begin offset, so you see neither a gap nor a repeat and a brief participant restart can pass unnoticed. Every other failure ends the stream with a terminal `StreamError`, as on gRPC: a body that stalls, is cut off or exceeds `MaxResponseBodyBytes`, a participant that answers with a status code such as `503` (a response, not a transport failure), a failing token provider, and the named `HttpClient`'s own `Timeout` (100 seconds unless the host changes it), which is the only bound on a window that never answers and is not retried. The `Timeout` option does not apply to stream windows.

So the same participant restart can end a gRPC stream and go unnoticed on the JSON Ledger API with retries enabled. Code that must behave the same on both transports reopens from its last persisted offset on any terminal `StreamError`, whatever the transport.

## Reading a Disclosure

`GetDisclosureAsync<T>(contractId, submitter)` returns the data that discloses a contract explicitly, or `null` when the participant answers `CONTRACT_EVENTS_NOT_FOUND`: the submitter cannot see the contract, it does not exist or it is archived. Any other not-found rejection, such as `UNSUPPORTED_CONTRACT_ID`, throws `LedgerOperationException`. `T` may be a template or an interface:

```csharp
var disclosure = await ledgerClient.GetDisclosureAsync(contractId, owner);

if (disclosure is not null)
{
    var submission = baseSubmission.WithDisclosedContracts(disclosure);
}
```

## PQS Client Usage

```csharp
using Canton.Ledger.Abstractions;
using Canton.Ledger.Pqs.Client;
using Daml.Runtime.Contracts;
using Microsoft.Extensions.DependencyInjection;
using IouContract = Iou.Iou;

var services = new ServiceCollection();
services.AddPqsClient(options =>
    options.ConnectionString = "Host=localhost;Database=pqs;Username=pqs;Password=pqs");

await using var provider = services.BuildServiceProvider();
var pqsClient = provider.GetRequiredService<IPqsClient>();

// Query all active contracts of a template type
var ious = await pqsClient.QueryAsync<IouContract>();

// Query with type-safe filters — field names resolve from codegen [DamlField] metadata
var partyId = "party::alice";
var filtered = await pqsClient.QueryAsync<IouContract>(
    Filter.Or(
        Filter.Field<IouContract>(i => i.Issuer, partyId),
        Filter.Field<IouContract>(i => i.Owner, partyId)));

// Fetch a single contract by ID
var contractId = new ContractId<IouContract>("...");
var contract = await pqsClient.FetchByIdAsync<IouContract>(contractId);

// Check if a contract exists
var exists = await pqsClient.ExistsAsync<IouContract>(contractId);
```

`Filter.Where<T>(predicate)` accepts a richer C# predicate — comparisons, nested records,
`Optional`, list and map members, variants; the
[`Canton.Ledger.Pqs.Client` README](../../src/Canton.Ledger.Pqs.Client/README.md) lists what it
translates.

## Using Generated Types with the Clients

Templates generated by `dpm codegen-cs` (see [Generate Code](codegen.md#generate-code)) plug straight into the clients:

```csharp
using Canton.Ledger.Abstractions;
using Canton.Ledger.Grpc.Client;
using Canton.Ledger.Pqs.Client;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Microsoft.Extensions.DependencyInjection;
using IouContract = Iou.Iou;

var services = new ServiceCollection();
services.AddLedgerClient(options => options.GrpcAddress = "https://localhost:5001");
services.AddPqsClient(options =>
    options.ConnectionString = "Host=localhost;Database=pqs;Username=pqs;Password=pqs");

await using var provider = services.BuildServiceProvider();
var ledgerClient = provider.GetRequiredService<ICantonLedgerClient>();
var pqsClient = provider.GetRequiredService<IPqsClient>();

var owner = new Party("Alice::1234...");

// Create a contract from a generated template type
var iou = new IouContract(Issuer: owner, Owner: owner, Currency: "USD", Amount: 100m);
var createOutcome = await ledgerClient.TryCreateAsync(iou, owner);
var contractId = createOutcome switch
{
    ExerciseOutcome<ContractId<IouContract>>.One ok => ok.Result,
    _ => throw new InvalidOperationException(createOutcome.GetType().Name),
};

// Exercise a choice — ExerciseCommand.For takes the contract id, the choice name,
// and the encoded choice argument (a DamlValue, here a record via ToRecord()).
var command = ExerciseCommand.For(
    contractId,
    new ChoiceName("Transfer"),
    new IouContract.Transfer(NewOwner: new Party("Bob::5678...")).ToRecord());

var exerciseOutcome = await ledgerClient.TryExerciseAsync<ContractId<IouContract>>(command, owner);

// Query the same contracts via PQS
var owned = await pqsClient.QueryAsync<IouContract>(
    Filter.Field<IouContract>(i => i.Owner, owner.Value));
```

## Authentication

`Canton.Ledger.Kernel` ships as a dependency of `Canton.Ledger.Grpc.Client`, `Canton.Ledger.Rest.Client` and `Canton.Ledger.Pqs.Client`. Register an authentication provider explicitly; the built-in providers may be added before or after unauthenticated `AddLedgerClient` or `AddRestLedgerClient` registrations:

```csharp
using Canton.Ledger.Kernel.Authentication;

// OAuth2 client-credentials with automatic refresh and caching
services.AddCantonAuth(configuration.GetSection("Canton:Auth"));

// ...or a fixed token for short-lived processes
services.AddCantonStaticAuth("eyJ...");
```

```json
{
  "Canton": {
    "Auth": {
      "Domain": "my-tenant.eu.auth0.com",
      "ClientId": "my-client-id",
      "ClientSecret": "my-client-secret",
      "Audience": "https://daml.com/jwt/aud/participant/<participant-id>"
    }
  }
}
```

`Audience`, when set, must equal the participant's `target-audience`; by default Canton accepts `https://daml.com/jwt/aud/participant/<participant-id>`. Leave it unset only if your identity provider stamps that audience into the token itself.

When no `ITokenProvider` is registered, the clients run unauthenticated (`ITokenProvider.None`) and log a warning at construction. See the [`Canton.Ledger.Kernel` README](../../src/Canton.Ledger.Kernel/README.md) for the full options reference, including custom token endpoints (e.g. Keycloak).
