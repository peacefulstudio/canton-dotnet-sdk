// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Authentication;
using Com.Daml.Ledger.Api.V2;
using Daml.Ledger.Abstractions;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Daml.Runtime.Streams;
using Canton.Ledger.Testing.Helpers;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using NSubstitute;
using Xunit;
using Interactive = Com.Daml.Ledger.Api.V2.Interactive;
using RuntimeCommands = Daml.Runtime.Commands;
using RuntimeIdentifier = Daml.Runtime.Data.Identifier;
using SignatureFormat = Canton.Ledger.Abstractions.SignatureFormat;

namespace Canton.Ledger.Grpc.Client.Tests;

public sealed class LedgerClientTokenFailureTests : IDisposable
{
    private static readonly Party Alice = new("alice::ns1");
    private static readonly RuntimeCommands.SubmitterInfo Submitter = new(Alice);

    private readonly LedgerClientOptions _options = new() { GrpcAddress = "https://localhost:5001", UserId = "test-user" };
    private readonly GrpcChannel _channel;
    private readonly CommandService.CommandServiceClient _commandService;
    private readonly StateService.StateServiceClient _stateService;
    private readonly Interactive.InteractiveSubmissionService.InteractiveSubmissionServiceClient _interactiveService;
    private readonly FormatException _tokenFailure = new("the token is not valid base64");

    public LedgerClientTokenFailureTests()
    {
        _channel = GrpcChannel.ForAddress(_options.GrpcAddress);
        var callInvoker = Substitute.For<CallInvoker>();
        _commandService = Substitute.ForPartsOf<CommandService.CommandServiceClient>(callInvoker);
        _stateService = Substitute.ForPartsOf<StateService.StateServiceClient>(callInvoker);
        _interactiveService =
            Substitute.ForPartsOf<Interactive.InteractiveSubmissionService.InteractiveSubmissionServiceClient>(callInvoker);
    }

    public void Dispose() => _channel.Dispose();

    private LedgerClient CreateClient()
    {
        var tokenProvider = Substitute.For<ITokenProvider>();
        tokenProvider.GetTokenAsync(Arg.Any<CancellationToken>()).Returns<string>(_ => throw _tokenFailure);
        return new LedgerClient(
            _options,
            _channel,
            _commandService,
            Substitute.ForPartsOf<UpdateService.UpdateServiceClient>(Substitute.For<CallInvoker>()),
            _stateService,
            Substitute.ForPartsOf<CommandSubmissionService.CommandSubmissionServiceClient>(Substitute.For<CallInvoker>()),
            Substitute.ForPartsOf<CommandCompletionService.CommandCompletionServiceClient>(Substitute.For<CallInvoker>()),
            tokenProvider,
            interactiveSubmissionService: _interactiveService);
    }

    [Fact]
    public async Task GetLedgerEndAsync_reports_a_token_failure_as_a_never_sent_read()
    {
        var act = () => CreateClient().GetLedgerEndAsync(cancellationToken: TestContext.Current.CancellationToken);

        await AssertNeverSent(act);
    }

    [Fact]
    public async Task GetUpdateByIdAsync_reports_a_token_failure_as_a_never_sent_read()
    {
        var act = () => CreateClient().GetUpdateByIdAsync("u-1", Submitter, cancellationToken: TestContext.Current.CancellationToken);

        await AssertNeverSent(act);
    }

    [Fact]
    public async Task SubmitAndWaitAsync_reports_a_token_failure_as_a_never_sent_write()
    {
        var act = () => CreateClient().SubmitAndWaitAsync(Submission(), cancellationToken: TestContext.Current.CancellationToken);

        await AssertNeverSent(act);
    }

    [Fact]
    public async Task ExecuteSubmissionAndWaitAsync_reports_a_token_failure_as_a_never_sent_write()
    {
        var act = () => CreateClient().ExecuteSubmissionAndWaitAsync(Signed(), cancellationToken: TestContext.Current.CancellationToken);

        await AssertNeverSent(act);
    }

