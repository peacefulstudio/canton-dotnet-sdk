// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Xunit;

namespace Canton.Ledger.Testing.Tests;

public class FakeAdminClientCallFailureTests
{
    private static readonly Party Alice = new("alice::1220");
    private static readonly SynchronizerId Synchronizer = new("sync-1");
    private static readonly DateTimeOffset Start = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private static readonly LedgerOperationException Unavailable = new(
        "participant unreachable",
        new TransportStatus.Grpc(GrpcStatusCode.Unavailable));

    private static readonly IdentityProviderConfig Config = new("idp-1", false, "issuer", "https://idp.example/jwks", "aud");

    private static readonly IReadOnlyDictionary<string, Func<FakeAdminClient, Task>> Members =
        new Dictionary<string, Func<FakeAdminClient, Task>>
        {
            ["GetParticipantIdAsync"] = client => client.GetParticipantIdAsync(),
            ["AllocatePartyAsync"] = client => client.AllocatePartyAsync("alice"),
            ["GetPartiesAsync"] = client => client.GetPartiesAsync([Alice]),
            ["ListKnownPartiesAsync"] = client => client.ListKnownPartiesAsync(),
            ["CreateUserAsync"] = client => client.CreateUserAsync("alice", Alice),
            ["GetUserAsync"] = client => client.GetUserAsync("alice"),
            ["GrantUserRightsAsync"] = client => client.GrantUserRightsAsync("alice", []),
            ["RevokeUserRightsAsync"] = client => client.RevokeUserRightsAsync("alice", []),
            ["ListUserRightsAsync"] = client => client.ListUserRightsAsync("alice"),
            ["ListUsersAsync"] = client => client.ListUsersAsync(),
            ["UpdateUserAsync"] = client => client.UpdateUserAsync("alice", new UserUpdate { IsDeactivated = true }),
            ["DeleteUserAsync"] = client => client.DeleteUserAsync("alice"),
            ["UpdateUserIdentityProviderIdAsync"] = client => client.UpdateUserIdentityProviderIdAsync("alice", null, "idp-1"),
            ["UpdatePartyDetailsAsync"] = client => client.UpdatePartyDetailsAsync(
                Alice, new PartyUpdate { Annotations = new Dictionary<string, string>() }),
            ["UpdatePartyIdentityProviderIdAsync"] = client => client.UpdatePartyIdentityProviderIdAsync(Alice, null, "idp-1"),
            ["GetCommandStatusAsync"] = client => client.GetCommandStatusAsync(),
            ["CreateIdentityProviderConfigAsync"] = client => client.CreateIdentityProviderConfigAsync(Config),
            ["GetIdentityProviderConfigAsync"] = client => client.GetIdentityProviderConfigAsync("idp-1"),
            ["ListIdentityProviderConfigsAsync"] = client => client.ListIdentityProviderConfigsAsync(),
            ["UpdateIdentityProviderConfigAsync"] = client => client.UpdateIdentityProviderConfigAsync(
                "idp-1", new IdentityProviderConfigUpdate { Audience = "x" }),
            ["DeleteIdentityProviderConfigAsync"] = client => client.DeleteIdentityProviderConfigAsync("idp-1"),
            ["UpdateVettedPackagesAsync"] = client => client.UpdateVettedPackagesAsync([]),
            ["PruneAsync"] = client => client.PruneAsync(10),
            ["ListKnownPackagesAsync"] = client => client.ListKnownPackagesAsync(),
            ["GetPackageAsync"] = client => client.GetPackageAsync("pkg-1"),
            ["ListVettedPackagesAsync"] = client => client.ListVettedPackagesAsync(),
            ["UploadDarAsync"] = client => client.UploadDarAsync([1]),
            ["UploadDarAsyncToASynchronizer"] = client => client.UploadDarAsync([1], Synchronizer, null),
            ["ValidateDarAsync"] = client => client.ValidateDarAsync([1]),
            ["ValidateDarAsyncOnASynchronizer"] = client => client.ValidateDarAsync([1], Synchronizer),
            ["GenerateExternalPartyTopologyAsync"] = client => client.GenerateExternalPartyTopologyAsync(
                new ExternalPartyTopologyRequest(
                    Synchronizer,
                    "ext",
                    new SigningPublicKey(PublicKeyFormat.DerX509SubjectPublicKeyInfo, new byte[] { 7 }, SigningKeySpec.EcP256))),
            ["AllocateExternalPartyAsync"] = client => client.AllocateExternalPartyAsync(
                new ExternalPartyAllocation(Synchronizer, [], [])),
            ["ListPackagesAsync"] = client => client.ListPackagesAsync(),
            ["GetPackageStatusAsync"] = client => client.GetPackageStatusAsync("pkg-1"),
            ["GetTimeAsync"] = client => client.GetTimeAsync(),
            ["SetTimeAsync"] = client => client.SetTimeAsync(Start, Start.AddHours(1)),
        };

    public static TheoryData<string> MemberNames() => [.. Members.Keys];

    [Fact]
    public void Members_names_every_member_of_IAdminClient()
    {
        var declared = typeof(IAdminClient).GetMethods().Select(method => method.Name).Distinct();

        Members.Keys.Should().Contain(declared);
    }

    [Theory]
    [MemberData(nameof(MemberNames))]
    public async Task WithThrowingCallFailure_given_an_exception_raises_that_instance_from_the_task_of_every_member(string member)
    {
        var client = FakeAdminClient.Create().WithThrowingCallFailure(Unavailable).Build();

        var task = Members[member](client);

        var raised = await Assert.ThrowsAsync<LedgerOperationException>(() => task);
        raised.Should().BeSameAs(Unavailable);
    }

