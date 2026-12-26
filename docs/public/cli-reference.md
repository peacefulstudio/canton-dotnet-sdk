# CLI reference

The `dpm codegen-cs` bundle, the emitter CLI and the standalone DAR-to-proto tool, with every flag.

Back to the [README](../../README.md).

Two layers share one flag surface:

- **`dpm codegen-cs`** — the OCI bundle. Takes a `.dar` and runs the emitter CLI below,
  which starts the bundled JVM helper and reads the IntermediateDar proto from its stdout.
  No intermediate file is written.
- **`Daml.Codegen.CSharp.Cli`** — the emitter CLI in this repo. Takes a `.dar` via `--dar`
  or an IntermediateDar proto via `--intermediate`, exactly one of them. `--dar` starts
  `Daml.Codegen.DarParser.Cli` from the emitter's own folder, on the same `dotnet` host, and
  reads the proto from its stdout: the JDK-free route in one command, with no file between
  the two steps. It passes `-v` through to the decoder. The copy inside `dpm codegen-cs` has
  no decoder beside it, so there `--dar` fails with a message pointing at `dpm codegen-cs`
  and the `Daml.Codegen.CSharp.MSBuild` package. A `.dar` handed to `--intermediate` fails
  with a message pointing at `dar2intermediate` and `dpm codegen-cs`.
- **`Daml.Codegen.DarParser.Cli dar2intermediate <dar> (-o <proto> | --stdout)`** — the
  JDK-free C# DAR to IntermediateDar decode used by the `Standalone` MSBuild mode. `--stdout`
  writes the proto to stdout and every log line to stderr. It takes the same
  `-v, --verbosity <0-3>` flag as the emitter CLI.

## Bundle usage

```
dpm codegen-cs --dar <path-to-dar> --out <output-dir> [--publish-nuget --nuget-config <path> --nuget-source <name>] [--] [emitter-options...]
```

Options other than `--dar`/`--out` and the three publishing options are forwarded to the
emitter CLI. `--publish-nuget` packs the generated project and pushes the package after
emission; it implies `--generate-project` and requires `--nuget-config` (a `NuGet.config`
path) and `--nuget-source` (a source name in it).

The bundle runs its JVM helper on a JDK 17 or later. It takes `java` from `JAVA_HOME/bin`
when that exists, otherwise from `PATH`. A `JAVA_HOME` that holds no `java` falls back to
`PATH` with one warning naming both; with no `java` in either place the run fails with one
error. Once Java has started, its failure is reported with its exit code and not retried on
another JDK, and no C# is generated unless the helper exits 0.

A successful run adds no output of its own to stderr; warnings about your input or setup, such as a
DAR the emitter reports a problem with, may still appear there. A failed run writes its reason to
stderr and exits non-zero, so judge a run by its exit code.

## Emitter CLI

Output of `dotnet run --project src/Daml.Codegen.CSharp.Cli -- --help`
(the `--output-directory` default is the invoking directory):

