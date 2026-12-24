# Building from source

Prerequisites, build and test commands, and the repository layout, for contributors and anyone building the SDK locally.

Back to the [README](../../README.md).

## Prerequisites

- [.NET 11.0 SDK](https://dotnet.microsoft.com/download/dotnet/11.0), with the exact pinned version in [`global.json`](../../global.json). The libraries build for `net10.0` and `net11.0`, and the .NET 11 SDK builds both. See [Target frameworks](#target-frameworks)
- Network access to `repo1.maven.org` on the first build: `Canton.Ledger.Grpc` downloads the Canton Ledger API proto JARs from Maven Central and checks each against a pinned SHA-256 before generating the gRPC stubs; allow that host if you build behind a proxy
- (Optional) [Daml SDK via dpm](https://docs.daml.com/) for testing with real DAR files

## Build

```bash
# Clone the repository
git clone https://github.com/peacefulstudio/canton-dotnet-sdk.git
cd canton-dotnet-sdk

# Build
dotnet build

# Run the whole test suite
dotnet test --solution Daml.Codegen.CSharp.slnx --minimum-expected-tests 1

# Run one test project
dotnet test --project tests/Daml.Runtime.Tests/Daml.Runtime.Tests.csproj --minimum-expected-tests 1

# Run the sample
dotnet run --project samples/QuickstartExample
```

The repo runs on [Microsoft.Testing.Platform](https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-intro)
(see [`global.json`](../../global.json)), where `dotnet test` takes `--project` or
`--solution` and otherwise discovers from the current directory.
`--minimum-expected-tests 1` makes a run that discovers nothing fail loudly:
`Zero tests ran` means the runner found no tests, never that they passed. If a
run reports zero, `dotnet build` and then execute the test binary directly:
`./tests/Daml.Runtime.Tests/bin/Debug/net11.0/Daml.Runtime.Tests`.

## Target frameworks

The libraries under `src/` always build both `net10.0` and `net11.0`.

On a developer machine the test projects build both targets too, and `dotnet test` runs both. The `net10.0` test assemblies run on the .NET 10 runtime when it is installed and roll forward to the .NET 11 runtime when it is not, so installing the .NET 10 runtime is what makes them exercise .NET 10. To run one target, pass `--framework`:

```bash
dotnet test --project tests/Daml.Runtime.Tests/Daml.Runtime.Tests.csproj --framework net11.0 --minimum-expected-tests 1
```

When the environment variable `GITHUB_ACTIONS` is `true`, the test projects build `net11.0` only, unless `SDK_TEST_ALL_TARGET_FRAMEWORKS` is `true`. Set `GITHUB_ACTIONS=true` on a local run to reproduce what a CI job sees. The test projects of the `Daml.Codegen.CSharp.MSBuild` package build `net11.0` only everywhere.

## NuGet lock files

Every project has a committed `packages.lock.json`, and restore always resolves both target frameworks, also when `GITHUB_ACTIONS` is `true`. After changing a package or project reference, a target framework or a version in `Directory.Packages.props`, run `dotnet restore Daml.Codegen.CSharp.slnx` and commit the lock files it rewrites. `dotnet restore --locked-mode` fails with `NU1004` when a lock file is out of date.

## Create NuGet Packages

```bash
dotnet pack -c Release
```

A local pack of `Daml.Codegen.CSharp.MSBuild` carries no `dpm-codegen-cs` bundle digest, so its Dpm
mode fails with `DAML0006` until the consuming project sets `DamlCodegenBundleDigest`. A release pack
(`-p:ContinuousIntegrationBuild=true`) refuses to run without `-p:DamlCodegenBundleDigest=sha256:<digest>`.

## Repository layout

```
canton-dotnet-sdk/
├── src/
│   ├── Canton.Ledger.Abstractions/       # Transport-neutral Canton contract layer (NuGet package)
│   ├── Canton.Ledger.AspNetCore/         # ASP.NET Core ProblemDetails mapping for failed ledger commands (NuGet package)
│   ├── Canton.Ledger.Grpc/               # gRPC stubs generated from the Canton Ledger API protos (NuGet package)
│   ├── Canton.Ledger.Grpc.Client/        # gRPC ledger and admin clients (NuGet package)
│   ├── Canton.Ledger.Kernel/             # Token providers, telemetry naming, retry pipeline (NuGet package)
│   ├── Canton.Ledger.OpenTelemetry/      # OpenTelemetry SDK integration (NuGet package)
│   ├── Canton.Ledger.Pqs.Client/         # Participant Query Store client (NuGet package)
│   ├── Canton.Ledger.Rest/               # Raw Refit surface over the JSON Ledger API (NuGet package)
│   ├── Canton.Ledger.Rest.Client/        # JSON Ledger API client (NuGet package)
│   ├── Canton.Ledger.Testing/            # In-memory test doubles (NuGet package)
│   ├── Daml.Codegen.CSharp/              # C# emitter library (NuGet package)
│   │   ├── CodeGen/                      # C# code generation logic
│   │   └── IntermediateDarReader.cs      # proto-to-model adapter
│   ├── Daml.Codegen.Intermediate/        # Intermediate DAR contract (NuGet package)
│   │   └── Model/                        # shared Daml model; generated intermediate_dar.proto types compile in from proto/
│   ├── Daml.Codegen.CSharp.Cli/          # proto-path emitter CLI (run by the dpm codegen-cs OCI bundle; source-only)
│   ├── Daml.Codegen.CSharp.MSBuild/      # build-time codegen from <DamlArchive>/<DamlProject>, Dpm and Standalone modes (NuGet package)
│   ├── Daml.Codegen.DarParser/           # C# DAR/DALF decoder (source-only; bundled in Daml.Codegen.CSharp.MSBuild)
│   ├── Daml.Codegen.DarParser.Cli/       # dar2intermediate CLI over the C# decoder (source-only; bundled in Daml.Codegen.CSharp.MSBuild)
│   ├── Daml.Codegen.Testing.Conformance/ # conformance corpus + harness (NuGet package)
│   ├── Daml.Codegen.Tooling/             # generator of the Daml.Runtime stdlib bindings (source-only)
│   ├── Daml.Runtime/                     # Runtime library (NuGet package)
│   │   ├── Commands/                     # Ledger command types
│   │   ├── Contracts/                    # Contract and template base types
│   │   ├── Data/                         # Daml primitive types
│   │   └── Serialization/                # JSON serialization
│   ├── Daml.Ledger.Abstractions/         # Transport-agnostic ILedgerClient (NuGet package)
│   └── Daml.Ledger.Abstractions.Testing.Conformance/  # ILedgerClient conformance test kit (NuGet package)
├── tests/                                # one test project per package, plus client parity and integration suites
├── benchmarks/                           # gRPC, REST and PQS streaming benchmarks
├── conformance/                          # Daml conformance corpora (source of the shipped fixture DARs)
├── docs/public/                          # guides, configuration reference, architecture overview, benchmark results
├── jvm-helper/                           # Scala DAR → IntermediateDar decoder bundled by dpm codegen-cs
├── proto/                                # intermediate DAR proto schema
├── samples/
│   ├── QuickstartExample/                # Working example against the src projects
│   └── TokenStandardV2/                  # Splice Token Standard V2 packages from NuGet.org
└── GLOSSARY.md                            # domain model and architecture overview
```
