# Architecture Overview

This document describes how the Canton .NET SDK fits together: the code-generation pipeline that turns a Daml archive (`.dar`) into C# bindings, the `Daml.Runtime` library those bindings depend on, and the `Canton.Ledger.*` client packages that talk to a Canton participant node over gRPC or the JSON Ledger API, read contracts from the Participant Query Store (PQS) over PostgreSQL, trace every call with OpenTelemetry, and fake every client surface in tests.

## The big picture

The SDK lives in one repository, `canton-dotnet-sdk`, and every NuGet package in it ships under one version line, except `Splice.Api.Token.Registry.Client`, which carries the version of the Splice release its OpenAPI specs come from.

| Area | Packages |
|---|---|
| Codegen | `Daml.Codegen.CSharp.MSBuild` (generates at `dotnet build` time, bundling the .NET DAR decoder and the emitter), `dpm codegen-cs` (the same pipeline with a JVM decoder, distributed as an OCI bundle), `Daml.Codegen.CSharp` (emitter library), `Daml.Codegen.Intermediate` (the Intermediate DAR model), `Daml.Codegen.Testing.Conformance` (conformance corpus) |
| Runtime | `Daml.Runtime` (value, command and contract vocabulary), `Daml.Ledger.Abstractions` (`ILedgerClient` and its parts) |
| Ledger client | `Canton.Ledger.Abstractions` (neutral contract layer), `Canton.Ledger.Kernel` (authentication, telemetry, retry, TLS), `Canton.Ledger.Grpc` and `Canton.Ledger.Grpc.Client` (gRPC), `Canton.Ledger.Rest` and `Canton.Ledger.Rest.Client` (JSON Ledger API), `Canton.Ledger.Pqs.Client` (PQS), `Canton.Ledger.AspNetCore` (ProblemDetails for failed ledger commands in ASP.NET Core hosts) |
| Token Standard registry | `Splice.Api.Token.Registry.Client` (typed HTTP client for the off-ledger API every Splice Token Standard registry serves, generated from the OpenAPI specs of a Splice release; depends on `Daml.Runtime`, not on the ledger clients) |
| Observability and testing | `Canton.Ledger.OpenTelemetry`, `Canton.Ledger.Testing` (in-memory fakes), `Daml.Ledger.Abstractions.Testing.Conformance` (behavioural test kit for `ILedgerClient` implementations) |

```mermaid
flowchart LR
    subgraph "Build time"
        DAR[".dar archive"] --> CG["Daml.Codegen.CSharp.MSBuild\n(.NET decoder + Roslyn emitter)\nor dpm codegen-cs\n(JVM helper + Roslyn emitter)"]
        CG --> GEN["Generated C# bindings\n(templates, choices, records)"]
    end

    subgraph "Your application"
        APP["App code"] --> GEN
        APP --> RT["Daml.Runtime"]
        APP --> ABS["Canton.Ledger.Abstractions\nICantonLedgerClient · IAdminClient · IPqsClient"]
        GEN --> RT
        GRPC["Canton.Ledger.Grpc.Client"] -. implements .-> ABS
        REST["Canton.Ledger.Rest.Client"] -. implements .-> ABS
        PQS["Canton.Ledger.Pqs.Client"] -. implements .-> ABS
        FAKE["Canton.Ledger.Testing"] -. implements .-> ABS
        APP --> REG
        REG --> RT
        ASP["Canton.Ledger.AspNetCore"] -. maps ledger failures for .-> APP
    end

    subgraph "Infrastructure"
        GRPC -- "gRPC Ledger API" --> NODE["Canton participant node"]
        REST -- "JSON Ledger API (HTTP)" --> NODE
        PQS -- "SQL" --> PG["PQS PostgreSQL"]
        NODE --> PG
        REG["Splice.Api.Token.Registry.Client"] -- "HTTP/JSON" --> REGAPI["Token Standard registry"]
    end
```

Four layers, four lifecycles:

1. **Codegen** runs at build time (or in CI) and never ships with your application.
2. **`Daml.Runtime`** is the runtime vocabulary shared by generated code and the clients: Daml values, identifiers, command types.
3. **`Canton.Ledger.*`** is the transport layer: gRPC or the JSON Ledger API for command submission, streams and administration, PostgreSQL for PQS queries. Application code depends on the interfaces in `Canton.Ledger.Abstractions` and swaps the implementation behind them.
4. **Observability and testing** are opt-in: `Canton.Ledger.OpenTelemetry` exports the clients' spans, `Canton.Ledger.Testing` replaces a live participant in unit tests.

