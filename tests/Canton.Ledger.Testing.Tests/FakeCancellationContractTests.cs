// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Daml.Runtime;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Xunit;

namespace Canton.Ledger.Testing.Tests;

public class FakeCancellationContractTests
{
    private static readonly Party Alice = new("alice");
    private static readonly SynchronizerId Sync = (SynchronizerId)"sync1";
    private static readonly ContractId<DemoAsset> AssetId = new("00cid");
    private static readonly byte[] Hash = [1, 2, 3];
    private static readonly PqsFilter OwnerFilter = Filter.Field<DemoHolding>(holding => holding.Owner, "alice");

    private static CommandsSubmission Submission() =>
        CommandsSubmission.Single(new ExerciseCommand(DemoAsset.TemplateId, AssetId, new ChoiceName("Transfer"), DamlRecord.Create()))
            .WithActAs(Alice);

    private static ReassignmentSubmission Reassignment() =>
        ReassignmentSubmission.Of(new UnassignCommand("00cid", (SynchronizerId)"src", (SynchronizerId)"tgt"), Alice);

    private static SignedSubmission Signed() => new(
        new PreparedSubmission(new byte[] { 1, 2 }, new byte[] { 3, 4 }, HashingSchemeVersion.V2, null, null),
        [new PartySignatures(Alice, [new LedgerSignature(SignatureFormat.Der, new byte[] { 9 }, "fp", SigningAlgorithm.EcDsaSha256)])],
        "sub-1");