```
Description:
  Generate C# code from a DAR or an IntermediateDar proto

Usage:
  Daml.Codegen.CSharp.Cli [options]

Options:
  --dar <dar>                               Path to a .dar to generate from, decoded by Daml.Codegen.DarParser.Cli from this emitter's folder in its own process; no intermediate file is written.
  --intermediate <intermediate>             Path to an IntermediateDar proto file produced by dar2intermediate or the JVM helper.
  -o, --output-directory <o>                Output directory for generated sources [default: the invoking directory]
  -n, --namespace <n>                       Namespace prefix for the main package's generated code: each Daml module is emitted under <prefix>.<Module>, the prefix is elided when the module name already starts with it, and dependency packages are never prefixed (default: no prefix, the namespace is the module name)
  -v, --verbosity <v>                       Verbosity level: 0=errors only, 1=warnings, 2=info, 3=debug [default: 1]
  -r, --root <r>                            Regular expression matched against Module:Name to select which templates and interfaces to generate; records, variants and enums are always generated, and every template or interface the generated code refers to is added so the output compiles (default: no filter, everything is generated)
  --nullable                                Enable nullable reference types in generated code
  --generate-project                        Generate a .csproj file for the generated code
  --include-dependencies                    Generate code for dependency packages as well
  --target-framework <target-framework>     Target framework for the generated project (e.g., net10.0) [default: net10.0]
  --runtime-version <runtime-version>       Version of Daml.Runtime package to reference
  --emitter-counter <emitter-counter>       4th segment of the generated NuGet version (Major.Minor.Patch.Generation). Defaults to 0; set a monotonic counter to distinguish republished builds of the same source. Overridden by --release-counters, which resolves the segment as a codegen-generation ordinal. [default: 0]
  --release-counters <release-counters>     Path to a JSON release-counter store. When set, the 4th NuGet version segment is resolved from this store as a codegen-generation ordinal keyed by --codegen-version, overriding --emitter-counter. The store is created on first use and atomically updated when a new codegen version is first seen.
  --codegen-version <codegen-version>       Codegen-tool version that keys the release-counter generation ordinal (the 4th NuGet version segment). Every package produced by one codegen version shares the ordinal, which increments when the version changes. Defaults to this emitter build's informational version (AssemblyInformationalVersionAttribute) with any '+' build metadata stripped.
  --package-license <package-license>       SPDX license expression emitted in the generated .csproj's <PackageLicenseExpression>. Defaults to Apache-2.0. [default: Apache-2.0]
  --version-suffix <version-suffix>         SemVer prerelease suffix appended to generated package versions, e.g. 'preview.2'. Mirrors the emitter prerelease tag. No leading dash.
  --repository-url <repository-url>         Repository URL emitted in the generated .csproj's <PackageProjectUrl>/<RepositoryUrl>/<RepositoryType>. When omitted, those elements are not emitted.
  -?, -h, --help                            Show help and usage information
  --version                                 Show version information
```

`--namespace` must be a C# namespace: one or more dot-separated identifiers, each starting with a
letter or `_`, holding only letters, digits and `_`, and not a C# keyword. Anything else (an empty
value, a leading digit, a space or `-`, an empty segment, a verbatim `@` segment) fails before any file
is written, rather than emitting a namespace declaration that does not compile.

`--root` matches `Module:Name` (for example `^RichTypes:Asset$`) against templates, interfaces and
Daml values, not only templates. Records, variants and enums are always generated. The selection
is then closed over what the generated code names: the interfaces a selected template implements,
the interface whose view type is a generated record, and any template or interface a generated
field, key, choice argument or choice result refers to (for example through a `ContractId`). Each
type added that way is logged at verbosity 2 with the reason, so a filtered run still compiles.