## The codegen pipeline

Code generation is a two-stage pipeline bridged by a protobuf intermediate format: a decoder reads the `.dar` and writes an `IntermediateDar` proto, and the C# emitter turns that proto into `.cs` files. Two decoders produce the proto, so the same emitter serves both entry points.

```mermaid
flowchart LR
    DAR[".dar"] --> NET[".NET decoder\nDaml.Codegen.DarParser"]
    DAR --> JVM["JVM helper\nDecode.scala + daml-lf-archive"]
    NET --> IR["IntermediateDar\n(binary protobuf)"]
    JVM --> IR
    IR --> READER["IntermediateDarReader\n→ DarModel"]
    READER --> EMIT["CSharpCodeGenerator\n(Roslyn)"]
    EMIT --> CS[".cs files\n(+ optional .csproj)"]
```

### Stage 1: the decoders

Both decoders read the `.dar`, decode every package and emit a single binary-protobuf `IntermediateDar` message carrying the type surface only: choice and update bodies are erased. They run a static party-expression analysis over each template and choice and record a `Static`/`Dynamic` verdict on its signatories, observers and controllers in the Intermediate DAR. CI compares the two decoders' output on the conformance corpus.

- **The .NET decoder** (`Daml.Codegen.DarParser`, run as `Daml.Codegen.DarParser.Cli dar2intermediate`) is what `Daml.Codegen.CSharp.MSBuild` runs in its default `DamlCodegenMode=Standalone`. It needs only the .NET runtime, and reads Daml-LF 2.1 to 2.4 and 2.5-rc1.
- **The JVM helper** is a small Scala tool wrapping Digital Asset's `daml-lf-archive` library, bundled in `dpm codegen-cs` and run by `DamlCodegenMode=Dpm`. It also decodes Daml-LF 1.x. The party analysis is sensitive to the Daml-LF patch version; its `--schema-only` flag switches to *schema mode*, which skips the analysis and emits `Dynamic` everywhere, making the output insensitive to Daml-LF patch versions: two DARs differing only by patch version produce byte-identical intermediate output. For a given DAR and tool version, either mode is deterministic.

The intermediate format (`intermediate_dar.proto`) carries the complete type surface: modules, data types (records, variants, enums), templates with their choices, keys, signatories and observers, and interfaces with methods and view types. Neither decoder is a runtime dependency of generated packages or applications.

### Stage 2: the C# emitter

The emitter (`Daml.Codegen.CSharp`) parses the `IntermediateDar` protobuf into the in-memory model of the `Daml.Codegen.Intermediate` package, then walks that model with a Roslyn-based generator, emitting:

- **Templates** — sealed records implementing `ITemplate` and `IDamlRecord<TSelf>`, with a static `TemplateId`, typed `ContractId<T>`, and `ToRecord()`/`FromRecord()` serialization.
- **Keyed templates** — additionally implementing `IHasKey<TSelf, TKey>` with a static `KeyDescriptor<TSelf, TKey>` that encodes and decodes the key. A contract read back with its key materializes as `Contract<T, TKey>`.
- **Choices** — nested types on their template (e.g. `Iou.Transfer`) with `ExerciseCommand` builders.
- **Records, variants, enums** — sealed records implementing `IDamlRecord<TSelf>`, variant hierarchies implementing `IDamlVariant`, and C# `enum`s. Only types the DAR actually declares are emitted; placeholder records for unresolved types are not.
- **Interfaces** — types implementing `IDamlInterface`, with `IHasView<TView>` and `IImplements<TInterface>` linking templates to the interfaces they implement. `IHasView<TView>` is a member-less marker; the interface exposes a static `View` witness of type `ViewDescriptor<TInterface, TView>` that a subscription passes to the client.
- **A registration file per Daml package** — an internal `[ModuleInitializer]` that registers the package's templates, interfaces and choices with `GeneratedTypeReaders` when its module is first used. The JSON Ledger API client decodes generated types only through that registry.
- Optionally a `.csproj`, so a DAR can be turned directly into a NuGet package.