    [Fact]
    public async Task WithThrowingCallFailure_given_an_exception_fails_a_member_whose_answer_is_staged()
    {
        var client = FakeAdminClient.Create()
            .WithParticipantId("participant1")
            .WithThrowingCallFailure(Unavailable)
            .Build();

        var act = () => client.GetParticipantIdAsync(TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<LedgerOperationException>()).Which.Should().BeSameAs(Unavailable);
    }

    [Fact]
    public async Task WithThrowingCallFailure_given_a_delegate_fails_only_the_numbered_call_of_one_member()
    {
        var client = FakeAdminClient.Create()
            .WithParticipantId("participant1")
            .WithThrowingCallFailure(call =>
                call is { Member: "GrantUserRightsAsync", CallNumber: 2 } ? Unavailable : null)
            .Build();
        var token = TestContext.Current.CancellationToken;

        await client.GrantUserRightsAsync("alice", [], token);
        (await client.GetParticipantIdAsync(token)).Should().Be("participant1");
        var second = () => client.GrantUserRightsAsync("alice", [], token);
        (await second.Should().ThrowAsync<LedgerOperationException>()).Which.Should().BeSameAs(Unavailable);
        await client.GrantUserRightsAsync("alice", [], token);
    }

    [Fact]
    public async Task WithThrowingCallFailure_given_a_delegate_fails_DeleteUserAsync_for_one_user_only()
    {
        var client = FakeAdminClient.Create()
            .WithThrowingCallFailure(call =>
                call.Member == "DeleteUserAsync" && call.Arguments[0] is "bob" ? Unavailable : null)
            .Build();
        var token = TestContext.Current.CancellationToken;

        await client.DeleteUserAsync("alice", cancellationToken: token);
        var deletingBob = () => client.DeleteUserAsync("bob", cancellationToken: token);

        (await deletingBob.Should().ThrowAsync<LedgerOperationException>()).Which.Should().BeSameAs(Unavailable);
    }

    [Fact]
    public async Task WithThrowingCallFailure_given_a_delegate_returning_null_answers_from_what_was_staged()
    {
        var client = FakeAdminClient.Create()
            .WithUser(new UserDetails("alice", Alice))
            .WithThrowingCallFailure(_ => null)
            .Build();

        var user = await client.GetUserAsync("alice", TestContext.Current.CancellationToken);

        user.Should().Be(new UserDetails("alice", Alice));
    }

    [Fact]
    public async Task WithThrowingCallFailure_given_a_delegate_returning_null_leaves_an_unstaged_member_throwing_NotSupportedException()
    {
        var client = FakeAdminClient.Create().WithThrowingCallFailure(_ => null).Build();

        var act = () => client.GetParticipantIdAsync(TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<NotSupportedException>()).Which.Message.Should().Contain("WithParticipantId");
    }

    [Fact]
    public async Task FakeCall_carries_the_arguments_in_declaration_order_without_the_cancellation_token()
    {
        var calls = new List<FakeCall>();
        var client = FakeAdminClient.Create()
            .WithThrowingCallFailure(call =>
            {
                calls.Add(call);
                return null;
            })
            .Build();
        using var cancellation = new CancellationTokenSource();

        await client.DeleteUserAsync("alice", "idp-1", cancellation.Token);
        await client.DeleteUserAsync("bob", cancellationToken: cancellation.Token);

        calls.Should().HaveCount(2);
        calls[0].Member.Should().Be("DeleteUserAsync");
        calls[0].CallNumber.Should().Be(1);
        calls[0].Arguments.Should().Equal("alice", "idp-1");
        calls[1].CallNumber.Should().Be(2);
        calls[1].Arguments.Should().Equal(new object?[] { "bob", null });
    }

    [Fact]
    public async Task FakeCall_of_each_UploadDarAsync_overload_carries_that_overloads_own_arguments()
    {
        var calls = new List<FakeCall>();
        var client = FakeAdminClient.Create()
            .WithThrowingCallFailure(call =>
            {
                calls.Add(call);
                return null;
            })
            .Build();
        var dar = new byte[] { 1, 2 };
        var token = TestContext.Current.CancellationToken;

        await client.UploadDarAsync(dar, "submission-1", token);
        await client.UploadDarAsync(dar, Synchronizer, "submission-2", token);

        calls.Select(call => call.CallNumber).Should().Equal(1, 2);
        calls[0].Arguments.Should().Equal(dar, "submission-1");
        calls[1].Arguments.Should().Equal(dar, Synchronizer, "submission-2");
    }

    [Fact]
    public async Task WithThrowingCallFailure_lets_an_argument_check_throw_ahead_of_the_staged_failure()
    {
        var client = FakeAdminClient.Create().WithThrowingCallFailure(Unavailable).Build();

        var act = () => client.DeleteUserAsync(" ");

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task SetTimeAsync_failing_through_the_staged_failure_leaves_the_time_where_it_was()
    {
        var client = FakeAdminClient.Create()
            .WithTime(Start)
            .WithThrowingCallFailure(call => call.Member == "SetTimeAsync" ? Unavailable : null)
            .Build();
        var token = TestContext.Current.CancellationToken;

        var act = () => client.SetTimeAsync(Start, Start.AddHours(1), token);

        await act.Should().ThrowAsync<LedgerOperationException>();
        (await client.GetTimeAsync(token)).Should().Be(Start);
    }

    [Fact]
    public void WithThrowingCallFailure_rejects_a_null_exception()
    {
        var act = () => FakeAdminClient.Create().WithThrowingCallFailure((Exception)null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("failure");
    }

    [Fact]
    public void WithThrowingCallFailure_rejects_a_null_delegate()
    {
        var act = () => FakeAdminClient.Create().WithThrowingCallFailure((Func<FakeCall, Exception?>)null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("failureFor");
    }
}
