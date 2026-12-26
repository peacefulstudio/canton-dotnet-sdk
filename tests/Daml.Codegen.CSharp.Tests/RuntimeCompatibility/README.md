# Runtime compatibility fixtures

`RuntimeCompatibilityTests` keeps the runtime compatibility rule in
[`docs/public/codegen.md`](../../../docs/public/codegen.md#runtime-compatibility) true in both directions.

## `0.8.0/Generated/`: bindings the released 0.8.0 generator emitted

They must keep compiling on today's `Daml.Runtime` and `Daml.Ledger.Abstractions`. They are frozen
output, never regenerated and never edited: a change that makes one stop compiling breaks the
rule, and the fix belongs in the runtime.

They were produced by the published `Daml.Codegen.CSharp.MSBuild` 0.8.0 package (nupkg sha256
`6e9ac13f77a1651f199f2a21ab782fad9bc6baeee767f11f48525da765db024f`), running its bundled
`tools/net10.0/Daml.Codegen.DarParser.Cli.dll dar2intermediate` and then
`tools/net10.0/Daml.Codegen.CSharp.Cli.dll --intermediate` with no other option, over:

| Folder | DAR |
|---|---|
| `richtypes` | `conformance/richtypes/richtypes.dar` |
| `contractkeys` | `conformance/contractkeys/contractkeys.dar` |
| `splice-api-token-metadata-v1` | the `splice-api-token-metadata-v1` snapshot DAR pinned in `Snapshots/splice-dars.manifest` |

The `.codegen-manifest` each run wrote is left out.

The three corpora are the smallest set that references every `global::Daml.Runtime.*` and
`global::Daml.Ledger.*` symbol (110 of them) that the 0.8.0 bindings of `richtypes`,
`contractkeys`, `defaulttarget` and the Splice wallet with its dependencies (597 files) reference: `richtypes` covers records, variants, enums, templates, choices, interfaces
and the stdlib collection types, `contractkeys` adds contract keys and by-key commands, and
`splice-api-token-metadata-v1` adds `Daml.Runtime.Stdlib.RelTime`. `defaulttarget` adds no symbol
the first two lack. `collectionoptionals` is left out: the 0.8.0 generator emitted C# for it that
compiles on no runtime, a generator bug fixed in 0.8.2.

## `FloorRuntime/`: the runtime the bindings stamp

Not in the tree: the build copies `Daml.Runtime` and `Daml.Ledger.Abstractions` at
`RuntimeFloorVersion` (the test project's property, fetched with `PackageDownload`) into the test
output, and today's bindings must compile against them. `FloorRuntime_is_the_floor_the_emitter_stamps`
fails when the floor the emitter stamps and `RuntimeFloorVersion` disagree; move them together.

At a new minor the floor moves to that minor's `X.Y.0`: replace `0.8.0/` with the bindings of the
new floor's released generator, produced the same way.
