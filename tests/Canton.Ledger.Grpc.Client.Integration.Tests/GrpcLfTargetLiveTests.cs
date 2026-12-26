// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Canton.Ledger.Testing.Localnet;
using Canton.Ledger.Testing.LiveConformance;
using Daml.Runtime.Data;
using Microsoft.Extensions.DependencyInjection;
using Peaceful.Canton.Localnet.Testing;
using Xunit;

namespace Canton.Ledger.Grpc.Client.Integration.Tests;

/// <summary>
/// LocalNet coverage over gRPC for the Daml-LF targets the lane proves live: a DAR built at the
/// target uploads, a contract created through the generated bindings reads back with its payload, and
/// a choice exercised on it commits.
/// </summary>
[Trait("Category", "Integration")]
public class GrpcLfTargetLiveTests
{
    private const string SkipMessage =
        "Skipping: set CANTON_LOCALNET_A_VALIDATOR_1_GRPC_URL, _CLIENT_ID, _CLIENT_SECRET "
        + "(or the legacy un-namespaced CANTON_LOCALNET_* globals) and bring up the localnet "
        + "(canton-localnet up && canton-localnet wait-ready) to run this integration test.";

    [Fact]
    public async Task Lf22Dar_creates_exercises_and_reads_back_a_contract_over_grpc()
    {
        await RunAsync(LfTargetDars.Lf22Path, "grpc-lf22", LfTargetRoundTrips.RunLf22Async);
    }

    [Fact]
    public async Task Lf24Dar_creates_exercises_and_reads_back_a_contract_over_grpc()
    {
        await RunAsync(LfTargetDars.Lf24Path, "grpc-lf24", LfTargetRoundTrips.RunLf24Async);
    }

    private static async Task RunAsync(
        string darPath,
        string partyHint,
        Func<ICantonLedgerClient, string, Party, CancellationToken, Task> roundTrip)
    {
        if (!EndpointDiscovery.IsLocalnetAvailable())
        {
            Assert.Skip(SkipMessage);
        }

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = LocalnetFixture.FromEnvironment();
        var darOutcome = await fixture.UploadDarAsync(darPath, cancellationToken);
        Assert.True(
            darOutcome is DarUploadOutcome.Uploaded or DarUploadOutcome.AlreadyKnown,
            $"Unexpected DAR upload outcome: {darOutcome}");

        var party = await fixture.AllocatePartyAsync(partyHint, cancellationToken: cancellationToken);
        await using var actAsRights = ActAsRightsLease.ForValidator(fixture);
        await actAsRights.GrantAsync(party.PartyId, cancellationToken);

        await using var services = LocalnetLedgerServices.ForValidator(fixture, fixture.ValidatorUserId);
        var client = services.GetRequiredService<ICantonLedgerClient>();
        await roundTrip(client, fixture.ValidatorUserId, new Party(party.PartyId), cancellationToken);
    }
}
