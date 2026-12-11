// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Daml.Runtime.Commands;
using Xunit;

#pragma warning disable CANTONREST001

namespace Canton.Ledger.Rest.Client.Integration.Tests;

/// <summary>
/// LocalNet conformance coverage for <c>POST /v2/updates/update-by-hash</c> and
/// <c>POST /v2/commands/completion-by-hash</c> through the typed client: a transaction hash the participant
/// never prepared is answered with the not-found error id of each route. The found path, which needs an
/// externally signed submission, is covered by the parity suite <c>LedgerExternalSigningParityTests</c>.
/// </summary>
[Trait("Category", "Integration")]
public class RestByHashLiveTests
{
    private static readonly byte[] UnknownHash = Enumerable.Repeat((byte)0xab, 32).ToArray();

    [Fact]
    public async Task GetUpdateByHashAsync_answers_an_unknown_hash_with_UPDATE_NOT_FOUND()
    {
        await using var lane = await RestLiveLane.OpenAsync(TestContext.Current.CancellationToken);
        var party = await lane.Fixture.AllocatePartyAsync("rest-by-hash", cancellationToken: TestContext.Current.CancellationToken);
        await lane.GrantActAsAsync(party.PartyId, TestContext.Current.CancellationToken);

        var act = () => lane.LedgerClient.GetUpdateByHashAsync(
            UnknownHash,
            new SubmitterInfo(new Party(party.PartyId), new HashSet<Party>()),
            cancellationToken: TestContext.Current.CancellationToken);

        var refusal = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        refusal.ErrorId.Should().Be("UPDATE_NOT_FOUND");
        refusal.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public async Task GetCompletionByHashAsync_answers_an_unknown_hash_with_COMPLETION_NOT_FOUND()
    {
        await using var lane = await RestLiveLane.OpenAsync(TestContext.Current.CancellationToken);
        var party = await lane.Fixture.AllocatePartyAsync("rest-by-hash-completion", cancellationToken: TestContext.Current.CancellationToken);
        await lane.GrantActAsAsync(party.PartyId, TestContext.Current.CancellationToken);

        var act = () => lane.LedgerClient.GetCompletionByHashAsync(
            UnknownHash, cancellationToken: TestContext.Current.CancellationToken);

        var refusal = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        refusal.ErrorId.Should().Be("COMPLETION_NOT_FOUND");
        refusal.CommitState.Should().Be(CommitState.NotCommitted);
    }
}
