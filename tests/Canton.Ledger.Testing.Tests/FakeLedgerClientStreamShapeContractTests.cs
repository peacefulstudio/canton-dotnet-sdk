// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Daml.Runtime;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Streams;
using Xunit;

namespace Canton.Ledger.Testing.Tests;

public class FakeLedgerClientStreamShapeContractTests
{
    private static readonly Party Alice = new("alice");
    private static readonly SynchronizerId Sync = (SynchronizerId)"sync1";
    private static readonly ContractId<DemoAsset> AssetId = new("cid1");
    private static readonly ContractId<IDemoHoldingView> HoldingId = new("cid1");

    [Fact]
    public void WithContractEvents_rejects_an_exercised_event_because_the_acs_delta_shape_never_emits_one()
    {
        var staging = () => FakeLedgerClient.Create().WithContractEvents(ExercisedAsset());

        staging.Should().Throw<ArgumentException>()
            .WithMessage("*WithContractEvents<DemoAsset>*")
            .WithMessage("*Exercised*")
            .WithMessage("*WithLedgerEffects*")
            .Which.ParamName.Should().Be("events");
    }

    [Fact]
    public void WithLedgerEffects_rejects_an_archived_event_because_the_ledger_effects_shape_never_emits_one()
    {
        var staging = () => FakeLedgerClient.Create().WithLedgerEffects(ArchivedAsset());

        staging.Should().Throw<ArgumentException>()
            .WithMessage("*WithLedgerEffects<DemoAsset>*")
            .WithMessage("*Archived*")
            .WithMessage("*WithContractEvents*")
            .Which.ParamName.Should().Be("events");
    }

    [Fact]
    public void WithInterfaceEvents_rejects_an_exercised_event_because_the_acs_delta_shape_never_emits_one()
    {
        var staging = () => FakeLedgerClient.Create()
            .WithInterfaceEvents<IDemoHoldingView, DemoHoldingView>(ExercisedHolding());

        staging.Should().Throw<ArgumentException>()
            .WithMessage("*WithInterfaceEvents<IDemoHoldingView, DemoHoldingView>*")
            .WithMessage("*Exercised*")
            .Which.ParamName.Should().Be("events");
    }

    [Fact]
    public void WithInterfaceLedgerEffects_rejects_an_archived_event_because_the_ledger_effects_shape_never_emits_one()
    {
        var staging = () => FakeLedgerClient.Create()
            .WithInterfaceLedgerEffects<IDemoHoldingView, DemoHoldingView>(ArchivedHolding());

        staging.Should().Throw<ArgumentException>()
            .WithMessage("*WithInterfaceLedgerEffects<IDemoHoldingView, DemoHoldingView>*")
            .WithMessage("*Archived*")
            .Which.ParamName.Should().Be("events");
    }

    [Fact]
    public async Task WithContractEvents_replays_the_created_and_archived_events_the_acs_delta_shape_emits()
    {
        var created = ContractEvents.Created(
            AssetId, new DemoAsset(Alice, Alice, "GOLD", 1m), null, LedgerOffset.At(1), Sync, [Alice]);
        var archived = ArchivedAsset();
        var client = FakeLedgerClient.Create().WithContractEvents(created, archived).Build();

        var replayed = new List<ContractStreamEvent<DemoAsset>>();
        await foreach (var streamEvent in client.SubscribeAsync<DemoAsset>(
            Alice, cancellationToken: TestContext.Current.CancellationToken))
        {
            replayed.Add(streamEvent);
        }

        replayed.Should().Equal(created, archived);
    }

    [Fact]
    public async Task WithLedgerEffects_replays_the_consuming_exercise_that_archives_a_contract()
    {
        var exercised = ExercisedAsset();
        var client = FakeLedgerClient.Create().WithLedgerEffects(exercised).Build();

        var replayed = new List<ContractStreamEvent<DemoAsset>>();
        await foreach (var streamEvent in client.SubscribeLedgerEffectsAsync<DemoAsset>(
            Alice, cancellationToken: TestContext.Current.CancellationToken))
        {
            replayed.Add(streamEvent);
        }

        replayed.Should().Equal(exercised);
    }

    private static ContractStreamEvent<DemoAsset> ExercisedAsset() =>
        ContractEvents.Exercised(
            AssetId, new ChoiceName("Archive"), DamlRecord.Create(), DamlUnit.Instance, true, LedgerOffset.At(2), Sync, [Alice]);

    private static ContractStreamEvent<DemoAsset> ArchivedAsset() =>
        ContractEvents.Archived(AssetId, LedgerOffset.At(2), Sync, [Alice]);

    private static InterfaceStreamEvent<IDemoHoldingView, DemoHoldingView> ExercisedHolding() =>
        InterfaceEvents.Exercised<IDemoHoldingView, DemoHoldingView>(
            HoldingId, new ChoiceName("Archive"), DamlRecord.Create(), DamlUnit.Instance, true, LedgerOffset.At(2), Sync, [Alice]);

    private static InterfaceStreamEvent<IDemoHoldingView, DemoHoldingView> ArchivedHolding() =>
        InterfaceEvents.Archived<IDemoHoldingView, DemoHoldingView>(HoldingId, LedgerOffset.At(2), Sync, [Alice]);
}
