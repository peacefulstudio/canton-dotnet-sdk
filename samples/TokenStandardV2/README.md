# Token Standard V2 sample

An offline console app showing the Splice Token Standard V2 (CIP-0112) C#
packages composing with `Daml.Runtime` and `Daml.Ledger.Abstractions`. It
constructs a real V2 workflow — an `IHolding` ACS query, a `TransferInstruction`
accept exercised through its typed interface choice, and an `Allocation`
withdraw — assembled into an unsent command submission, all without contacting
a ledger.

## How it is built

Unlike `samples/QuickstartExample` (which references the `src` projects), this
sample references the **published NuGet surface**: the V2 API packages plus
`Daml.Runtime` / `Daml.Ledger.Abstractions`. It is deliberately excluded from
`Daml.Codegen.CSharp.slnx` and from central package management
(`ManagePackageVersionsCentrally=false`) so the tool's own build never tries to
restore not-yet-published packages.

By default, `dotnet restore samples/TokenStandardV2` uses `NuGet.config` and
resolves `Daml.*` / `Splice.*` from nuget.org like any other consumer — no
local feed required. To test against packages that have not been published
yet, populate `local-feed/` with the packed V2 `.nupkg` files and the packed
`Daml.Runtime` / `Daml.Ledger.Abstractions`, then restore with the opt-in
config: `dotnet restore samples/TokenStandardV2 --configfile
samples/TokenStandardV2/NuGet.local-feed.config`, followed by `dotnet build
--no-restore`. CI does this automatically, building the sample against the
freshly packed feed as a focused V2 compile-gate before publishing.

## Isolated package cache

`NuGet.config` pins `globalPackagesFolder` to `.nuget-packages/`, so restores
here never write to the machine-wide `~/.nuget/packages`. `local-feed/` carries
locally packed builds of versions that also exist on nuget.org, and NuGet never
re-fetches a version whose folder already exists — without that pin, one sample
build would leave local packs permanently shadowing the real published packages
for every other project on the machine. Keep the pin, and keep
`.nuget-packages/` out of the feed.

## Package versions

A reader restoring the sample gets pinned versions. The `Daml.*` references take
`$(DamlPackagesVersion)`, which defaults to the repository's `<Version>` from the root
`Directory.Build.props`, so the sample follows each release without a manual step. The
seven `Splice.*` references share `$(SplicePackagesVersion)`, the Splice API version
currently published to nuget.org; Dependabot proposes each bump as one grouped pull request.

CI overrides both properties with `-p:DamlPackagesVersion=0.*-*` and
`-p:SplicePackagesVersion=1.*-*` when it restores against `NuGet.local-feed.config`. That
config's package-source mapping resolves every `Splice.*` / `Daml.*` package **only** from the
private `local-feed` CI packs from the in-progress build, so the float resolves whatever this
repo just packed, which keeps the V2 compile-gate stable across the repo's own version bumps
instead of breaking each time `Directory.Build.props` moves to a new minor.

## Why it references the whole V2 family

The sample references the full V2 API family — including
`transfer-events-v2`, `allocation-instruction-v2`, and `allocation-request-v2`,
which its walkthrough does not directly exercise — so the compile-gate proves the
whole family restores and composes together, not only the packages this sample
touches. `splice-token-standard-utils` is deliberately absent: it emits no C#
types and is not published as a package.

## Trademarks

Canton and Daml are registered trademarks of Digital Asset (Switzerland) GmbH. Digital Asset is not affiliated with, and has not sponsored or endorsed, this SDK.