Every type reference in the emitted code is rooted at `global::`, so a Daml name cannot shadow a .NET or runtime type. A Daml name that clashes with a generated member is emitted with a trailing underscore and a warning, and two Daml names that make the generated types clash stop the run with an error naming both.

### Invocation

`Daml.Codegen.CSharp.MSBuild` runs the pipeline at `dotnet build` time for each `<DamlArchive>` item (or a `<DamlProject>`, which it first builds into a DAR with `dpm build`). In `Standalone` mode it calls the two .NET tools it bundles, `Daml.Codegen.DarParser.Cli dar2intermediate` and then `Daml.Codegen.CSharp.Cli --intermediate`; in `Dpm` mode it calls `dpm codegen-cs`. See the [MSBuild package README](../../src/Daml.Codegen.CSharp.MSBuild/README.md) for the modes and properties.

`dpm codegen-cs` is also a command of its own: a `dpm` component (an OCI artifact bundling the JVM helper and a self-contained .NET emitter per platform). The emitter needs no host .NET runtime; the JVM helper needs a JDK 17 or newer on `PATH`:

```bash
dpm codegen-cs --dar ./contracts.dar --out ./Generated -n MyCompany.Contracts
```

## The runtime: `Daml.Runtime`

`Daml.Runtime` is a NuGet package published from this repository. It is the shared vocabulary between generated bindings and the ledger clients — the clients reference it as a project dependency and deliberately do not re-implement any of it.

Its main areas:

