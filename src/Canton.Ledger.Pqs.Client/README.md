# Canton.Ledger.Pqs.Client

Type-safe query client for the Canton Participant Query Store (PQS), part of the [Canton .NET SDK](https://github.com/peacefulstudio/canton-dotnet-sdk). Provides expression-based, SQL-injection-safe queries over active Daml contracts via PostgreSQL.

## Overview

PQS exposes the ledger state as a PostgreSQL database. This package provides a strongly-typed client that queries active contracts using the generated Daml C# bindings. Filter field names are derived from expressions against those bindings, and values are always parameterized — eliminating SQL injection by construction.

The query surface itself — `IPqsClient`, the `Filter`/`PqsFilter` DSL, `PqsPage` and `InterfaceContract<TInterface, TView>` — is declared in `Canton.Ledger.Abstractions`, so code written against `IPqsClient` (and the `FakePqsClient` in `Canton.Ledger.Testing`) needs no PostgreSQL dependency. This package supplies `PqsClient`, the Npgsql-backed implementation, plus its options, health check and DI wiring.

`Filter` builds a transport-neutral predicate tree in `Canton.Ledger.Abstractions`; this package renders it to parameterized SQL. `FakePqsClient` evaluates the same tree in memory. Upgrade `Canton.Ledger.Pqs.Client` and `Canton.Ledger.Abstractions` together: an older `Canton.Ledger.Pqs.Client` next to a newer `Canton.Ledger.Abstractions` raises `MissingMethodException` on its first filtered query.

## Installation

```bash
dotnet add package Canton.Ledger.Pqs.Client --version 0.8.4
```

## Usage

### Basic Setup

The client is entered through dependency injection: register it on an `IServiceCollection`, then
resolve `IPqsClient`. The container binds and validates `PqsClientOptions` at startup and picks up a
registered `NpgsqlDataSource` when one is present.

```csharp
using Canton.Ledger.Abstractions;
using Canton.Ledger.Pqs.Client;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddPqsClient(options =>
    options.ConnectionString = "Host=localhost;Database=pqs;Username=pqs;Password=pqs");

await using var provider = services.BuildServiceProvider();
var pqsClient = provider.GetRequiredService<IPqsClient>();
```

### Querying All Active Contracts

```csharp
// Using generated template types from Daml.Codegen.CSharp
var agreements = await pqsClient.QueryAsync<Agreement>();
```

### Querying with Filters

```csharp
// Single field equality
var active = await pqsClient.QueryAsync<Agreement>(
    Filter.Field<Agreement>(a => a.Status, "Active"));

// OR condition
var myAgreements = await pqsClient.QueryAsync<Agreement>(
    Filter.Or(
        Filter.Field<Agreement>(a => a.Initiator, partyId),
        Filter.Field<Agreement>(a => a.Counterparty, partyId)));

// AND condition
var myActive = await pqsClient.QueryAsync<Agreement>(
    Filter.And(
        Filter.Field<Agreement>(a => a.Status, "Active"),
        Filter.Or(
            Filter.Field<Agreement>(a => a.Initiator, partyId),
            Filter.Field<Agreement>(a => a.Counterparty, partyId))));
```

`Filter.Field` parses its value as the field's Daml type, so `"42.5"` matches a `Numeric` stored as
`42.5000000000`, and its selector may reach into nested records (`a => a.Terms.Currency`).

`Filter.Where` translates a C# predicate over the generated bindings into parameterized SQL, typed by
each field's Daml type. It supports comparisons (`<`, `>=`, … on `Int64`, `Numeric`, `Date` and `Time`),
nested records, `Optional`, `List`, `Map`/`TextMap` and variant navigation, and `&&` / `||` / `!`:

```csharp
var large = await pqsClient.QueryAsync<Agreement>(
    Filter.Where<Agreement>(a =>
        a.Amount >= 1000m
        && a.Terms.Expiry < cutoff
        && a.Note != null
        && a.Tags.Contains("priority")
        && a.Limits["daily"] > 10
        && a.State is AgreementState.Accepted));
```

`==` and `!=` also work on an `Optional` enum field (`o => o.MaybeSide == Side.Buy`), where `!=` still matches a row whose field is `None`.
A predicate that reaches a member of a type the code generator did not emit, such as `string.Length`, a collection's `Count` or `Party.Value`, throws `ArgumentException` ("Unsupported expression in a PQS filter"), like every other unsupported construct.

### Fetching a Single Contract

```csharp
// By filter (returns first match or null)
var contract = await pqsClient.QueryOneAsync<Agreement>(
    Filter.Field<Agreement>(a => a.Initiator, partyId));

// By contract ID
var byId = await pqsClient.FetchByIdAsync<Agreement>(contractId);

// Check existence
var exists = await pqsClient.ExistsAsync<Agreement>(contractId);
```

### Dependency Injection

The recommended DI lifetime is **Singleton** — `PqsClient` holds only configuration state and relies on Npgsql's built-in connection pooling for database connections.

```csharp
// Using the extension method (recommended)
services.AddPqsClient(configuration.GetSection("Canton:Pqs"));

// Or using an action delegate
services.AddPqsClient(options =>
{
    options.ConnectionString = "Host=localhost;Database=pqs";
});

// Health check (probes the registered NpgsqlDataSource when there is one, otherwise the connection string)
services.AddHealthChecks().AddPqsClient(tags: ["database", "ready"]);
```

### OpenTelemetry Tracing

`Canton.Ledger.OpenTelemetry` registers every Canton client source at once:

```csharp
tracing.AddCantonLedgerInstrumentation();
```

To register this source by hand, take the name from `Canton.Ledger.Kernel` — no reference to this package required:

```csharp
tracing.AddSource(LedgerActivitySourceNames.PqsClient);
```

### Payload Decoding

Each row's `payload` is decoded with the generated Daml-LF JSON reader, so Daml variants, optionals and numerics need no serializer configuration, and the payload-returning methods require a generated template type (`where T : ITemplate, IDamlRecord<T>`).

Decoding is strict:

- PQS documents Daml `Numeric` and `Int64` as JSON strings by default, and `--target-encoding-numericasstring` / `--target-encoding-int64asstring` change that default. A bare JSON number where an `Int64` or `Numeric` is expected is refused.
- PQS stores nullable fields as JSON nulls by default. A payload that omits the key of a Daml `Optional` field, as `--target-encoding-excludenulls` does, decodes that field as `None`; a payload that omits any other field's key fails to decode with an error naming the field.
- A row over 16 MiB, 100,000 JSON nodes or nesting depth 128 fails to decode. These limits are not configurable.
- One query may read at most 64 × 1024 × 1024 characters, counting every row's contract id and payload. This limit is not configurable either.

A row that cannot be decoded throws `JsonException`.

A query whose result is larger than the limit throws `ResponseTooLargeException` and returns nothing. Read a larger set in pages with `PqsPage`; each page is one query with its own budget. Paging by offset reads the active set as it is at each call, so pages taken while contracts are created or archived are not one consistent snapshot.

## Related Packages

- `Canton.Ledger.Abstractions` - declares `IPqsClient`, `Filter`/`PqsFilter`, `PqsPage` and `InterfaceContract<TInterface, TView>`
- `Canton.Ledger.Testing` - `FakePqsClient`, an in-memory `IPqsClient` for unit tests
- `Canton.Ledger.Grpc.Client` - gRPC client for command submission
- `Daml.Runtime` - Runtime types for generated Daml contracts
- `Daml.Codegen.CSharp` - Code generator for Daml contracts

## Trademarks

Canton and Daml are registered trademarks of Digital Asset (Switzerland) GmbH. Digital Asset is not affiliated with, and has not sponsored or endorsed, this SDK.
