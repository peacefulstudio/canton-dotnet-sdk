// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Canton.Ledger.Testing.LiveConformance;
using Daml.Runtime.Data;
using Peaceful.Canton.Localnet.Testing;
using Xunit;

#pragma warning disable CANTONREST001

namespace Canton.Ledger.Rest.Client.Integration.Tests;

/// <summary>
/// LocalNet coverage over the JSON Ledger API for the Daml-LF targets the lane proves live: a DAR built
/// at the target uploads, a contract created through the generated bindings reads back with its payload,
/// and a choice exercised on it commits.
/// </summary>
[Trait("Category", "Integration")]
public class RestLfTargetLiveTests
{
    [Fact]
    public async Task Lf22Dar_creates_exercises_and_reads_back_a_contract_over_rest()
    {
        await RunAsync(LfTargetDars.Lf22Path, "rest-lf22", LfTargetRoundTrips.RunLf22Async);
    }

    [Fact]
    public async Task Lf24Dar_creates_exercises_and_reads_back_a_contract_over_rest()
    {
        await RunAsync(LfTargetDars.Lf24Path, "rest-lf24", LfTargetRoundTrips.RunLf24Async);
    }

    private static async Task RunAsync(
        string darPath,
        string partyHint,
        Func<ICantonLedgerClient, string, Party, CancellationToken, Task> roundTrip)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lane = await RestLiveLane.OpenAsync(cancellationToken);
        var darOutcome = await lane.Fixture.UploadDarAsync(darPath, cancellationToken);
        Assert.True(
            darOutcome is DarUploadOutcome.Uploaded or DarUploadOutcome.AlreadyKnown,
            $"Unexpected DAR upload outcome: {darOutcome}");

        var party = await lane.Fixture.AllocatePartyAsync(partyHint, cancellationToken: cancellationToken);
        await lane.GrantActAsAsync(party.PartyId, cancellationToken);
        await roundTrip(lane.LedgerClient, lane.Fixture.ValidatorUserId, new Party(party.PartyId), cancellationToken);
    }
}
