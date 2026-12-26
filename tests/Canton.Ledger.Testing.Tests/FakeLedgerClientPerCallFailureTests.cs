// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Daml.Ledger.Abstractions;
using Daml.Runtime;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Xunit;

namespace Canton.Ledger.Testing.Tests;

public class FakeLedgerClientPerCallFailureTests
{
    private static readonly Party Alice = new("alice");
    private static readonly SubmitterInfo Submitter = (SubmitterInfo)Alice;

    private static readonly LedgerOperationException NotFound = new(
        "contract not found",
        new TransportStatus.Grpc(GrpcStatusCode.NotFound),
        CommitState.NotCommitted,
        DamlErrorCategory.InvalidGivenCurrentSystemStateResourceMissing,
        "CONTRACT_NOT_FOUND",
        metadata: null,
        innerException: null);

    private static CreatedContract<DemoAsset> ContractWithId(string id) =>
        new(new ContractId<DemoAsset>(id), new DemoAsset(Alice, Alice, "GOLD", 1m), null, [Alice]);

    private static CommandsSubmission Submission() => CommandsSubmission
        .Single(CreateCommand.For(new DemoAsset(Alice, Alice, "GOLD", 1m)))
        .WithActAs(Alice);

    [Fact]
    public async Task WithThrowingCallFailure_given_a_delegate_fails_only_the_numbered_call_of_one_member()
    {
        var client = FakeLedgerClient.Create()
            .WithLedgerEnd(LedgerOffset.At(7))
            .WithLedgerApiVersion("3.8.1")
            .WithThrowingCallFailure(call =>
                call is { Member: "GetLedgerEndAsync", CallNumber: 2 } ? NotFound : null)
            .Build();
        var token = TestContext.Current.CancellationToken;

        (await client.GetLedgerEndAsync(cancellationToken: token)).Should().Be(LedgerOffset.At(7));
        (await client.GetLedgerApiVersionAsync(cancellationToken: token)).Should().Be("3.8.1");
        (await client.GetLedgerApiVersionAsync(cancellationToken: token)).Should().Be("3.8.1");
        var second = () => client.GetLedgerEndAsync(cancellationToken: token);
        (await second.Should().ThrowAsync<LedgerOperationException>()).Which.Should().BeSameAs(NotFound);
        (await client.GetLedgerEndAsync(cancellationToken: token)).Should().Be(LedgerOffset.At(7));
    }

    [Fact]
    public async Task WithThrowingCallFailure_given_a_delegate_fails_the_read_of_one_contract_id_as_not_found()
    {
        var staged = ContractWithId("cid-present");
        var client = FakeLedgerClient.Create()
            .WithContract(staged)
            .WithThrowingCallFailure(call =>
                call.Member == "GetContractAsync"
                && call.Arguments[0] is ContractId<DemoAsset> { Value: "cid-archived" }
                    ? NotFound
                    : null)
            .Build();
        var token = TestContext.Current.CancellationToken;

        var missing = () => client.GetContractAsync(new ContractId<DemoAsset>("cid-archived"), Submitter, cancellationToken: token);

        (await missing.Should().ThrowAsync<LedgerOperationException>()).Which.ErrorId.Should().Be("CONTRACT_NOT_FOUND");
        (await client.GetContractAsync(new ContractId<DemoAsset>("cid-present"), Submitter, cancellationToken: token))
            .Should().Be(staged);
    }

    [Fact]
    public async Task WithThrowingCallFailure_given_a_delegate_returning_null_leaves_an_unstaged_member_throwing_NotSupportedException()
    {
        var client = FakeLedgerClient.Create().WithThrowingCallFailure(_ => null).Build();

        var act = () => client.GetLedgerEndAsync(cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<NotSupportedException>()).Which.Message.Should().Contain("WithLedgerEnd");
    }