Each run writes a `.codegen-manifest` file in the output directory: a first line
`# package: <name>` naming the package that owns the directory, a second line
`# runtime: <version>` naming the lowest `Daml.Runtime` the files need (see
[Runtime compatibility](codegen.md#runtime-compatibility)), then every file it emitted,
one relative path per line. The next run into the same directory deletes the files
the previous manifest lists that it no longer emits, along with directories that become
empty, so regenerating from a DAR that dropped a template leaves no stale binding behind. Files
the manifest does not list are never deleted, but a file already sitting at a path the run emits
is overwritten. Commit or ignore the manifest together with the generated sources. The whole
folder is described in [Output folder contract](#output-folder-contract).

An output directory belongs to one package. A run for a different package than the one the
manifest names fails with exit code 1, tells you to give each DAR its own output directory,
and writes and deletes nothing. If the directory holds an earlier build of the same project
under a package name you have since changed, delete the directory (`dotnet clean` for an MSBuild
project) and generate again. A manifest without the `# package:` line, written by an
earlier version, is cleaned up as before and rewritten with the owner.

## Output folder contract

What a run leaves in the output directory (`--output-directory`, the `--out` of `dpm codegen-cs`,
`DamlGeneratedDir` under MSBuild), and what a consumer can rely on across runs.

**Compile `**/*.cs` and nothing else.** The folder also holds `.codegen-manifest` and, with
`--generate-project`, a `.csproj`, a `README.md` and an `icon.png`. Under MSBuild it holds two more
files, `.codegen-version` and `.daml-generated`. None of them is C# source: a
project that compiles every file in the folder fails on the manifest with `CS1024` and `CS1002`.

**Layout.**

- One folder per segment of a namespace: the namespace `Acme.Ledger.Iou` lives in `Acme/Ledger/Iou/`.
  A namespace is the Daml module name, behind the `--namespace` prefix when one is given.
- One file per generated type, named after its C# name (`Iou.cs`), one file per choice argument
  record (`Iou.Transfer.cs`), one file for a module's Daml constants when it has any, one
  `DamlPackage.cs` per module that emits a type (it holds the package id the module's types state,
  see [Daml identity](codegen.md#daml-identity); `DamlPackage_.cs` when a type of the module takes
  that file name), and one registration file, `PackageRegistration.cs`, per Daml package that emits
  a file, a package with only Daml constants included. With `--include-dependencies`, the
  dependency packages' files sit in the same folder under their own namespaces.
- Do not derive Daml names from paths or file names. A C# name is a sanitised rendering of the Daml
  one and can carry a trailing underscore (see [Names that clash](codegen.md#names-that-clash)).
- `--generate-project` adds three files at the root of the folder: `<PackageName>.csproj`
  (`Quickstart.csproj` for the Daml package `quickstart`), `README.md` and `icon.png`.
- A release that changes this layout says so in the upgrading section of its release notes.

**`.codegen-manifest` belongs to the generator.** It sits at the root of the folder. It is plain
text, one entry per line: lines that start with `# ` are metadata (`# package: <name>` is the first
one, `# runtime: <version>` the second), and a reader skips the ones it does not know; every other non-blank line is the path of an
emitted file, relative to the folder, with `/` separators. It lists every file the run emitted,
`--generate-project` files included, and not itself. A run writes it once it has generated
everything and checked the folder, before it writes the generated files, and writes it whole:
whatever you add to it is gone after the next run. A run that fails earlier leaves the previous
manifest as it was.

**What a run overwrites and deletes.**

- It overwrites every path it emits, whether or not the previous manifest lists it, so a hand edit
  to a generated file is lost and a file of yours sitting at an emitted path is replaced.
- It deletes the files the previous manifest lists that it no longer emits, and the directories
  that become empty. A manifest entry that points outside the folder, or into a directory that is a
  symbolic link, is ignored with a warning.
- It deletes nothing else, so in a folder you pass with `-o`, files you add that no manifest lists
  are left alone. A later run can still emit a file at the same path, so keep your own code
  outside the folder. The folder MSBuild owns (`DamlGeneratedDir`, under `obj/` by default)
  is different: `dotnet clean` and a rebuild remove the whole folder, so add nothing of your own to it.
- A folder without a manifest has nothing deleted from it. A file an earlier run left there for a
  type the DAR has since dropped still compiles while its module emits a type, and its `DamlEntity`
  attribute then states the new package id through the module's `DamlPackage` constant: keep the
  manifest with the generated files, or generate into an empty folder.

**One output folder per package.** The manifest's `# package:` line names the owner. A run for
another package is refused: it fails before it writes or deletes anything. A DAR and its
`--include-dependencies` packages are one run, and go in one folder.

**Only exit code 0 means the folder is complete, not the presence of files.** A run can exit 0 with
no `.cs` file at all, for example when `--root` selects nothing. After any non-zero exit, including
a cancelled run, treat the folder as incomplete and regenerate: a run that fails while writing can
already have deleted stale files and rewritten the manifest. The one refusal that changes nothing
is a folder that belongs to another package.

## Standalone DAR-to-proto tool

The DAR to IntermediateDar decode is packaged for standalone publication as
`daml-dar-to-proto`, a runnable jar emitting the schema defined in
`proto/intermediate_dar.proto`.

From `0.6.0-preview.1`, each `v*` release attaches `daml-dar-to-proto-<version>.jar`,
`intermediate_dar-<version>.proto`, a `SHA256SUMS` checksum file and
`intermediate-fixtures-<version>.tar.gz` (for each conformance-corpus DAR, a `.binpb` plus a
canonical-JSON rendering in two tiers, `full/` and `shape/`, with a `manifest.json` recording
each DAR's and each output's SHA-256) to the GitHub release.

```
java -jar daml-dar-to-proto-<version>.jar --dar contracts.dar --out intermediate.binpb
```

The jar's own interface, for reference: `--dar` selects the input, and `--out <path>` or
`--stdout` the output (`--stdout` writes only the proto bytes to stdout, every diagnostic to
stderr), `--schema-only` opts into the patch-version-insensitive schema-mode
decode (the default full decode is patch-version-sensitive and additionally
captures the party expressions that enable typed-actAs codegen), and `--version`
prints the tool's version. Exit codes: 0 on success (and `--help`/`--version`),
1 on runtime failure, 2 on usage error.
