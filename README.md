# Canton .NET SDK

[![CI](https://github.com/peacefulstudio/canton-dotnet-sdk/actions/workflows/ci.yaml/badge.svg)](https://github.com/peacefulstudio/canton-dotnet-sdk/actions/workflows/ci.yaml)
[![Release](https://img.shields.io/github/v/release/peacefulstudio/canton-dotnet-sdk?label=latest%20stable)](https://github.com/peacefulstudio/canton-dotnet-sdk/releases/latest)
[![License](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET](https://img.shields.io/badge/.NET-10.0%20%7C%2011.0-white.svg)](https://dotnet.microsoft.com/)

> Canton and Daml are registered trademarks of Digital Asset (Switzerland) GmbH. Digital Asset is not affiliated with, and has not sponsored or endorsed, this SDK.

Build .NET applications on a Canton/Daml ledger with full type safety. At `dotnet build` time, the
`Daml.Codegen.CSharp.MSBuild` package turns a Daml `.dar` archive into strongly-typed C#: records for
every template and data type, typed choices, and `Try…Async` methods that create contracts and
exercise choices. One transport-neutral `ICantonLedgerClient` then submits them over gRPC or the
JSON Ledger API, with a PQS client, authentication, OpenTelemetry tracing and in-memory test doubles
alongside.

Maintained by [Peaceful Studio](https://peaceful.studio), which also offers
[consulting](#consulting) for teams building on Canton.

## NuGet Packages

> [!NOTE]
> Version 0.8.4 is not on nuget.org yet. The latest published version is 0.8.3: use `0.8.3` wherever
> this README, the docs or a package README pins `0.8.4`. Features the [CHANGELOG](CHANGELOG.md) lists
> under 0.8.4 are not in 0.8.3.

All 18 packages share one version and publish together from one `v*` tag, alongside the
`dpm codegen-cs` component of the same version. Upgrade them together.

| Package | Use it for |
|---|---|
| [`Daml.Runtime`](https://www.nuget.org/packages/Daml.Runtime/) | The types generated code compiles against: `Party`, `ContractId<T>`, commands, outcomes, JSON serialization. Every consumer references it. |
| [`Daml.Codegen.CSharp`](https://www.nuget.org/packages/Daml.Codegen.CSharp/) | The C# emitter as a library, for driving code generation from your own tooling. |
| [`Daml.Codegen.Intermediate`](https://www.nuget.org/packages/Daml.Codegen.Intermediate/) | The Intermediate DAR contract the emitter consumes. |
| [`Daml.Codegen.CSharp.MSBuild`](https://www.nuget.org/packages/Daml.Codegen.CSharp.MSBuild/) | Code generation at `dotnet build` time from a `<DamlArchive>` DAR or a `<DamlProject>` Daml project. `DamlCodegenMode=Standalone` (the default) runs the bundled .NET decoder and emitter, with no JDK; `DamlCodegenMode=Dpm` runs `dpm codegen-cs`. |
| [`Canton.Ledger.Grpc.Client`](https://www.nuget.org/packages/Canton.Ledger.Grpc.Client/) | The gRPC ledger and admin clients (`AddLedgerClient` / `AddAdminClient`). The default transport. |
| [`Canton.Ledger.Rest.Client`](https://www.nuget.org/packages/Canton.Ledger.Rest.Client/) | The same client surface over the HTTP JSON Ledger API (`AddRestLedgerClient`). |
| [`Canton.Ledger.Pqs.Client`](https://www.nuget.org/packages/Canton.Ledger.Pqs.Client/) | Typed, SQL-injection-safe queries over active contracts in the Participant Query Store. |
| [`Daml.Ledger.Abstractions`](https://www.nuget.org/packages/Daml.Ledger.Abstractions/) | The transport-agnostic `ILedgerClient` that generated code submits through. |
| [`Canton.Ledger.Abstractions`](https://www.nuget.org/packages/Canton.Ledger.Abstractions/) | The transport-neutral Canton contract layer: `ICantonLedgerClient`, `IAdminClient`, `ITokenProvider`, `IPqsClient`. |
| [`Canton.Ledger.AspNetCore`](https://www.nuget.org/packages/Canton.Ledger.AspNetCore/) | ASP.NET Core hosting: an `IExceptionHandler` that answers a failed ledger command as ProblemDetails (`202` committed, `409`, `404`), plus OpenAPI metadata for minimal APIs and MVC controllers. |
| [`Canton.Ledger.Kernel`](https://www.nuget.org/packages/Canton.Ledger.Kernel/) | Shared client plumbing: OAuth2 and static token providers, telemetry naming, opt-in retry pipeline. |
| [`Canton.Ledger.OpenTelemetry`](https://www.nuget.org/packages/Canton.Ledger.OpenTelemetry/) | One `AddCantonLedgerInstrumentation()` call registers every Canton client `ActivitySource`. |
| [`Canton.Ledger.Grpc`](https://www.nuget.org/packages/Canton.Ledger.Grpc/) | Raw gRPC stubs generated from the Canton Ledger API protos. |
| [`Canton.Ledger.Rest`](https://www.nuget.org/packages/Canton.Ledger.Rest/) | Raw Refit surface over the JSON Ledger API (experimental, `CANTONREST001`). |
| [`Canton.Ledger.Testing`](https://www.nuget.org/packages/Canton.Ledger.Testing/) | In-memory fakes (`FakeLedgerClient`, `FakeAdminClient`, `FakePqsClient`) for unit tests without a participant. |
| [`Canton.ProjectTemplates`](https://www.nuget.org/packages/Canton.ProjectTemplates/) | `dotnet new canton-app`: a Daml contract, its generated C# bindings and a console app that creates the contract on a LocalNet participant and reads it back. |
| [`Daml.Ledger.Abstractions.Testing.Conformance`](https://www.nuget.org/packages/Daml.Ledger.Abstractions.Testing.Conformance/) | An abstract xUnit suite any `ILedgerClient` implementation subclasses to verify the behavioral contract. |
| [`Daml.Codegen.Testing.Conformance`](https://www.nuget.org/packages/Daml.Codegen.Testing.Conformance/) | The conformance corpus: generated types plus their DARs, for live-ledger round-trip tests. Not for production. |

`Daml.Codegen.DarParser.Cli` (the DAR decoder) and `Daml.Codegen.CSharp.Cli` (the emitter) are not NuGet
packages of their own: `Daml.Codegen.CSharp.MSBuild` bundles both, and `dpm codegen-cs` bundles the emitter.

## Supported .NET versions

Every library targets each .NET version Microsoft supports, from .NET 10: `net10.0` and `net11.0`.
Your project restores the asset built for its own framework.

| | |
|---|---|
| Your project's target | `net10.0` or `net11.0` |
| .NET SDK you need | 10.0.100 or later; the .NET 10 SDK alone restores, generates and builds a `net10.0` project |
| Generated C# | compiles as both C# 14 and C# 15 |
| Codegen CLIs | built for .NET 10 and rolled forward on newer runtimes, so a machine with only .NET 11 runs them too |

A target is added in the first release after a .NET version reaches general availability and dropped
in the first release after Microsoft ends its support, which is 2028-11-14 for .NET 10 and .NET 11.
Dropping one is listed as a breaking change in the [CHANGELOG](CHANGELOG.md).

## Quick Start

The walkthrough takes the `Iou` model in
[`samples/QuickstartExample/daml/Iou.daml`](samples/QuickstartExample/daml/Iou.daml) (a template
signed by an `issuer`, observed by an `owner`, with a `Transfer` choice the owner controls) from
Daml source to generated C# bindings. Neither step needs a ledger.

### Prerequisites

| Tool | Version | Needed for |
|---|---|---|
| [.NET SDK](https://dotnet.microsoft.com/download) | 10.0.100 or later (`dotnet --version`); see [Supported .NET versions](#supported-net-versions) | generating the bindings and building them into your app |
| dpm and Daml SDK 3.7.1 | dpm 1.0.20 or later | `dpm build`, which compiles Daml source to a `.dar`; not needed when you start from a `.dar` you already have |

No JDK is involved: the default `DamlCodegenMode=Standalone` decodes the DAR with the .NET decoder
bundled in `Daml.Codegen.CSharp.MSBuild`.

The dpm installer takes the Daml SDK version as its argument and installs that SDK with it:

```bash
curl -sSL https://get.digitalasset.com/install/install.sh | sh -s -- 3.7.1
export PATH="$HOME/.dpm/bin:$PATH"
```

With dpm already installed, `dpm install 3.7.1` fetches the same SDK.

### 1. Build the DAR

Lay the project out with the Daml package in a `daml/` folder:

```text
quickstart/
├── daml/
│   ├── daml.yaml
│   └── Iou.daml
├── Quickstart.csproj
└── Program.cs
```

Copy [`Iou.daml`](samples/QuickstartExample/daml/Iou.daml) into `daml/`, next to this `daml.yaml`:

```yaml
sdk-version: 3.7.1
name: quickstart
source: .
version: 0.0.1
dependencies:
  - daml-prim
  - daml-stdlib
```

From the folder that holds `quickstart/`, build the DAR:

```bash
cd quickstart/daml
dpm build -o ../iou.dar
```

### 2. Generate C# at build time

Reference the MSBuild package, the runtime and the ledger abstractions that generated code compiles
against, and point a `<DamlArchive>` item at the DAR. The packages share one version, so pin them
together:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Daml.Runtime" Version="0.8.4" />
    <PackageReference Include="Daml.Ledger.Abstractions" Version="0.8.4" />
    <PackageReference Include="Daml.Codegen.CSharp.MSBuild" Version="0.8.4" PrivateAssets="all" />
  </ItemGroup>

  <ItemGroup>
    <DamlArchive Include="iou.dar" />
  </ItemGroup>

</Project>
```

Other versions are on the [releases page](https://github.com/peacefulstudio/canton-dotnet-sdk/releases);
use the tag without its leading `v`. With a `Program.cs` that uses the generated type, `dotnet build`
generates the bindings and compiles them into the project:

```csharp
using Daml.Runtime.Data;
using IouContract = Iou.Iou;

var iou = new IouContract(
    Issuer: new Party("Alice::1220deadbeef"),
    Owner: new Party("Bob::1220deadbeef"),
    Currency: "USD",
    Amount: 1000.00m);

Console.WriteLine(iou.ToRecord().Fields.Count);
```

Each Daml module becomes a C# namespace: here `Iou`, holding the `Iou.Iou` template record, its
`Iou.Iou.Transfer` choice argument and the `IouExtensions` / `IouSubmissionExtensions` submission
helpers. The files land under `obj/` (`obj/Debug/net10.0/DamlGenerated/Iou/`), outside your source
tree; the checked-in output of the same model is in
[`samples/QuickstartExample/Generated/Iou/`](samples/QuickstartExample/Generated/Iou/).

To have the build run `dpm build` for you, point a `<DamlProject Include="daml" />` item at the folder
that holds `daml.yaml` instead of a `<DamlArchive>`. To generate with `dpm codegen-cs`, which decodes
Daml-LF 1.x DARs such as Daml Finance's, set `<DamlCodegenMode>Dpm</DamlCodegenMode>`; that mode needs
dpm and a JDK 17 or later on `PATH`. See the
[package README](src/Daml.Codegen.CSharp.MSBuild/README.md) for both modes and every property, and
[codegen.md](docs/public/codegen.md) for running the generators by hand.

### Run it against a ledger

To start a new project instead of reading one, install the template and generate a contract plus a
client that creates it on a LocalNet participant and reads it back (see
[dotnet-new-template.md](docs/public/dotnet-new-template.md) for what each generated file does):

```bash
dpm install 3.7.1
dotnet new install Canton.ProjectTemplates
dotnet new canton-app --name MyCantonApp
```

The generated bindings are ready to submit commands. The
[Canton .NET SDK mini demo](https://github.com/peacefulstudio/canton-dotnet-sdk-mini-demo) is the
smallest program that takes a Daml contract to generated C# and a live Token Standard V2 two-step
transfer, over both the gRPC and the JSON Ledger API, against a running Canton LocalNet. It is also
the SDK's end-to-end integration test, and its README covers the setup.

## Go deeper

| Topic | Page | Read this when you want to... |
|---|---|---|
| New project template | [dotnet-new-template.md](docs/public/dotnet-new-template.md) | start from `dotnet new canton-app` and see what each generated file does |
| Code generation | [codegen.md](docs/public/codegen.md) | see what the generators emit, run them by hand, or build commands by hand |
| Type mappings | [type-mappings.md](docs/public/type-mappings.md) | know how a Daml type maps to C# (`Optional`, `Numeric`, `Party`) |
| CLI reference | [cli-reference.md](docs/public/cli-reference.md) | look up a `dpm codegen-cs`, decoder or emitter flag |
| DAR to NuGet | [dar-to-nuget.md](docs/public/dar-to-nuget.md) | publish your DAR's bindings as a NuGet package |
| Ledger clients | [ledger-clients.md](docs/public/ledger-clients.md) | use the ledger, admin and PQS clients, or authenticate |
| External signing keys | [external-signing-keys.md](docs/public/external-signing-keys.md) | choose between P-384 and ML-DSA-65 for an external party and sign with it |
| Configuration | [configuration-reference.md](docs/public/configuration-reference.md) | find every client option, default and environment variable |
| Observability | [observability.md](docs/public/observability.md) | wire OpenTelemetry and trace propagation |
| Raw Ledger API | [raw-ledger-api.md](docs/public/raw-ledger-api.md) | call the JSON or gRPC Ledger API without the clients |
| Architecture | [architecture-overview.md](docs/public/architecture-overview.md) | see how codegen, runtime and clients fit together |
| Canton versions | [cross-version-matrix.md](docs/public/cross-version-matrix.md) | check which Canton releases are supported and tested |
| Intermediate DAR | [intermediate-dar.md](docs/public/intermediate-dar.md) | diff your own Daml decoder against ours in CI |
| Benchmarks | [benchmarks](docs/public/benchmarks/README.md) | compare submission, stream and read performance over gRPC, REST and PQS |
| Proposal Appendix A | [proposal-appendix-a-as-shipped.md](docs/public/proposal-appendix-a-as-shipped.md) | compare the grant proposal's examples to the real API |
| Package signatures | [verifying-packages.md](docs/public/verifying-packages.md) | verify a package's nuget.org signature and pin the `peaceful` owner |
| Status and roadmap | [status-and-roadmap.md](docs/public/status-and-roadmap.md) | check platform support, coverage and what is planned |
| Building from source | [building-from-source.md](docs/public/building-from-source.md) | build, test or navigate the repository |

Each package also has its own README under [`src/`](src/), such as
[`Canton.Ledger.Testing`](src/Canton.Ledger.Testing/README.md) for unit tests against fakes.

## Status

Active and pre-1.0: under SemVer 0.x, any release may change the public API without a major-version
bump (see the [CHANGELOG](CHANGELOG.md)). CI builds and tests on Ubuntu, Windows and macOS, on amd64
and arm64, against Canton 3.7.x; see [status and roadmap](docs/public/status-and-roadmap.md) and
[Canton versions](docs/public/cross-version-matrix.md).

## Contributing

Contributions are welcome from anyone in the Daml and C# community. See
[CONTRIBUTING.md](CONTRIBUTING.md) for the dev setup, the red-green TDD requirement and the branch
model, and the [Code of Conduct](https://github.com/peacefulstudio/canton-dotnet-sdk/blob/main/CODE_OF_CONDUCT.md). Questions, bug reports and feature requests go
to [GitHub issues](https://github.com/peacefulstudio/canton-dotnet-sdk/issues); security-sensitive
bugs follow [SECURITY.md](https://github.com/peacefulstudio/canton-dotnet-sdk/blob/main/SECURITY.md).

## Project stewardship

`canton-dotnet-sdk` is currently developed and maintained by **Peaceful Studio OÜ** (Estonia). It is
licensed under Apache-2.0 with the explicit intent of community ownership: if and when adoption
warrants neutral governance, Peaceful Studio commits to transferring this repository to a
community-led organisation under the same license terms. No CLA required.

## Consulting

Beyond this SDK, Peaceful Studio works with teams building on Canton: Daml smart contract and
application development, integrating existing .NET systems with a Canton ledger, and operating
validator nodes. If that would help your project, please write to
[info@peaceful.studio](mailto:info@peaceful.studio) or visit [peaceful.studio](https://peaceful.studio).

## License

Apache-2.0. Copyright 2026 Peaceful Studio OÜ. See [LICENSE](LICENSE) and [NOTICE](NOTICE).

## Trademarks

Canton and Daml are registered trademarks of Digital Asset (Switzerland) GmbH. Digital Asset is not affiliated with, and has not sponsored or endorsed, this SDK.
