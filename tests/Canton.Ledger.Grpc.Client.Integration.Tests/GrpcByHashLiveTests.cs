// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Testing.Localnet;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Data;
using Daml.Runtime.Commands;
using Daml.Runtime.Outcomes;
using Microsoft.Extensions.DependencyInjection;
using Peaceful.Canton.Localnet.Testing;
using Xunit;

namespace Canton.Ledger.Grpc.Client.Integration.Tests;

/// <summary>
/// LocalNet coverage for <c>ICantonLedgerClient.GetUpdateByHashAsync</c> and <c>GetCompletionByHashAsync</c>
/// over gRPC: a transaction hash the participant never prepared is answered with the not-found error id of
/// each RPC. The found path, which needs an externally signed submission, is covered by the parity suite
/// <c>LedgerExternalSigningParityTests</c>.
/// </summary>
[Trait("Category", "Integration")]
public class GrpcByHashLiveTests
{
    private const string SkipMessage =
        "Skipping: set CANTON_LOCALNET_A_VALIDATOR_1_GRPC_URL, _CLIENT_ID, _CLIENT_SECRET "
        + "(or the legacy un-namespaced CANTON_LOCALNET_* globals) and bring up the localnet "
        + "(canton-localnet up && canton-localnet wait-ready) to run this integration test.";

    private static readonly byte[] UnknownHash = Enumerable.Repeat((byte)0xab, 32).ToArray();

    [Fact]
    public async Task GetUpdateByHashAsync_answers_an_unknown_hash_with_UPDATE_NOT_FOUND()
    {
        if (!EndpointDiscovery.IsLocalnetAvailable())
        {
            Assert.Skip(SkipMessage);
        }

        await using var fixture = LocalnetFixture.FromEnvironment();
        var party = await fixture.AllocatePartyAsync("by-hash", cancellationToken: TestContext.Current.CancellationToken);
        await using var actAsRights = ActAsRightsLease.ForValidator(fixture);
        await actAsRights.GrantAsync(party.PartyId, TestContext.Current.CancellationToken);
        await using var services = LocalnetLedgerServices.ForValidator(fixture, fixture.ValidatorUserId);
        var client = services.GetRequiredService<ICantonLedgerClient>();

        var act = () => client.GetUpdateByHashAsync(
            UnknownHash,
            new SubmitterInfo(new Party(party.PartyId)),
            cancellationToken: TestContext.Current.CancellationToken);

        var refusal = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        refusal.ErrorId.Should().Be("UPDATE_NOT_FOUND");
        refusal.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public async Task GetCompletionByHashAsync_answers_an_unknown_hash_with_COMPLETION_NOT_FOUND()
    {
        if (!EndpointDiscovery.IsLocalnetAvailable())
        {
            Assert.Skip(SkipMessage);
        }

        await using var fixture = LocalnetFixture.FromEnvironment();
        var party = await fixture.AllocatePartyAsync("by-hash-completion", cancellationToken: TestContext.Current.CancellationToken);
        await using var actAsRights = ActAsRightsLease.ForValidator(fixture);
        await actAsRights.GrantAsync(party.PartyId, TestContext.Current.CancellationToken);
        await using var services = LocalnetLedgerServices.ForValidator(fixture, fixture.ValidatorUserId);
        var client = services.GetRequiredService<ICantonLedgerClient>();

        var act = () => client.GetCompletionByHashAsync(
            UnknownHash, cancellationToken: TestContext.Current.CancellationToken);

        var refusal = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        refusal.ErrorId.Should().Be("COMPLETION_NOT_FOUND");
        refusal.CommitState.Should().Be(CommitState.NotCommitted);
    }
}