    private static readonly (string Member, Func<FakeLedgerClient, CancellationToken, Task> Call)[] LedgerMembers =
    [
        ("TryExerciseAsync", (c, t) => c.TryExerciseAsync<string>(
            new ExerciseCommand(DemoAsset.TemplateId, AssetId, new ChoiceName("Transfer"), DamlRecord.Create()), Alice, cancellationToken: t)),
        ("TryCreateAsync", (c, t) => c.TryCreateAsync(new DemoAsset(Alice, Alice, "GOLD", 1m), Alice, cancellationToken: t)),
        ("SubmitAndWaitAsync", (c, t) => c.SubmitAndWaitAsync(Submission(), cancellationToken: t)),
        ("SubmitAndWaitAsync with submitter", (c, t) => c.SubmitAndWaitAsync(Submission(), Alice, cancellationToken: t)),
        ("TrySubmitAndWaitForTransactionAsync", (c, t) => c.TrySubmitAndWaitForTransactionAsync(Submission(), cancellationToken: t)),
        ("TrySubmitAndWaitForTransactionAsync with submitter", (c, t) => c.TrySubmitAndWaitForTransactionAsync(Submission(), Alice, cancellationToken: t)),
        ("TrySubmitAndWaitForTransactionTreeAsync", (c, t) => c.TrySubmitAndWaitForTransactionTreeAsync(Submission(), Alice, cancellationToken: t)),
        ("SubmitAsync", (c, t) => c.SubmitAsync(Submission(), cancellationToken: t)),
        ("SubmitReassignmentAsync", (c, t) => c.SubmitReassignmentAsync(Reassignment(), cancellationToken: t)),
        ("TrySubmitAndWaitForReassignmentAsync", (c, t) => c.TrySubmitAndWaitForReassignmentAsync<DemoAsset>(Reassignment(), cancellationToken: t)),
        ("ExecuteSubmissionAsync", (c, t) => c.ExecuteSubmissionAsync(Signed(), cancellationToken: t)),
        ("ExecuteSubmissionAndWaitAsync", (c, t) => c.ExecuteSubmissionAndWaitAsync(Signed(), cancellationToken: t)),
        ("ExecuteSubmissionAndWaitForTransactionAsync", (c, t) => c.ExecuteSubmissionAndWaitForTransactionAsync(Signed(), Alice, cancellationToken: t)),
        ("PrepareSubmissionAsync", (c, t) => c.PrepareSubmissionAsync(Submission(), cancellationToken: t)),
        ("GetPreferredPackagesAsync", (c, t) => c.GetPreferredPackagesAsync([], cancellationToken: t)),
        ("EstimateTrafficCostAsync", (c, t) => c.EstimateTrafficCostAsync(Submission(), cancellationToken: t)),
        ("GetLedgerEndAsync", (c, t) => c.GetLedgerEndAsync(cancellationToken: t)),
        ("GetConnectedSynchronizersAsync", (c, t) => c.GetConnectedSynchronizersAsync(cancellationToken: t)),
        ("GetLedgerApiVersionAsync", (c, t) => c.GetLedgerApiVersionAsync(cancellationToken: t)),
        ("GetUpdateByOffsetAsync", (c, t) => c.GetUpdateByOffsetAsync(LedgerOffset.At(1), Alice, cancellationToken: t)),
        ("GetUpdateByIdAsync", (c, t) => c.GetUpdateByIdAsync("update-1", Alice, cancellationToken: t)),
        ("GetUpdateTreeByOffsetAsync", (c, t) => c.GetUpdateTreeByOffsetAsync(LedgerOffset.At(1), Alice, cancellationToken: t)),
        ("GetContractAsync", (c, t) => c.GetContractAsync(AssetId, Alice, cancellationToken: t)),
        ("GetEventsByContractIdAsync", (c, t) => c.GetEventsByContractIdAsync(AssetId, Alice, cancellationToken: t)),
        ("GetEventsByContractIdAsync through an interface", (c, t) => c.GetEventsByContractIdAsync<IDemoHoldingView, DemoHoldingView>(
            new ContractId<IDemoHoldingView>("00cid"), Alice, cancellationToken: t)),
        ("GetDisclosureAsync", (c, t) => c.GetDisclosureAsync(AssetId, Alice, cancellationToken: t)),
        ("GetActiveContractsPageAsync", (c, t) => c.GetActiveContractsPageAsync<DemoAsset>(Alice, cancellationToken: t)),
        ("GetLatestPrunedOffsetsAsync", (c, t) => c.GetLatestPrunedOffsetsAsync(cancellationToken: t)),
        ("ConvertRecordTimeToOffsetAsync", (c, t) => c.ConvertRecordTimeToOffsetAsync(DateTimeOffset.UnixEpoch, Sync, cancellationToken: t)),
        ("GetJwksAsync", (c, t) => c.GetJwksAsync(Sync, Alice, cancellationToken: t)),
        ("GetUpdateByHashAsync", (c, t) => c.GetUpdateByHashAsync(Hash, Alice, cancellationToken: t)),
        ("GetCompletionByHashAsync", (c, t) => c.GetCompletionByHashAsync(Hash, cancellationToken: t)),
        ("GetUpdatesPageAsync", (c, t) => c.GetUpdatesPageAsync(Alice, cancellationToken: t)),
    ];

    private static readonly IdentityProviderConfig Config = new("idp-1", false, "https://issuer.invalid", "https://issuer.invalid/jwks", "aud");

