# Canton.Ledger.OpenTelemetry

Opt-in OpenTelemetry wiring for the Canton Ledger API clients in the [Canton .NET SDK](https://github.com/peacefulstudio/canton-dotnet-sdk). The gRPC (`Canton.Ledger.Grpc.Client`), JSON (`Canton.Ledger.Rest.Client`), and PQS (`Canton.Ledger.Pqs.Client`) clients emit only BCL `System.Diagnostics.Activity` spans and take no OpenTelemetry dependency — this package is the only assembly in the SDK that references the OpenTelemetry SDK, and a consumer who never references it pays no OpenTelemetry cost at all.

The source names come from `Canton.Ledger.Kernel`, which is this package's only project dependency: enabling tracing never drags a concrete client assembly — or its transport stack — into a host that does not use it.

## Installation

```bash
dotnet add package Canton.Ledger.OpenTelemetry --version 0.8.4
```

## Key Types

| Type | Purpose |
|------|---------|
| `OpenTelemetry.Trace.CantonLedgerTracerProviderBuilderExtensions.AddCantonLedgerInstrumentation()` | `TracerProviderBuilder` extension registering the `LedgerClient`/`AdminClient`/`RestLedgerClient`/`RestAdminClient`/`PqsClient` `ActivitySource`s plus Npgsql's own `"Npgsql"` `ActivitySource` |

## Usage

```csharp
using OpenTelemetry.Trace;

using var tracerProvider = Sdk.CreateTracerProviderBuilder()
    .AddCantonLedgerInstrumentation()
    .AddOtlpExporter()
    .Build();
```

`AddCantonLedgerInstrumentation()` is equivalent to:

```csharp
builder.AddSource([.. LedgerActivitySourceNames.All, "Npgsql"]);
```

`"Npgsql"` is the `ActivitySource` name Npgsql itself starts from (`NpgsqlActivitySource` in Npgsql 10.0.3) — this package registers the name directly rather than taking a dependency on the `Npgsql.OpenTelemetry` package, whose `AddNpgsql()` does the same `AddSource("Npgsql")` and nothing else.

W3C trace-context propagation needs no extra code: the BCL `SocketsHttpHandler` injects `traceparent`/`tracestate` on every outgoing HTTP request once a sampled `Activity` is current, and `Grpc.Net.Client` rides `HttpClient`, so gRPC calls carry it too. Enabling tracing on the sources above is what makes the client spans recorded (and therefore propagated); PostgreSQL is a trace leaf — Npgsql emits a span but propagates no context further downstream.

## Attributes

Client spans carry OpenTelemetry semantic-convention attributes (`rpc.system`, `rpc.service`, `rpc.method`, `http.request.method`, `http.response.status_code`, `url.full`, `url.template`, `server.address`, `server.port`, `error.type`) plus three custom buckets: `daml.*` for Daml-LF source concepts (`daml.template_id`, `daml.choice`, `daml.contract_id`, `daml.package_id`, `daml.error_id`, `daml.error_category`, `daml.error_metadata.<key>`) and `canton.*` for Ledger-API/operational concepts (`canton.offset`, `canton.from_offset`, `canton.submitter.act_as`/`read_as`, `canton.party_id`, `canton.participant_id`, `canton.party_id_hint`, `canton.user_id`, `canton.submission_id`, `canton.update_id`, `canton.traffic_cost_bytes`, `canton.pqs.result_count`), and `retry.*` on the retry pipeline's own spans (`retry.attempt`, `retry.delay_ms`).

The party, contract and user identifiers among them — `canton.submitter.act_as`, `canton.submitter.read_as`, `canton.party_id`, `canton.party_id_hint`, `daml.contract_id`, the `daml.error_metadata.<key>` tags and `canton.user_id` — are **off by default**: anyone with read access to a tracing backend would otherwise see who transacted on which contract and whom the participant administers. The same setting keeps the party and user ids out of the admin clients' `Party allocated`, `User created`, `Rights granted` and `Rights revoked` log lines. A host whose backend is trusted with that data opts in on the gRPC client's options:

```csharp
services.AddLedgerClient(options =>
{
    options.GrpcAddress = "https://participant.example:5001";
    options.EmitPartyAndContractSpanTags = true;
});
```

or `Canton:Ledger:EmitPartyAndContractSpanTags` set to `true` in configuration. With the setting off, a failed call's span status, its `Submit failed` warning and the completion and subscribe stream-failure warnings carry the gRPC status code (`Unavailable`) instead of the server's status detail, which can name a party or contract. Whatever the setting, the gRPC client's choice-exercise logs carry the contract id only at `Debug`. The JSON client has the same switch, `RestLedgerClientOptions.EmitPartyAndContractSpanTags`, bound from `EmitPartyAndContractSpanTags` in the section passed to `AddRestLedgerClient`: it controls `canton.user_id` on admin spans, `daml.contract_id` and the `daml.error_metadata.<key>` tags on command spans, and the ids in the admin log lines, and with it off a failed admin call's span status carries the HTTP status code (`404`) instead of the server's message. Whatever the setting, the JSON client's `url.full` never carries the request's query string or user info, since a query such as `?party=` names a party, and for a request to a route such as `/v2/parties/{party}` or `/v2/users/{userId}` it carries the route template in place of the concrete id, with the same template on `url.template`.

Every one of those custom names is a constant on `Canton.Ledger.Kernel.Telemetry.LedgerActivityTagNames`, with `All` over the whole set — name one from there rather than retyping it into a dashboard query, a sampling rule or a redaction filter.

Telemetry shape is pre-1.0 and may change between releases.

## Trademarks

Canton and Daml are registered trademarks of Digital Asset (Switzerland) GmbH. Digital Asset is not affiliated with, and has not sponsored or endorsed, this SDK.