| Namespace | Provides |
|---|---|
| `Daml.Runtime.Contracts` | `ITemplate`, `IDamlInterface`, `ContractId<T>`, `Contract<T>`, `Contract<T, TKey>`, `ContractKey<TKey>`, `KeyDescriptor<T, TKey>`, `ViewDescriptor<TInterface, TView>`, key/view/implements markers |
| `Daml.Runtime.Data` | The `DamlValue` hierarchy (`DamlInt64`, `DamlNumeric`, `DamlText`, `DamlParty`, `DamlDate`, `DamlTimestamp`, `DamlContractId`, `DamlList`, `DamlOptional`, `DamlTextMap`, `DamlRecord`, `DamlVariant`, …), `Identifier`, and `DamlValueExtensions.FromDamlValue<T>` for unwrapping values to CLR types |
| `Daml.Runtime.Commands` | Transport-agnostic `CreateCommand`, `ExerciseCommand`, `CreateAndExerciseCommand`, `CommandsSubmission`, `SubmitterInfo` |
| `Daml.Runtime.Outcomes` | `ExerciseOutcome<T>` (`One` / `None` / `Many` and the error arms), `ExerciseOutcomeProjection` (reads a choice's result out of a committed transaction) and `DamlErrorCategory` |
| `Daml.Runtime.Streams` | `ContractStreamEvent<T>` (created, archived, assigned, unassigned, checkpoint) and the ACS snapshot entries |
| `Daml.Runtime.Serialization` | `DamlJsonSerializer` for Ledger API JSON, `DamlLfJsonReader` for the schema-directed read of a Daml-LF JSON payload, and `GeneratedTypeReaders`, the registry generated packages fill |
| `Daml.Runtime.Stdlib` | Daml standard-library mappings (`Tuple2` to `Tuple20`, `Either`, `Optional<T>`, `Set`, `Map`, `NonEmpty`, `Month`, `Ordering`, …) |

Generated code targets these types; the clients in this repository accept and return them. The companion package `Daml.Ledger.Abstractions` defines the transport-agnostic `ILedgerClient` interface (writes, reads and streams: `ILedgerWriter`, `ILedgerReader`, `ILedgerStreamer`) that every ledger transport implements.

## The ledger clients

```mermaid
flowchart TD
    APP["Application + generated bindings"] --> ABS["Canton.Ledger.Abstractions\nICantonLedgerClient · IAdminClient · IPqsClient · ITokenProvider"]
    ABS -. "implemented by" .-> CLIENT["Canton.Ledger.Grpc.Client"]
    ABS -. "implemented by" .-> RESTC["Canton.Ledger.Rest.Client"]
    ABS -. "implemented by" .-> PQSC["Canton.Ledger.Pqs.Client"]
    ABS -. "implemented by" .-> FAKES["Canton.Ledger.Testing"]
    CLIENT --> KERNEL["Canton.Ledger.Kernel\ntoken providers · telemetry · retry · TLS"]
    RESTC --> KERNEL
    PQSC --> KERNEL
    CLIENT --> STUBS["Canton.Ledger.Grpc\ngenerated gRPC stubs"]
    RESTC --> RAW["Canton.Ledger.Rest\nraw Refit surface"]
    OTEL["Canton.Ledger.OpenTelemetry"] --> KERNEL
    STUBS -- "HTTP/2" --> NODE["Canton participant node"]
    RAW -- "HTTP/JSON" --> NODE
    PQSC -- "Npgsql" --> PG["PQS PostgreSQL"]
```

Application code injects the interfaces declared in `Canton.Ledger.Abstractions` and `Daml.Ledger.Abstractions` and never names a concrete client type: `ICantonLedgerClient` (the full Canton participant surface, extending `ILedgerClient`), `IAdminClient`, `IPqsClient` and `ITokenProvider`. The gRPC and JSON transports both implement `ICantonLedgerClient` and `IAdminClient`, so switching transport is a registration change.

### `Canton.Ledger.Grpc` — generated stubs

The lowest layer: C# gRPC stubs compiled from the official Canton Ledger API v2 protos. Proto files are **not** checked in; `DownloadProtos.targets` fetches them at build time from Maven Central (the `com.daml:ledger-api-proto` and `com.daml:ledger-api-value-proto` artifacts for the Canton version pinned as `CantonVersion` in `Directory.Build.props`, plus Google common protos) and `Grpc.Tools` compiles them. The result is one client stub per Ledger API service: `CommandService`, `UpdateService`, `StateService`, `PartyManagementService`, `UserManagementService`, `PackageManagementService`, and `PackageService`.

### `Canton.Ledger.Grpc.Client` — the gRPC client

The package also converts between the proto `Value` types from `Canton.Ledger.Grpc` and the `Daml.Runtime.Data` value hierarchy, covering the full Daml value surface (unit, bool, int64, text, party, numeric in its canonical unpadded encoding, date, timestamp, contract ID, record, variant, enum, list, optional, text map, gen map). That conversion is internal: value unwrapping and typed decoding stay in `Daml.Runtime`.

Two entry points, both registered by `AddCantonLedger(configuration)` and resolved through their interfaces (the concrete `LedgerClient` and `AdminClient` types are `internal`):

- **`ICantonLedgerClient`** (implemented by `LedgerClient`, over `CommandService`, `UpdateService` and `StateService`) extends `ILedgerClient`:
  - `TryCreateAsync<TTemplate>(payload, submitter)` — create a contract from a generated template record; returns an `ExerciseOutcome<ContractId<TTemplate>>`.
  - `TryExerciseAsync<TResult>(exerciseCommand, submitter)` — exercise a choice; returns an `ExerciseOutcome<TResult>`.
  - `SubscribeAsync<T>` / `SubscribeActiveAsync<T>` — `IAsyncEnumerable` streams of `ContractStreamEvent<T>` (created, archived, assigned, unassigned, checkpoint) and ACS snapshot entries, built on `UpdateService.GetUpdates` and `StateService` with template-scoped filters. Interface-view variants take a `ViewDescriptor<TInterface, TView>`.
  - The Canton-only participant operations: fire-and-forget submission, reassignment, the completion stream, transaction-tree submission and point reads, synchronizer and version discovery, traffic-cost estimation and interactive submission.
- **`IAdminClient`** (implemented by `AdminClient`) wraps the party, user and package management services: allocate parties, manage users and rights, list and upload packages.

Configuration goes through `LedgerClientOptions` (address, user, limits, timeout, retry, TLS), with `Microsoft.Extensions.DependencyInjection` integration: `AddCantonLedger(configuration)` binds the `Canton:Ledger` and `Canton:Auth` configuration sections and registers both clients as singletons (`AddLedgerClient` / `AddAdminClient` register each individually). The [configuration reference](configuration-reference.md) lists every option.

### `Canton.Ledger.Rest.Client` — the JSON Ledger API client

`AddRestLedgerClient` registers a full HTTP implementation of `ICantonLedgerClient` and `IAdminClient` over the participant's JSON Ledger API, so code written against the interfaces runs unchanged over gRPC or HTTP. Streams are read by re-POSTing bounded windows from the last observed offset and stitching them into one continuous `IAsyncEnumerable`, with failures surfaced in-band as `StreamError` exactly as on gRPC. `Canton.Ledger.Rest` underneath holds the raw Refit interfaces generated from the vendored JSON Ledger API spec; they are experimental (`CANTONREST001`) and are consumed through the adapter.

### `Canton.Ledger.Kernel` — the transport-neutral kernel

The kernel bundles the cross-cutting concerns every transport client consumes as a peer. Its three main modules are `Kernel.Authentication`, `Kernel.Telemetry`, and `Kernel.Resilience`; `Kernel.Security` holds `TlsOptions` (client certificates and private-CA trust), and the transport-neutral stream, transaction-tree and wire-error helpers sit alongside them. `Authentication` sits at the bottom of the kernel's namespace DAG and depends on neither of the other two, so it can later be extracted into its own package non-breakingly.

Authentication is abstracted behind `ITokenProvider` (`GetTokenAsync` → bearer token), which is declared in `Canton.Ledger.Abstractions` so both transports and the `Canton.Ledger.Testing` fake share one contract; the kernel ships the implementations. Every gRPC call asks the provider for a token and attaches an `Authorization: Bearer …` header. Implementations:

- `ClientCredentialsProvider` — OAuth2 client-credentials flow against a configurable token endpoint (Auth0, Keycloak, or any standard OAuth2 issuer), with thread-safe expiry-aware caching.
- `StaticTokenProvider` — a pre-provisioned token.
- `ITokenProvider.None` — unauthenticated participants; no header is sent.

`Kernel.Telemetry.LedgerActivitySource` is the shared `ActivitySource` naming convention every client's spans follow, and `Kernel.Telemetry.LedgerActivitySourceNames` publishes the resulting names so the host-side wiring in `Canton.Ledger.OpenTelemetry` reaches them without referencing a concrete client assembly, and `Kernel.Telemetry.LedgerActivityTagNames` publishes the SDK-owned `daml.*`/`canton.*`/`retry.*` span-attribute names those spans carry so a host names one in a dashboard query, a sampling rule or a redaction filter without hardcoding the string; `Kernel.Resilience` is the opt-in Polly retry pipeline, disabled by default and wired into both the gRPC and HTTP clients.

### `Canton.Ledger.Pqs.Client` — the read model

A type-safe query client for the Participant Query Store, the SQL read model Canton ships alongside the participant. `PqsClient` queries PQS's PostgreSQL functions through Npgsql (`SELECT contract_id, payload FROM active(@typeId) …`) and decodes each contract's JSON payload into the same generated binding types used on the write path, through the generated Daml-LF JSON reader.

The read *surface* — `IPqsClient` with `Filter`/`PqsFilter`, `PqsPage` and `InterfaceContract<TInterface, TView>` — is declared in `Canton.Ledger.Abstractions` alongside `ICantonLedgerClient`, `IAdminClient` and `ITokenProvider`, so `Canton.Ledger.Testing` fakes every client surface while depending on nothing but the neutral packages. The filter is an `internal` predicate tree built by `Filter.Field` / `Filter.Where`, so `Npgsql` never crosses the package boundary: `Canton.Ledger.Pqs.Client` renders the tree to parameterized SQL, accumulating parameters into a plain `ICollection<(string Name, string Value)>` that `PqsClient` binds to a real `NpgsqlCommand` at execution time, and `Canton.Ledger.Testing` evaluates the same tree in memory against staged contracts.

Filters are built from C# expressions — `Filter.Field<Agreement>(a => a.Initiator, party)` composed with `Filter.And` / `Filter.Or` — and translated to parameterized SQL, so field names come from the generated bindings and values are never string-interpolated into SQL. `FakePqsClient` interprets the same filters in memory with the same three-valued semantics, so a unit test gets back only the staged contracts a live PQS would return.

### `Canton.Ledger.AspNetCore` — ASP.NET Core hosting

`AddCantonLedgerProblemDetails` registers an `IExceptionHandler` that turns a `LedgerOperationException` thrown from an MVC controller or a minimal-API handler into an RFC 9457 `ProblemDetails` response, so an endpoint calls `.OneOrThrow()` on an outcome and needs no catch block. A committed command whose result the handler could not finish answers `202`; a failed one answers `400`, `403`, `404`, `409` or `502` by error category. `ProducesLedgerProblems` declares those responses in OpenAPI metadata, and `UseCantonLedgerProblemDetails` is the middleware form for a host with its own catch-all exception handling. The package registers no ledger client; `AddLedgerClient` and `AddRestLedgerClient` do. See [its README](../../src/Canton.Ledger.AspNetCore/README.md).

### `Splice.Api.Token.Registry.Client` — the Token Standard registry client

A typed HTTP client for the off-ledger API that every Splice Token Standard registry serves: token metadata, transfer instruction, allocation and allocation instruction endpoints, V1 and V2. The interfaces are generated with Refitter from the OpenAPI specs a Splice release publishes, and `AddSpliceTokenRegistryClients` registers them over one named `HttpClient` that refuses redirects, bounds each call to 30 seconds and caps the response body at 16 MiB. It depends on `Daml.Runtime` (a choice context's disclosed contracts convert to `DisclosedContract` for a submission) and on none of the ledger clients, so an application uses it next to whichever transport it runs. Its package version is the Splice release the specs come from followed by a codegen generation ordinal, not the SDK's version. See [its README](../../src/Splice.Api.Token.Registry.Client/README.md).

## Observability and testing

- **`Canton.Ledger.OpenTelemetry`** is the only package that references the OpenTelemetry SDK. The clients emit plain `System.Diagnostics.Activity` spans from five well-known `ActivitySource` names published by `Canton.Ledger.Kernel`; `AddCantonLedgerInstrumentation()` registers all of them (plus Npgsql's own source) on a `TracerProviderBuilder`. See [Observability](observability.md).
- **`Canton.Ledger.Testing`** provides in-memory test doubles for every client surface — `FakeLedgerClient`, `FakeAdminClient`, `FakePqsClient` and `FakeTokenProvider` — plus event and result builders, so business logic is unit-tested without a participant or a mocking framework. The fakes replay staged data; they are not ledger simulators.
- **`Daml.Ledger.Abstractions.Testing.Conformance`** is an abstract xUnit base that any `ILedgerClient` implementation subclasses to verify the documented behavioural contract, and **`Daml.Codegen.Testing.Conformance`** ships the conformance DARs with their generated bindings for live-ledger round-trip tests.

## Data flow: submitting a command

```mermaid
sequenceDiagram
    participant App as Application
    participant LC as ICantonLedgerClient (gRPC)
    participant Conv as DamlValueConverter
    participant Auth as ITokenProvider
    participant Node as Canton participant

    App->>LC: TryCreateAsync(new Iou(...), submitter)
    LC->>LC: CreateCommand.For(payload) → CommandsSubmission
    LC->>Conv: ToProtoIdentifier / ToProtoRecord
    Conv-->>LC: proto Commands
    LC->>Auth: GetTokenAsync()
    Auth-->>LC: bearer token
    LC->>Node: CommandService.SubmitAndWaitForTransaction
    Node-->>LC: TransactionResult
    LC-->>App: ExerciseOutcome#60;ContractId#60;Iou#62;#62;
```

The read paths mirror it:

- **Streaming (gRPC):** `UpdateService.GetUpdates` responses are converted back through `DamlValueConverter.FromProtoValue` and decoded into generated types, yielding `ContractStreamEvent<T>`.
- **Streaming (JSON Ledger API):** the same typed events, decoded from the participant's JSON responses window by window.
- **Queries (PQS):** contract payloads arrive as Ledger API JSON from PostgreSQL and are deserialized directly into generated types.

## Versioning and dependencies

- **One version line.** Every published package in the repository except `Splice.Api.Token.Registry.Client` carries the same version (`<Version>` in `Directory.Build.props`) and is released from one tag.
- **Canton protos** are pinned by `CantonVersion` in `Directory.Build.props`, currently `3.7.7`; bumping it re-targets the whole stub layer at the next build. The same pin drives the vendored JSON Ledger API spec behind `Canton.Ledger.Rest`, so both transports track one Canton version, and that version is a Canton 3.7 release: the library supports Canton 3.7 only. See the [cross-version matrix](cross-version-matrix.md) for the Canton releases the clients are exercised against.
- All third-party package versions are managed centrally (NuGet central package management); see `Directory.Packages.props` for the authoritative list.