    private static readonly (string Member, Func<FakeAdminClient, CancellationToken, Task> Call)[] AdminMembers =
    [
        ("GetParticipantIdAsync", (c, t) => c.GetParticipantIdAsync(t)),
        ("AllocatePartyAsync", (c, t) => c.AllocatePartyAsync("alice", cancellationToken: t)),
        ("GetPartiesAsync", (c, t) => c.GetPartiesAsync([Alice], t)),
        ("ListKnownPartiesAsync", (c, t) => c.ListKnownPartiesAsync(t)),
        ("CreateUserAsync", (c, t) => c.CreateUserAsync("alice", Alice, cancellationToken: t)),
        ("GetUserAsync", (c, t) => c.GetUserAsync("alice", t)),
        ("GrantUserRightsAsync", (c, t) => c.GrantUserRightsAsync("alice", [], t)),
        ("RevokeUserRightsAsync", (c, t) => c.RevokeUserRightsAsync("alice", [], t)),
        ("ListUserRightsAsync", (c, t) => c.ListUserRightsAsync("alice", t)),
        ("ListUsersAsync", (c, t) => c.ListUsersAsync(t)),
        ("UpdateUserAsync", (c, t) => c.UpdateUserAsync("alice", new UserUpdate { IsDeactivated = true }, cancellationToken: t)),
        ("DeleteUserAsync", (c, t) => c.DeleteUserAsync("alice", cancellationToken: t)),
        ("UpdateUserIdentityProviderIdAsync", (c, t) => c.UpdateUserIdentityProviderIdAsync("alice", null, "idp-1", t)),
        ("UpdatePartyDetailsAsync", (c, t) => c.UpdatePartyDetailsAsync(Alice, new PartyUpdate { Annotations = new Dictionary<string, string>() }, cancellationToken: t)),
        ("UpdatePartyIdentityProviderIdAsync", (c, t) => c.UpdatePartyIdentityProviderIdAsync(Alice, null, "idp-1", t)),
        ("GetCommandStatusAsync", (c, t) => c.GetCommandStatusAsync(cancellationToken: t)),
        ("CreateIdentityProviderConfigAsync", (c, t) => c.CreateIdentityProviderConfigAsync(Config, t)),
        ("GetIdentityProviderConfigAsync", (c, t) => c.GetIdentityProviderConfigAsync("idp-1", t)),
        ("ListIdentityProviderConfigsAsync", (c, t) => c.ListIdentityProviderConfigsAsync(t)),
        ("UpdateIdentityProviderConfigAsync", (c, t) => c.UpdateIdentityProviderConfigAsync("idp-1", new IdentityProviderConfigUpdate { Audience = "x" }, t)),
        ("DeleteIdentityProviderConfigAsync", (c, t) => c.DeleteIdentityProviderConfigAsync("idp-1", t)),
        ("UpdateVettedPackagesAsync", (c, t) => c.UpdateVettedPackagesAsync([], cancellationToken: t)),
        ("PruneAsync", (c, t) => c.PruneAsync(1, cancellationToken: t)),
        ("ListKnownPackagesAsync", (c, t) => c.ListKnownPackagesAsync(t)),
        ("ListPackagesAsync", (c, t) => c.ListPackagesAsync(t)),
        ("GetPackageStatusAsync", (c, t) => c.GetPackageStatusAsync("pkg-1", t)),
        ("GetPackageAsync", (c, t) => c.GetPackageAsync("pkg-1", t)),
        ("ListVettedPackagesAsync", (c, t) => c.ListVettedPackagesAsync(cancellationToken: t)),
        ("UploadDarAsync", (c, t) => c.UploadDarAsync([1], cancellationToken: t)),
        ("UploadDarAsync to a synchronizer", (c, t) => c.UploadDarAsync([1], Sync, null, t)),
        ("ValidateDarAsync", (c, t) => c.ValidateDarAsync([1], t)),
        ("ValidateDarAsync on a synchronizer", (c, t) => c.ValidateDarAsync([1], Sync, t)),
        ("GenerateExternalPartyTopologyAsync", (c, t) => c.GenerateExternalPartyTopologyAsync(
            new ExternalPartyTopologyRequest(
                Sync, "ext", new SigningPublicKey(PublicKeyFormat.DerX509SubjectPublicKeyInfo, new byte[] { 7 }, SigningKeySpec.EcP256)),
            t)),
        ("AllocateExternalPartyAsync", (c, t) => c.AllocateExternalPartyAsync(new ExternalPartyAllocation(Sync, [], []), t)),
        ("GetTimeAsync", (c, t) => c.GetTimeAsync(t)),
        ("SetTimeAsync", (c, t) => c.SetTimeAsync(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddSeconds(1), t)),
    ];

