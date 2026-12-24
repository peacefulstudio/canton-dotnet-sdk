# Daml.Ledger.Abstractions.Testing.Conformance

Behavioral conformance kit for `ILedgerClient` implementations: an abstract
xUnit base class, `LedgerClientConformanceTests<TProbe>`, that verifies the
behavioral contract `Daml.Ledger.Abstractions` documents but cannot enforce
by itself.

Part of the [Canton .NET SDK](https://github.com/peacefulstudio/canton-dotnet-sdk).

This kit is for *implementers* of `ILedgerClient`. To unit-test
*application code* that consumes an `ILedgerClient`, don't hand-roll a fake
— use `Canton.Ledger.Testing` (published from
[`canton-dotnet-sdk`](https://github.com/peacefulstudio/canton-dotnet-sdk)):
its `FakeLedgerClient` is a stageable in-memory implementation, with
builders for the fiddly event/result types and no mocking framework
required.

## Installation

```bash
dotnet add package Daml.Ledger.Abstractions.Testing.Conformance --version 0.8.4
```

A transport package subclasses it, supplying a client factory and the
submitter whose visibility scopes the reads. `TProbe` is a Daml template in the
template family (`ITemplate, IDamlRecord<TProbe>`) that also implements the kit's own
interface, `IConformanceProbe` (`IImplements<IConformanceProbe>`):

```csharp
public class MyClientConformanceTests : LedgerClientConformanceTests<MyProbeTemplate>
{
    protected override ILedgerClient CreateClient() => MyClientFactory.CreateSeeded();

    protected override SubmitterInfo Reader { get; } = new Party("alice");
}
```

A generated template is emitted `partial`, so add the interface in a partial declaration in
the same assembly:

```csharp
public sealed partial record MyProbeTemplate : IImplements<IConformanceProbe>;
```

A probe compiled into another assembly cannot take a partial declaration, so hand-write the
probe there: a record implementing `ITemplate`, `IDamlRecord<TProbe>` and
`IImplements<IConformanceProbe>`.

## Two read families

An `ILedgerStreamer` reads each contract two ways: by its template, and through a Daml
interface it implements, where the participant computes a view of the contract. The kit owns
one interface for the second, `IConformanceProbe`, with the view `ConformanceProbeView`
(one `Numeric` field, `amount`). Its Daml identity is module `Conformance.Kit`, entity
`ConformanceProbe`, package name `conformancekit-hddd04e2d0e6f`, package id
`40acda968038dce8336b3272860ef8687a1e925349b5d89a662ceac0a77e72d4`, version `0.1.0`: the identity of the
DAR that `ConformanceKitDar.Open()` returns.

Every stream check runs once per family. Each interface check carries the name of its
template check with an `Interface_` prefix (`Interface_active_snapshot_ends_with_a_terminal_Checkpoint`,
`Interface_bounded_subscription_delivers_the_event_at_toOffset_then_completes`),
so the run output shows which family failed or was skipped and you can filter one family.
Six further interface checks have no template twin. Three of them,
`Interface_SubscribeActiveAsync_throws_ArgumentNullException_for_a_null_ViewDescriptor` and its
`SubscribeAsync` and `SubscribeLedgerEffectsAsync` siblings, fail an interface read that does not
throw `ArgumentNullException` at the call for a null `ViewDescriptor`. The other three,
`Interface_active_snapshot_serves_the_template_contracts_with_the_view_amount_42_5` and its
`acs_delta_subscription` and `ledger_effects_subscription` siblings, fail an interface read that
serves other contract ids or offsets than the template read of the same window, a snapshot `Created`
row under another `SynchronizerId` than the template snapshot, or a `Created` row whose view
`amount` is not `42.5`.

## Covered contracts

- **Cancellation** — a cancelled live subscription surfaces
  `OperationCanceledException`, not an in-band error, whether the token is cancelled before
  enumeration starts or while the subscription is idle with its next read pending. The idle shape
  needs a live subscription (no `toOffset`) that stays open after its last seeded row: one that
  completes on its own fails. Checked on both families.
- **Unclassified surfacing** — a snapshot row the projector cannot classify is
  yielded as `Unclassified`, never silently dropped. Checked on both families.
- **Terminal snapshot checkpoint** — the snapshot always ends with a single
  terminal `Checkpoint`, and the seeded active rows precede it. Checked on both families.
- **Empty-snapshot checkpoint** — a snapshot with no active contracts (taken at
  `EmptySnapshotOffset`, `LedgerOffset.Begin` by default) still ends with that single
  terminal `Checkpoint`. Checked on both families.
- **Fault surfacing (opt-in)** — a mid-snapshot transport fault surfaces in-band as a
  terminal `AcsSnapshotEntry<T>.StreamError` in place of the `Checkpoint`, never thrown,
  so a caller draining the snapshot handles faults as values; the interface snapshot
  surfaces it as an `InterfaceAcsSnapshotEntry<IConformanceProbe, ConformanceProbeView>.StreamError`.
  Skipped unless the adopter
  overrides `CreateFaultingSnapshotClient()` to return a client whose snapshots fault
  mid-stream; the default returns `null` because inducing a deterministic mid-snapshot
  fault is transport-specific.
- **Offset boundaries `(fromOffset, toOffset]`** — `fromOffset` is exclusive, so
  resuming from a returned offset does not re-deliver the event at it and delivers exactly the
  events after it (a resumed read that returns nothing fails);
  `toOffset` is inclusive and terminal, so a bounded subscription delivers the
  event at `toOffset` and then completes. Checked on both families.
- **Stream shapes** — the ACS-delta subscription conveys archival as a
  first-class `Archived` event and never an `Exercised`; the ledger-effects
  subscription conveys it as a consuming `Exercised` and never an `Archived`.
  Each shape is checked in both directions: emitting the wrong variant fails,
  and so does dropping archival altogether, because the signal a shape exists to
  carry cannot be missing from a stream that claims to carry it. Neither bounded window may end in a
  transport `StreamError`. Checked on both families.
- **Required view descriptor** — each interface read (`SubscribeActiveAsync`, `SubscribeAsync`,
  `SubscribeLedgerEffectsAsync`) called with a `null` `ViewDescriptor` throws
  `ArgumentNullException` at the call, before the stream is enumerated, so a missing descriptor
  fails fast instead of on the first `MoveNextAsync`. Interface only.
- **Rendered view** — each interface read serves the template read's `Created` contracts, coerced
  through `ToInterfaceContractId<TProbe, IConformanceProbe>`, at the same offsets, and every
  `Created` row carries a `ConformanceProbeView` whose `amount` is `42.5`. The snapshot rows also
  carry the same `SynchronizerId` as the template snapshot rows. Checked on the snapshot, the
  ACS-delta window and the ledger-effects window. Interface only.
- **Non-termination failure mode** — every stream the contract requires to
  terminate is enumerated under a time budget (`StreamTimeout`, default 30s;
  override to widen). A stream that never terminates fails loudly with a
  contract-naming message instead of hanging the run.
- **Submitter authority (opt-in)** — `SubmitAndWaitAsync` and
  `TrySubmitAndWaitForTransactionAsync` apply the `submitter` parameter
  authoritatively via `CommandsSubmission.WithSubmitter`, overwriting any
  `ActAs` already set on the submission, rather than dispatching whatever the
  caller pre-set. Skipped unless the adopter overrides `CreateWriteFixture()`
  to return a client that accepts a submission from one party and rejects it
  from another.
- **Command-id deduplication (opt-in)** — `TryExerciseAsync` and `TryCreateAsync`
  dispatch a caller-supplied `commandId` to the participant verbatim, and mint a
  fresh one only when the caller omits it, never leaving the participant's
  `command_id` unset. Both directions are checked: a client that mints over the
  supplied id breaks the first, a client that never mints breaks the second, and
  each is a distinct fault. Skipped unless the adopter overrides
  `CreateCommandIdFixture()`.

Ten of the thirty-four checks belong to the three opt-in families above: they skip, rather than
fail, while the corresponding factory stays at its `null` default. A green run therefore
reports your configuration as well as your correctness; the skips in the run output name which
opt-in families your configuration omits.

## Seeding requirement

`CreateClient()` must return a client seeded with the canonical conformance
scenario:

- at least one active `TProbe` contract and one row the transport cannot fully
  classify (e.g. a missing synchronizer id);
- the same snapshot rows through the interface read, `SubscribeActiveAsync(IConformanceProbe.View, …)`:
  each probe contract under the same contract id, offset and synchronizer id, carrying a
  `ConformanceProbeView` with `amount` `42.5`, and the unclassifiable row still
  unclassifiable (an interface read that finds no view for it surfaces it as `Unclassified`);
- an empty interface snapshot at `EmptySnapshotOffset` too;
- at least one event on the `SubscribeAsync` stream at a known offset, and at least one more event
  after the first position of that stream (the exclusive-`fromOffset` check resumes from the first
  position and requires the events after it), with the `(fromOffset, toOffset]` bounds honored;
- one archived `TProbe` at an offset no later than the seeded ledger end,
  reaching the `SubscribeAsync` stream as an `Archived` event and the
  `SubscribeLedgerEffectsAsync` stream as a consuming `Exercised` event — the
  two shape checks read the archival signal itself, not only the absence of the
  wrong variant, so a scenario that archives nothing fails both;
- the same stream rows through the interface reads, `SubscribeAsync(IConformanceProbe.View, …)` and
  `SubscribeLedgerEffectsAsync(IConformanceProbe.View, …)`: each probe contract under the same
  contract id and offset with the `ConformanceProbeView` carrying `amount` `42.5`, its archival as an
  `Archived` event on the first and a consuming `Exercised` event on the second, the same
  `(fromOffset, toOffset]` bounds, at least one event after the first position, and a live
  subscription that stays open after its last seeded row and honors cancellation;
- each interface read throwing `ArgumentNullException` at the call for a `null` `ViewDescriptor`, not
  on the first `MoveNextAsync`: guard in a non-iterator method and delegate to the iterator;
- on a wire-level double (a participant stub behind a gRPC or JSON transport), the kit interface
  listed in the implemented interfaces of the probe's archived and consuming exercised events: an
  interface stream matches those two events only through that list, so without it both interface
  shape checks fail;
- `GetLedgerEndAsync` returning the seeded ledger end;
- an empty active-contract-set snapshot at `EmptySnapshotOffset` (defaults to
  `LedgerOffset.Begin`; override it if your transport rejects an active-contract-set
  query at offset 0 with `INVALID_ARGUMENT`, pointing it at a known-empty offset);
- a live subscription (no `toOffset`) that replays the seeded rows, then stays open until its token is
  cancelled and throws `OperationCanceledException` from the pending read; a seeded stream that
  completes on its own, or that checks the token only when enumeration starts, fails.

The inherited `[Fact]` methods then exercise that seeded client against the
documented contract.

To also cover the fault path, override `CreateFaultingSnapshotClient()` to return a
separate client whose snapshots fault mid-stream, the interface snapshot included
(yielding a terminal `StreamError` and no `Checkpoint`). Leaving it at its `null` default
skips only the two fault-surfacing checks.

A wire-level double builds the interface's wire identity, on the view and in the implemented
interfaces of the archived and exercised events, from `IConformanceProbe.InterfaceId` rather than
from copied strings, so a later change of the interface's package id reaches the double without an edit.

The interface identity is that of the embedded DAR, so a wire-level double and a live
participant answer to the same id. To run the kit against a live participant, see
[Running the kit against a live participant](#running-the-kit-against-a-live-participant).

To also cover submitter authority, override `CreateWriteFixture()` to return a
`WriteConformanceFixture`: a fresh client plus a submission it accepts from an
`Authorized` party and rejects from an `Unauthorized` one. Leaving it at its `null`
default skips only the submitter-authority checks.

To also cover command-id deduplication, override `CreateCommandIdFixture()` to return a
`CommandIdConformanceFixture`: a fresh client, one exercise and one create it accepts
(each forwarding the fixture's `CommandId?` argument to the call's `commandId` parameter
verbatim, `null` included), and a read-back of the `command_id` the participant recorded
for the submission just dispatched — as a raw string, so an unset id reads back as `null`
rather than being smuggled past the check by a `default(CommandId)`. Leaving it at its
`null` default skips only the command-id checks.

## Running the kit against a live participant

The kit ships the Daml interface behind `IConformanceProbe` as a DAR. To run the checks
against a real participant:

1. Upload `ConformanceKitDar.Open()` to the participant.
2. Declare your probe template an `interface instance` of `Conformance.Kit:ConformanceProbe`,
   with a view whose `amount` is `42.5`, in a Daml package that depends on that DAR, and upload
   that package too.
3. Seed the canonical scenario (see "Seeding requirement") with a party of your own: active
   probe contracts, one contract the transport cannot classify, and one archived probe. Take
   `EmptySnapshotOffset` from the ledger end before you seed.
4. Override `CreateClient()` to return a client over that state. For the opt-in families,
   override `CreateWriteFixture()` and `CreateCommandIdFixture()` to submit as a party other than
   `Reader`, so their writes leave the reader's snapshot alone, and `CreateFaultingSnapshotClient()`
   to wrap your transport so a snapshot ends in one `StreamError` and no `Checkpoint`.

```csharp
await using var dar = ConformanceKitDar.Open();
await participant.UploadDarAsync(dar);
```

Requests go out by package name (`#conformancekit-hddd04e2d0e6f:Conformance.Kit:ConformanceProbe`);
responses carry the package id, which the kit compares against `IConformanceProbe.InterfaceId`.

## Writing those fixtures

Each of those overrides wants a client that proves one behavior and nothing else, and
`ILedgerClient` has twelve members. Derive from `NotSupportedLedgerClient`, the abstract
base this package publishes: every member is `virtual` and all but `Dispose` throw
`NotSupportedException`, so a fake overrides the ones its check drives and stubs none of
the rest.

```csharp
private sealed class LedgerEndOnlyClient : NotSupportedLedgerClient
{
    public override Task<LedgerOffset> GetLedgerEndAsync(
        TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(LedgerOffset.At(42));
}
```

The kit's own command-id, submitter-authority and cancellation fakes are built that way;
it is published rather than kept test-project-private so a transport author writing
fixtures of their own pays the twelve-member tax once.

Not for production use.

## Trademarks

Canton and Daml are registered trademarks of Digital Asset (Switzerland) GmbH. Digital Asset is not affiliated with, and has not sponsored or endorsed, this SDK.