    [Fact]
    public async Task FakeCall_carries_the_arguments_in_declaration_order_without_the_cancellation_token()
    {
        var calls = new List<FakeCall>();
        var client = FakeLedgerClient.Create()
            .WithThrowingCallFailure(call =>
            {
                calls.Add(call);
                return NotFound;
            })
            .Build();
        using var cancellation = new CancellationTokenSource();
        var contractId = new ContractId<DemoAsset>("cid1");

        var act = () => client.GetContractAsync(contractId, Submitter, TimeSpan.FromSeconds(3), cancellation.Token);

        await act.Should().ThrowAsync<LedgerOperationException>();
        var call = calls.Should().ContainSingle().Subject;
        call.Member.Should().Be("GetContractAsync");
        call.CallNumber.Should().Be(1);
        call.Arguments.Should().Equal(contractId, Submitter, TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task FakeCall_carries_an_omitted_optional_argument_as_its_default()
    {
        var calls = new List<FakeCall>();
        var client = FakeLedgerClient.Create()
            .WithLedgerEnd(LedgerOffset.At(1))
            .WithThrowingCallFailure(call =>
            {
                calls.Add(call);
                return null;
            })
            .Build();

        await client.GetLedgerEndAsync(cancellationToken: TestContext.Current.CancellationToken);

        calls.Should().ContainSingle().Which.Arguments.Should().Equal(new object?[] { null });
    }

    [Fact]
    public async Task FakeCall_of_an_overload_taking_a_submitter_carries_that_overloads_own_arguments()
    {
        var calls = new List<FakeCall>();
        var client = FakeLedgerClient.Create()
            .WithThrowingCallFailure(call =>
            {
                calls.Add(call);
                return NotFound;
            })
            .Build();
        var submission = Submission();

        var act = () => client.SubmitAndWaitAsync(submission, Submitter, cancellationToken: TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<LedgerOperationException>();
        var call = calls.Should().ContainSingle().Subject;
        call.Member.Should().Be("SubmitAndWaitAsync");
        call.Arguments.Should().Equal(submission, Submitter, null);
    }

    [Fact]
    public async Task FakeCall_numbers_the_calls_of_each_member_separately()
    {
        var calls = new List<(string Member, int CallNumber)>();
        var client = FakeLedgerClient.Create()
            .WithLedgerEnd(LedgerOffset.At(1))
            .WithLedgerApiVersion("3.8.1")
            .WithThrowingCallFailure(call =>
            {
                calls.Add((call.Member, call.CallNumber));
                return null;
            })
            .Build();
        var token = TestContext.Current.CancellationToken;

        await client.GetLedgerEndAsync(cancellationToken: token);
        await client.GetLedgerApiVersionAsync(cancellationToken: token);
        await client.GetLedgerEndAsync(cancellationToken: token);

        calls.Should().Equal(
            ("GetLedgerEndAsync", 1),
            ("GetLedgerApiVersionAsync", 1),
            ("GetLedgerEndAsync", 2));
    }

    [Fact]
    public async Task FakeCall_numbers_concurrent_calls_of_one_member_without_repeating_a_number()
    {
        var numbers = new System.Collections.Concurrent.ConcurrentBag<int>();
        var client = FakeLedgerClient.Create()
            .WithLedgerEnd(LedgerOffset.At(1))
            .WithThrowingCallFailure(call =>
            {
                numbers.Add(call.CallNumber);
                return null;
            })
            .Build();
        var token = TestContext.Current.CancellationToken;

        await Task.WhenAll(Enumerable.Range(0, 64).Select(_ => Task.Run(() => client.GetLedgerEndAsync(cancellationToken: token), token)));

        numbers.Order().Should().Equal(Enumerable.Range(1, 64));
    }

    [Fact]
    public async Task WithThrowingCallFailure_given_a_delegate_does_not_ask_it_about_a_Try_member_by_default()
    {
        var asked = new List<string>();
        var accepted = LedgerOutcomes.One(
            LedgerResults.Transaction("update-1", LedgerOffset.At(1), [], [], new CommandId("ignored")));
        var client = FakeLedgerClient.Create()
            .WithSubmissionOutcome(accepted)
            .WithThrowingCallFailure(call =>
            {
                asked.Add(call.Member);
                return NotFound;
            })
            .Build();

        var outcome = await client.TrySubmitAndWaitForTransactionAsync(
            Submission(), cancellationToken: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<ExerciseOutcome<TransactionResult>.One>();
        asked.Should().BeEmpty();
    }

    [Fact]
    public async Task WithThrowingCallFailure_given_a_delegate_fails_a_Try_member_when_opted_in_after_recording_its_submission()
    {
        var client = FakeLedgerClient.Create()
            .WithThrowingCallFailure(
                call => call.Member == "TrySubmitAndWaitForTransactionAsync" ? NotFound : null,
                alsoFromTryMembers: true)
            .Build();

        var act = () => client.TrySubmitAndWaitForTransactionAsync(
            Submission(), cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<LedgerOperationException>()).Which.Should().BeSameAs(NotFound);
        client.Submissions.Should().ContainSingle();
    }

    [Fact]
    public void WithThrowingCallFailure_rejects_a_null_delegate()
    {
        var act = () => FakeLedgerClient.Create().WithThrowingCallFailure((Func<FakeCall, Exception?>)null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("failureFor");
    }
}
