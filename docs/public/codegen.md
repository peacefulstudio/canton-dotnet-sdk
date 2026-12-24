# Code generation

What the C# code generators emit from a Daml `.dar`, how to run them, what a generated template looks like, and how to assemble commands by hand.

Back to the [README](../../README.md).

## Features

- **Strongly-typed contracts**: Generated record types for all Daml templates and data types
- **Choice support**: Typed choice arguments and results, and `Try<Choice>Async` extension methods with one `Party` parameter per controller
- **Interfaces, contract keys and upgrades**: Interface views and implementations, contract-key types and by-key commands, and an upgrade marker on every template
- **JSON serialization**: Built-in support for the JSON Ledger API
- **Modern C#**: Uses C# 12+ features (records, primary constructors, file-scoped namespaces); key-bearing DARs require C# 13 (`partial` property support — .NET 9 SDK or later on the build machine)
- **Nullable reference types**: Full nullable annotation support
- **Cross-platform**: Works on Windows, macOS, and Linux
- **NuGet pipeline**: Generate complete `.csproj` files for publishing DAR dependencies as NuGet packages

## Generate Code

In an application, add `Daml.Codegen.CSharp.MSBuild` and a `<DamlArchive>` item, and `dotnet build`
generates the bindings; the [README Quick Start](../../README.md#quick-start) walks through it. The
package's `DamlCodegenMode` property picks the generator:

- `Standalone` (the default) runs the .NET DAR decoder and the C# emitter bundled in the package. It
  needs no JDK and no dpm, and reads Daml-LF 2.1 to 2.4 and 2.5-rc1.
- `Dpm` runs `dpm codegen-cs`, which needs dpm and a JDK 17 or later and also decodes Daml-LF 1.x DARs
  such as Daml Finance's.

The [MSBuild package README](../../src/Daml.Codegen.CSharp.MSBuild/README.md) lists both modes and every
property.

To run a generator outside MSBuild, call the `dpm codegen-cs` bundle, or the two .NET tools the package
bundles under `tools/net10.0/` (built from `src/Daml.Codegen.DarParser.Cli` and
`src/Daml.Codegen.CSharp.Cli`):

```bash
# One step, with a JDK: decode and emit
dpm codegen-cs --dar ./my-project.dar --out ./generated -n MyCompany.Contracts

# One step, no JDK: the emitter runs the .NET decoder beside it
dotnet Daml.Codegen.CSharp.Cli.dll --dar ./my-project.dar -o ./generated -n MyCompany.Contracts
```

Add `-v 2` to either command for verbose output. Neither writes an intermediate file: the proto
goes from the decoder to the emitter over a pipe. `dpm codegen-cs` finds Java through `JAVA_HOME`
first, then `PATH`.

The output folder holds more than `.cs` files: compile `**/*.cs` and nothing else. The
[output folder contract](cli-reference.md#output-folder-contract) lists the layout, the manifest and what a
run overwrites and deletes.

> **Architecture note.** Code generation is two stages bridged by the IntermediateDar proto: a decoder
> turns the `.dar` into the proto, and the C# emitter (`Daml.Codegen.CSharp.Cli`) turns the proto into
> `.cs` files. The emitter never parses a `.dar` itself: with `--dar` it starts a decoder as a separate
> process and reads the proto from its stdout, and `--intermediate` reads a proto file. Two decoders
> produce the proto: the C# `Daml.Codegen.DarParser.Cli dar2intermediate` used by `Standalone` and by
> `--dar`, and the JVM helper bundled in `dpm codegen-cs`. See [CLI Reference](cli-reference.md).

## Several Commands in One Transaction

A `CommandBatch` (`Daml.Ledger.Abstractions`) takes the generated choice descriptors (`Add`) and
template payloads (`AddCreate`), submits them as one atomic transaction, and hands each command's typed
result back through the handle its `Add` returned. A rejection names every command in the batch, e.g.
`Iou.Transfer ×2: Daml error [...]`.

```csharp
using Canton.Ledger.Abstractions;
using Daml.Ledger.Abstractions;
using Daml.Ledger.Abstractions.Extensions;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using IouContract = Iou.Iou;

var bob = new Party("Bob::1220deadbeef");
var charlie = new Party("Charlie::1220deadbeef");
var firstIou = new ContractId<IouContract>("00abc123");
var secondIou = new ContractId<IouContract>("00def456");

var batch = new CommandBatch();
var first = batch.Add(IouContract.ChoiceTransfer, firstIou, new IouContract.Transfer(NewOwner: charlie));
var second = batch.Add(IouContract.ChoiceTransfer, secondIou, new IouContract.Transfer(NewOwner: charlie));

var results = (await ledgerClient.TrySubmitBatchAsync(batch, bob, workflowId: "iou-handover")).OneOrThrow();
ContractId<IouContract> charliesFirst = results.Get(first);
ContractId<IouContract> charliesSecond = results.Get(second);
```

## Building Commands by Hand

The generated `Try…Async` methods and `CommandBatch` cover the common path. To assemble a submission
yourself, build the commands from the generated types (this is the compiled [`samples/QuickstartExample`](../../samples/QuickstartExample/Program.cs)):

```csharp
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Iou;
using IouContract = Iou.Iou;

var alice = new Party("Alice::1220deadbeef");
var bob = new Party("Bob::1220deadbeef");
var charlie = new Party("Charlie::1220deadbeef");

var iou = new IouContract(
    Issuer: alice,
    Owner: bob,
    Currency: "USD",
    Amount: 1000.00m
);

var createCmd = CreateCommand.For(iou);

var contractId = new ContractId<IouContract>("00abc123");
var transferCmd = contractId.TransferCommand(new IouContract.Transfer(NewOwner: charlie));

var submission = CommandsSubmission.Single(createCmd)
    .WithActAs(alice)
    .WithWorkflowId(new WorkflowId("iou-issuance"));
```

Once a submission commits, don't scan the resulting transaction's
`CreatedContracts` by hand — the `Daml.Runtime.Contracts.TransactionResultExtensions`
helpers project it back to typed contract ids:

```csharp
using Daml.Runtime.Contracts;
using IouContract = Iou.Iou;

// tx is the TransactionResult of a committed submission
ContractId<IouContract> issued = tx.Single<IouContract>();     // throws unless exactly one Iou was created
ContractId<IouContract>? maybe = tx.TrySingle<IouContract>();  // null when none, throws on more than one
```

`All<T>()` returns every created contract of a type, in transaction order;
see [`src/Daml.Runtime/README.md`](../../src/Daml.Runtime/README.md) for the
worked example and the upgrade-safe matching rules.

## Generated Code Example

Given this Daml template (the model vendored at
[`samples/QuickstartExample/daml/Iou.daml`](../../samples/QuickstartExample/daml/Iou.daml)):

```daml
template Iou
  with
    issuer : Party
    owner : Party
    currency : Text
    amount : Decimal
  where
    signatory issuer
    observer owner

    choice Transfer : ContractId Iou
      with
        newOwner : Party
      controller owner
      do create this with owner = newOwner
```

the codegen produces (abridged from the checked-in emitter output at
[`samples/QuickstartExample/Generated/Iou/Iou.cs`](../../samples/QuickstartExample/Generated/Iou/Iou.cs);
elisions marked `…`; the emitter writes every type reference rooted at `global::`, such as
`global::Daml.Runtime.Data.Party`, so no Daml name can shadow one, and the listing drops that
prefix for readability). The C# namespace is the Daml module name, so the `Iou` module lands in
`namespace Iou;` — from another namespace the template is `Iou.Iou`, or bind an alias such as
`using IouContract = Iou.Iou;`:

<!-- snippet: not-compiled: an excerpt of generated code with the package metadata and choice internals elided -->
```csharp
namespace Iou;

/// <summary>
/// Generated from Daml template Iou:Iou
/// </summary>
public sealed partial record Iou(
    [property: DamlFieldAttribute("issuer")] Party Issuer,
    [property: DamlFieldAttribute("owner")] Party Owner,
    [property: DamlFieldAttribute("currency")] string Currency,
    [property: DamlFieldAttribute("amount")] decimal Amount
) : ITemplate, IHasChoices<Iou>, IArchivable<Iou>, IDamlRecord<Iou>
{
    /// <summary>Gets the template identifier.</summary>
    public static Identifier TemplateId { get; } = new(DamlPackage.Id, "Iou", "Iou");

    // … package id/name/version properties, Daml-LF JSON decoder and Archive choice metadata elided …

    /// <summary>Converts this value to a DamlRecord.</summary>
    public DamlRecord ToRecord() => DamlRecord.Create(
        DamlField.Create("issuer", Issuer.ToDamlValue()),
        DamlField.Create("owner", Owner.ToDamlValue()),
        DamlField.Create("currency", new DamlText(Currency)),
        DamlField.Create("amount", new DamlNumeric(Amount))
    );

    /// <summary>Creates an instance from a DamlRecord.</summary>
    public static Iou FromRecord(DamlRecord record) => new Iou(
        Issuer: Party.FromDamlValue(record.GetRequiredField("issuer").As<DamlParty>()),
        Owner: Party.FromDamlValue(record.GetRequiredField("owner").As<DamlParty>()),
        Currency: record.GetRequiredField("currency").As<DamlText>().Value,
        Amount: record.GetRequiredField("amount").As<DamlNumeric>().Value
    );

    /// <summary>
    /// Exercise the Transfer choice.
    /// This choice is consuming and will archive the contract.
    /// </summary>
    public static Choice<Iou, Transfer, ContractId<Iou>> ChoiceTransfer { get; } = new()
    {
        Name = new ChoiceName("Transfer"),
        Consuming = true,
        ArgumentEncoder = arg => arg.ToRecord(),
        ArgumentDecoder = val => Transfer.FromRecord(val.As<DamlRecord>()),
        ResultDecoder = val => new ContractId<Iou>(val.As<DamlContractId>().Value),
        // …
    };
}
```

The same file also emits
`IouExtensions.TryTransferAsync` and `IouSubmissionExtensions.TryCreateAsync`
extension methods that submit through an `ILedgerWriter` (which every `ILedgerClient`
is); the choice-argument record `Iou.Transfer` is emitted alongside in
[`Iou.Transfer.cs`](../../samples/QuickstartExample/Generated/Iou/Iou.Transfer.cs).
See [`samples/QuickstartExample`](../../samples/QuickstartExample/Program.cs) for a
complete, runnable rendition of this shape.

## Registration

Each Daml package that emits a file also gets one generated file, `PackageRegistration.cs`, in the
folder of its first module that declares a template or interface; for a package with only data
types, of its first module that emits a type; and for a package with only Daml constants, of its
first module that emits a file. It carries the package's two assembly attributes (see
[Runtime compatibility](#runtime-compatibility) and [Daml identity](#daml-identity)). When the package
has a template, or an interface with choices, it also holds an internal
`PackageRegistration_<package id>` class with a `[ModuleInitializer]` that registers the package's
templates, interfaces and choices with `GeneratedTypeReaders` when its module is first used. The file
name does not change when the package id does. The JSON Ledger API client finds generated
types only through that registry, so bindings generated before 0.6.0-preview.4, which have no such
file, are carried as raw Daml-LF JSON (`DamlUndecodedJson`) rather than decoded: regenerate every
such binding you read over the JSON Ledger API, dependency packages included.

The output of two generator runs cannot be compiled into the same C# namespace of one assembly:
each run declares a `DamlPackage` class in every namespace where it emits a type, though not in one
that holds only Daml constants (see
[Daml identity](#daml-identity)), so the second one fails with `CS0101`. This applies to several
CLI runs compiled into one project, to a DAR that `Daml.Codegen.CSharp.MSBuild` generates beside
checked-in bindings, and to two runs whose namespaces meet through the `--namespace` prefix rule,
two versions of one package included. Give each DAR its own `--namespace`, or compile each into its
own project. `--namespace` prefixes only the main package's modules: the packages
`--include-dependencies` adds keep their module names, so two runs whose dependencies share a module
name need one project each.

One run, a DAR with its `--include-dependencies` packages, now also refuses two shapes it used to
generate: two modules whose folders differ only by letter case (`Home.Foo` and `Home.FOO`), whose
`DamlPackage.cs` files would be one file on Windows and macOS, and a module of one package whose
namespace runs through the `DamlPackage` class of another package's module, such as a dependency's
`M.DamlPackage.Other` beside the main package's `M`. Within one package the class takes a trailing
underscore instead (`DamlPackage_`).

## Runtime compatibility

Within a stable minor, bindings generated by one patch compile and link on every later patch of
`Daml.Runtime` and `Daml.Ledger.Abstractions`: bindings generated by 0.8.0 build on 0.8.3 and on
every later 0.8.x, so upgrading the runtime within a minor needs no regeneration. Behaviour behind
a generated call may still change in a patch, and the [changelog](../../CHANGELOG.md) says when it
does. A new minor may break generated code: regenerate when you move to one.

Each set of bindings states the lowest runtime it needs, its floor. The floor is not the
generator's version: it moves only when generated code starts to use something a newer runtime
added, and to `X.Y.0` at each new minor. Today's generator stamps `0.8.4`, because the bindings use
the [Daml identity](#daml-identity) attributes that `Daml.Runtime` 0.8.4 added, in two places:

- line 2 of the `.codegen-manifest` the generator writes beside the files, `# runtime: 0.8.4`. A
  build that compiles the files itself can read it and require a runtime of the same minor at or
  above the floor;
- the package's registration file, as
  `[assembly: global::System.Reflection.AssemblyMetadata("Daml.Runtime.MinimumVersion", "0.8.4")]`,
  for copies of the files that lost the manifest. Every package that emits a file has a
  registration file, a package with only Daml constants included. Several packages compiled into
  one assembly each add their own attribute.

`Daml.Codegen.CSharp.MSBuild` checks the floor after the project's references resolve and before
the compiler runs. When the resolved `Daml.Runtime` or `Daml.Ledger.Abstractions` is below the
floor, or on another minor, the build stops with one error in place of the compiler's:

```
error DAML0010: These bindings require Daml.Runtime and Daml.Ledger.Abstractions 0.8.4 or later in the 0.8 line. Resolved 0.8.3.
```

The check reads the version NuGet resolved, or the assembly version for a project or file
reference. It stays silent in a project that references neither package, and for bindings whose
manifest has no `# runtime:` line, which every generator up to 0.8.3 wrote.

## Daml identity

Every generated type that stands for a Daml type says which one, so tooling that reads the bindings,
such as a Roslyn analyzer or an IDE extension, finds the Daml type without re-implementing the
generator's naming rules. `Daml.Runtime` 0.8.4 and later carries two attributes in
`Daml.Runtime.Data`:

- `DamlEntityAttribute(packageId, moduleName, entityName)`, on each generated template, interface,
  record, variant and enum. Parameterised records, interface views, key records, choice-argument
  records and the records behind variant cases carry it too: `Outcome_Win` states the Daml type
  `Outcome.Win`. Variant cases, the `<T>Extensions` and submission helper classes, the constants
  class, the registration class and `DamlPackage` carry none, and neither do the stdlib types
  `Daml.Runtime` writes by hand, such as `Tuple2` and `Either`.
- `DamlPackageAttribute(packageId, packageName, packageVersion)`, on the assembly, once for each
  package compiled into it, in the package's registration file. The version is spelled as the DAR
  spells it.

Module and entity names are in the Daml-LF spelling, the one `TemplateId`, `ChoiceName` and
`DamlField` use: a name with special characters keeps the escaping of the
[Daml-LF name rules](https://docs.canton.network/appdev/reference/daml-lf-reference#names-with-special-characters),
so `Asset'` is `Asset$u0027`. An interface states its Daml name (`Holding`, not `IHolding`), a
generic record its name without type parameters (`Box`), and a choice-argument record emitted
inside its template states its own module and name, not the template's.

The package id is written once per module, in a constant, and every type of the module reads it
from there: the attribute, a template's `TemplateId` and `PackageId`, and an interface's
`InterfaceId`, `PackageId` and type descriptor. No file of a type spells out its own package id, so
when a package id changes, only the `DamlPackage.cs` of each module and the package's registration
file change, and the values the members return stay what they were. `UpgradedPackageId`, which names
the package an upgrade replaces, keeps its id as a literal. Shown for `richtypes`:

<!-- snippet: not-compiled: an excerpt of generated code -->
```csharp
// RichTypes/DamlPackage.cs: one per emitted module
namespace Daml.Codegen.Testing.Conformance.RichTypes;

internal static class DamlPackage
{
    internal const string Id = "3acb9f11503a1c56db40eb057c7f630247329f66bde28d381d31955a1b334a2c";
}

// RichTypes/Profile.cs
[global::Daml.Runtime.Data.DamlEntityAttribute(global::Daml.Codegen.Testing.Conformance.RichTypes.DamlPackage.Id, "RichTypes", "Profile")]
public sealed record Profile(/* … */)

// RichTypes/Asset.cs
[global::Daml.Runtime.Data.DamlEntityAttribute(global::Daml.Codegen.Testing.Conformance.RichTypes.DamlPackage.Id, "RichTypes", "Asset")]
public sealed partial record Asset(/* … */) : ITemplate /* , … */
{
    public static global::Daml.Runtime.Data.Identifier TemplateId { get; } = new(global::Daml.Codegen.Testing.Conformance.RichTypes.DamlPackage.Id, "RichTypes", "Asset");

    public static string PackageId => global::Daml.Codegen.Testing.Conformance.RichTypes.DamlPackage.Id;
}

// RichTypes/PackageRegistration.cs
[assembly: global::Daml.Runtime.Data.DamlPackageAttribute("3acb9f11503a1c56db40eb057c7f630247329f66bde28d381d31955a1b334a2c", "richtypes-h07285b495f9e", "0.0.1")]
```

`DamlPackage` is internal and named `DamlPackage` in every module that emits a type; it takes a
trailing underscore (`DamlPackage_`) when a type of the module, or a namespace below it, already has
that name. A Roslyn reader sees the attribute arguments, the package id included, both in the
source and in a compiled reference. Read the identity from the attribute, never from the constant:
the constant is internal and its name is not part of the contract.

The three strings of `DamlEntity` identify the Daml type on their own. `DamlPackage`, which adds the
package's name and version, is an optional lookup by package id in the assembly that declares the
type, and it is not always there: the generated stdlib types `Daml.Runtime` ships, such as
`Validation` and `Minstd`, carry `DamlEntity` with the id of the Daml package that declares them,
but `Daml.Runtime` carries no `DamlPackage` attribute. Bindings generated before 0.8.4, binding
packages already published with an earlier generator included, carry neither attribute: in bindings the generator wrote, read a
missing attribute on a template, interface, record, variant or enum as "generated by an earlier
version". The stdlib types `Daml.Runtime` writes by hand, such as `Either`, `Tuple2` and
`DayOfWeek`, are the exception: they ship in 0.8.4 and carry no `DamlEntity`.

## Choice results

A template choice that returns contract ids returns exactly what the choice returned:
`ContractId T` is `ExerciseOutcome<ContractId<T>>`, `Optional (ContractId T)` is
`ExerciseOutcome<ContractId<T>?>`, `[ContractId T]` is
`ExerciseOutcome<IReadOnlyList<ContractId<T>>>`, and a tuple is `ExerciseOutcome<Tuple2<A, B>>`,
read through `_1` and `_2`. The result is read from the choice's own exercise, so a contract the
same transaction created for another reason cannot change it, and there is no generated
`<Choice>Result` wrapper record. Generated code compiles on its floor runtime and every later patch
of that minor; regenerate when you move to a new minor (see
[Runtime compatibility](#runtime-compatibility)).

## Names that clash

Codegen keeps a Daml name as the C# name wherever it compiles. A record, variant or template named
like one of its generated members (`ToRecord`, `FromRecord`, `Equals`, `Tag`, `TemplateId` and the
rest), or a record or template field named like a generated property, is emitted with one trailing
underscore (`ToRecord_`) and every reference follows. Each rename is a codegen warning naming the
package, module, entity and emitted name; the Daml name, the template id and the wire names do not
change. Where two Daml names would make the generated types clash and no rename can fix it, such as
a type named like the `<T>Extensions` class of another declaration, a variant constructor named like
a member of its variant, or a module namespace spelled like a type another module emits, codegen
stops with an error naming both Daml identifiers: rename one of them in Daml.