    private static readonly (string Member, Func<FakePqsClient, CancellationToken, Task> Call)[] PqsMembers =
    [
        ("QueryAsync", (c, t) => c.QueryAsync<DemoAsset>(t)),
        ("QueryAsync paged", (c, t) => c.QueryAsync<DemoAsset>(new PqsPage(10, 0), t)),
        ("QueryAsync through an interface", (c, t) => c.QueryAsync<IDemoHoldingView, DemoHoldingView>(t)),
        ("QueryAsync through an interface paged", (c, t) => c.QueryAsync<IDemoHoldingView, DemoHoldingView>(new PqsPage(10, 0), t)),
        ("QueryAsync filtered", (c, t) => c.QueryAsync<DemoAsset>(OwnerFilter, t)),
        ("QueryAsync filtered and paged", (c, t) => c.QueryAsync<DemoAsset>(OwnerFilter, new PqsPage(10, 0), t)),
        ("QueryOneAsync", (c, t) => c.QueryOneAsync<DemoAsset>(OwnerFilter, t)),
        ("FetchByIdAsync", (c, t) => c.FetchByIdAsync(AssetId, t)),
        ("FetchByIdAsync through an interface", (c, t) => c.FetchByIdAsync<IDemoHoldingView, DemoHoldingView>(
            new ContractId<IDemoHoldingView>("00cid"), t)),
        ("ExistsAsync", (c, t) => c.ExistsAsync(AssetId, t)),
    ];

    [Fact]
    public async Task Every_unary_ledger_client_member_throws_OperationCanceledException_for_a_cancelled_token()
    {
        var client = FakeLedgerClient.Create().WithLedgerEnd(LedgerOffset.At(5)).Build();

        var answered = await MembersThatDidNotCancel(client, LedgerMembers);

        answered.Should().BeEmpty();
    }

    [Fact]
    public async Task A_cancelled_ledger_client_write_is_not_recorded_and_does_not_advance_the_ledger_end()
    {
        var client = FakeLedgerClient.Create().WithLedgerEnd(LedgerOffset.At(5)).Build();

        await MembersThatDidNotCancel(client, LedgerMembers);

        client.Submissions.Should().BeEmpty();
        client.SubmittedCommandIds.Should().BeEmpty();
        (await client.GetLedgerEndAsync(cancellationToken: TestContext.Current.CancellationToken)).Should().Be(LedgerOffset.At(5));
    }

    [Fact]
    public async Task Every_admin_client_member_throws_OperationCanceledException_for_a_cancelled_token()
    {
        var client = FakeAdminClient.Create().Build();

        var answered = await MembersThatDidNotCancel(client, AdminMembers);

        answered.Should().BeEmpty();
    }

    [Fact]
    public async Task Every_pqs_client_member_throws_OperationCanceledException_for_a_cancelled_token()
    {
        var client = FakePqsClient.Create().Build();

        var answered = await MembersThatDidNotCancel(client, PqsMembers);

        answered.Should().BeEmpty();
    }

    [Fact]
    public async Task A_member_still_answers_with_a_token_that_is_not_cancelled()
    {
        var client = FakeAdminClient.Create().WithParticipantId("participant-1").Build();

        var participantId = await client.GetParticipantIdAsync(TestContext.Current.CancellationToken);

        participantId.Should().Be("participant-1");
    }

    private static async Task<IReadOnlyList<string>> MembersThatDidNotCancel<TClient>(
        TClient client,
        (string Member, Func<TClient, CancellationToken, Task> Call)[] members)
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var answered = new List<string>();

        foreach (var (member, call) in members)
        {
            try
            {
                await call(client, cancelled.Token);
                answered.Add($"{member} answered");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception other)
            {
                answered.Add($"{member} threw {other.GetType().Name}");
            }
        }

        return answered;
    }
}
