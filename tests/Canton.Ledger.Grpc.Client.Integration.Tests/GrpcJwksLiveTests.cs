// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Testing.Localnet;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Data;
using Microsoft.Extensions.DependencyInjection;
using Peaceful.Canton.Localnet.Testing;
using Xunit;

namespace Canton.Ledger.Grpc.Client.Integration.Tests;

/// <summary>
/// LocalNet coverage for <c>ICantonLedgerClient.GetJwksAsync</c> over gRPC: a synchronizer the participant is not
/// connected to is answered with <c>SYNCHRONIZER_NOT_FOUND</c>. The found path, which needs a party that has
/// signing keys, is covered by the parity suite <c>LedgerExternalSigningParityTests</c>.
/// </summary>
[Trait("Category", "Integration")]
public class GrpcJwksLiveTests
{
    private const string SkipMessage =
        "Skipping: set CANTON_LOCALNET_A_VALIDATOR_1_GRPC_URL, _CLIENT_ID, _CLIENT_SECRET "
        + "(or the legacy un-namespaced CANTON_LOCALNET_* globals) and bring up the localnet "
        + "(canton-localnet up && canton-localnet wait-ready) to run this integration test.";

    private const string UnknownSynchronizer =
        "no-such-synchronizer::1220aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public async Task GetJwksAsync_answers_an_unknown_synchronizer_with_SYNCHRONIZER_NOT_FOUND()
    {
        if (!EndpointDiscovery.IsLocalnetAvailable())
        {
            Assert.Skip(SkipMessage);
        }

        await using var fixture = LocalnetFixture.FromEnvironment();
        var party = await fixture.AllocatePartyAsync("jwks", cancellationToken: TestContext.Current.CancellationToken);
        await using var services = LocalnetLedgerServices.ForValidator(fixture, fixture.ValidatorUserId);
        var client = services.GetRequiredService<ICantonLedgerClient>();

        var act = () => client.GetJwksAsync(
            new SynchronizerId(UnknownSynchronizer),
            new Party(party.PartyId),
            cancellationToken: TestContext.Current.CancellationToken);

        var refusal = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        refusal.ErrorId.Should().Be("SYNCHRONIZER_NOT_FOUND");
        refusal.CommitState.Should().Be(CommitState.NotCommitted);
    }
}