    [Fact]
    public async Task TrySubmitAndWaitForTransactionAsync_reports_a_token_failure_as_an_InfraError_without_sending()
    {
        var outcome = await CreateClient().TrySubmitAndWaitForTransactionAsync(
            Submission(), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var infraError = outcome.Should().BeOfType<ExerciseOutcome<TransactionResult>.InfraError>().Subject;
        infraError.Status.Should().Be(new TransportStatus.NoResponse());
        AssertCarriesTheTokenFailure(infraError.SourceException);
        AssertNothingSent();
    }

    [Fact]
    public async Task OneOrThrow_on_the_InfraError_of_a_never_sent_Try_call_reports_the_commit_state_as_Unknown()
    {
        var outcome = await CreateClient().TrySubmitAndWaitForTransactionAsync(
            Submission(), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var act = () => outcome.OneOrThrow();

        var thrown = act.Should().ThrowExactly<LedgerOperationException>().Which;
        thrown.Status.Should().Be(new TransportStatus.NoResponse());
        thrown.CommitState.Should().Be(CommitState.Unknown);
    }

    [Fact]
    public async Task ThrowIfError_on_the_InfraError_of_a_never_sent_Try_call_reports_the_commit_state_as_Unknown()
    {
        var outcome = await CreateClient().TrySubmitAndWaitForTransactionAsync(
            Submission(), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var act = () => outcome.ThrowIfError();

        var thrown = act.Should().ThrowExactly<LedgerOperationException>().Which;
        thrown.Status.Should().Be(new TransportStatus.NoResponse());
        thrown.CommitState.Should().Be(CommitState.Unknown);
    }

    [Fact]
    public async Task CompletionStreamAsync_ends_with_a_terminal_StreamError_when_the_token_cannot_be_acquired()
    {
        var events = await CreateClient()
            .CompletionStreamAsync(Submitter, cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        var error = events.Should().ContainSingle().Which.Should().BeOfType<CompletionStreamEvent.StreamError>().Subject;
        error.Status.Should().Be(new TransportStatus.NoResponse());
        AssertCarriesTheTokenFailure(error.SourceException);
    }

    [Fact]
    public async Task GetCompletionsAsync_ends_with_a_terminal_StreamError_when_the_token_cannot_be_acquired()
    {
        var events = await CreateClient()
            .GetCompletionsAsync([Alice], cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        var error = events.Should().ContainSingle().Which.Should().BeOfType<CompletionStreamEvent.StreamError>().Subject;
        error.Status.Should().Be(new TransportStatus.NoResponse());
        AssertCarriesTheTokenFailure(error.SourceException);
    }

    [Fact]
    public async Task SubscribeAsync_ends_with_a_terminal_StreamError_when_the_token_cannot_be_acquired()
    {
        var events = await CreateClient()
            .SubscribeAsync<TemplateMarker>(Submitter, cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        var error = events.Should().ContainSingle().Which.Should().BeOfType<ContractStreamEvent<TemplateMarker>.StreamError>().Subject;
        error.Status.Should().Be(new TransportStatus.NoResponse());
        AssertCarriesTheTokenFailure(error.SourceException);
    }

    [Fact]
    public async Task SubscribeActiveAsync_ends_with_a_terminal_StreamError_when_the_token_cannot_be_acquired_after_the_ledger_end()
    {
        var events = await CreateClient()
            .SubscribeActiveAsync<TemplateMarker>(Submitter, LedgerOffset.At(5), cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        var error = events.Should().ContainSingle().Which.Should().BeOfType<AcsSnapshotEntry<TemplateMarker>.StreamError>().Subject;
        error.Status.Should().Be(new TransportStatus.NoResponse());
        AssertCarriesTheTokenFailure(error.SourceException);
    }

    private async Task AssertNeverSent<T>(Func<Task<T>> act)
    {
        var thrown = (await act.Should().ThrowExactlyAsync<LedgerOperationException>()).Which;

        thrown.Status.Should().Be(new TransportStatus.NoResponse());
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        AssertCarriesTheTokenFailure(thrown.InnerException);
        AssertNothingSent();
    }

    private void AssertCarriesTheTokenFailure(Exception? reported)
    {
        reported.Should().BeOfType<TokenAcquisitionException>().Which.InnerException.Should().BeSameAs(_tokenFailure);
    }

    private void AssertNothingSent()
    {
        _ = _commandService.DidNotReceiveWithAnyArgs()
            .SubmitAndWaitAsync(default!, default(Metadata), default(DateTime?), default);
        _ = _commandService.DidNotReceiveWithAnyArgs()
            .SubmitAndWaitForTransactionAsync(default!, default(Metadata), default(DateTime?), default);
        _ = _stateService.DidNotReceiveWithAnyArgs()
            .GetLedgerEndAsync(default!, default(Metadata), default(DateTime?), default);
        _ = _interactiveService.DidNotReceiveWithAnyArgs()
            .ExecuteSubmissionAndWaitAsync(default!, default(Metadata), default(DateTime?), default);
    }

    private static RuntimeCommands.CommandsSubmission Submission() =>
        RuntimeCommands.CommandsSubmission
            .Single(new RuntimeCommands.CreateCommand(
                new RuntimeIdentifier("pkg", "Module", "Template"),
                new DamlRecord(null, [])))
            .WithActAs(Alice)
            .WithCommandId(new RuntimeCommands.CommandId("test-cmd"));

    private static SignedSubmission Signed() =>
        new(
            new PreparedSubmission(
                new Interactive.PreparedTransaction { Metadata = new Interactive.Metadata { TransactionUuid = "uuid-1" } }
                    .ToByteArray(),
                new byte[] { 9, 9 },
                HashingSchemeVersion.V3,
                null,
                null),
            [
                new PartySignatures(
                    Alice,
                    [new LedgerSignature(SignatureFormat.Der, new byte[] { 1, 2, 3 }, "fp-1", SigningAlgorithm.EcDsaSha256)]),
            ],
            "sub-1",
            null,
            null);
}
