// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Resilience;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using RuntimeCommands = Daml.Runtime.Commands;
using RuntimeIdentifier = Daml.Runtime.Data.Identifier;

namespace Canton.Ledger.Grpc.Client.Tests;

public sealed class OversizedGrpcMessageTests
{
    private const string TooLargeMessage =
        "The response message is larger than the configured LedgerClientOptions.MaxMessageSize of 1024 bytes.";

    private static readonly RuntimeCommands.SubmitterInfo Alice = new(new Party("party::alice"));

    public OversizedGrpcMessageTests() =>
        AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);

    [Fact]
    public async Task A_unary_read_reports_an_oversized_message_as_UndecodableBody_and_NotCommitted()
    {
        await using var server = await LoopbackH2cServer.StartAnsweringOneMessageAsync(2048);
        await using var provider = ClientWithMaxMessageSize1024(server);
        var reader = provider.GetRequiredService<ILedgerReader>();

        var act = () => reader.GetLedgerEndAsync(cancellationToken: TestContext.Current.CancellationToken);

        var failure = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        failure.Status.Should().Be(new TransportStatus.UndecodableBody());
        failure.CommitState.Should().Be(CommitState.NotCommitted);
        AssertRefusalOfTheLibrary(failure.InnerException);
        server.RequestCount.Should().Be(1);
    }

    [Fact]
    public async Task An_effect_applied_write_reports_an_oversized_message_as_UndecodableBody_and_Unknown()
    {
        await using var server = await LoopbackH2cServer.StartAnsweringOneMessageAsync(2048);
        await using var provider = ClientWithMaxMessageSize1024(server);
        var client = provider.GetRequiredService<ICantonLedgerClient>();

        var act = () => client.SubmitAndWaitAsync(
            Submission(), Alice, cancellationToken: TestContext.Current.CancellationToken);

        var failure = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        failure.Status.Should().Be(new TransportStatus.UndecodableBody());
        failure.CommitState.Should().Be(CommitState.Unknown);
        AssertRefusalOfTheLibrary(failure.InnerException);
        server.RequestCount.Should().Be(1);
    }

    [Fact]
    public async Task An_accepted_only_write_reports_an_oversized_message_as_UndecodableBody_and_Unknown()
    {
        await using var server = await LoopbackH2cServer.StartAnsweringOneMessageAsync(2048);
        await using var provider = ClientWithMaxMessageSize1024(server);
        var client = provider.GetRequiredService<ICantonLedgerClient>();

        var act = () => client.SubmitAsync(
            Submission().WithSubmitter(Alice), cancellationToken: TestContext.Current.CancellationToken);

        var failure = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        failure.Status.Should().Be(new TransportStatus.UndecodableBody());
        failure.CommitState.Should().Be(CommitState.Unknown);
        AssertRefusalOfTheLibrary(failure.InnerException);
        server.RequestCount.Should().Be(1);
    }

    [Fact]
    public async Task A_Try_write_returns_an_InfraError_for_an_oversized_message_never_CommittedUndecodable()
    {
        await using var server = await LoopbackH2cServer.StartAnsweringOneMessageAsync(2048);
        await using var provider = ClientWithMaxMessageSize1024(server);
        var client = provider.GetRequiredService<ICantonLedgerClient>();

        var outcome = await client.TrySubmitAndWaitForTransactionAsync(
            Submission(), Alice, cancellationToken: TestContext.Current.CancellationToken);

        var infra = outcome.Should().BeOfType<ExerciseOutcome<TransactionResult>.InfraError>().Which;
        infra.Status.Should().Be(new TransportStatus.UndecodableBody());
        infra.Message.Should().Be(TooLargeMessage);
        AssertRefusalOfTheLibrary(infra.SourceException);
        var unwrap = () => outcome.OneOrThrow();
        unwrap.Should().Throw<LedgerOperationException>().Which.CommitState.Should().Be(CommitState.Unknown);
        server.RequestCount.Should().Be(1);
    }

    [Fact]
    public async Task A_stream_ends_with_an_UndecodableBody_StreamError_for_an_oversized_message()
    {
        await using var server = await LoopbackH2cServer.StartAnsweringOneMessageAsync(2048);
        await using var provider = ClientWithMaxMessageSize1024(server);
        var client = provider.GetRequiredService<ICantonLedgerClient>();

        var events = new List<CompletionStreamEvent>();
        await foreach (var completionEvent in client.CompletionStreamAsync(
            Alice, cancellationToken: TestContext.Current.CancellationToken))
        {
            events.Add(completionEvent);
        }

        var error = events.Should().ContainSingle().Which.Should().BeOfType<CompletionStreamEvent.StreamError>().Which;
        error.Status.Should().Be(new TransportStatus.UndecodableBody());
        error.Message.Should().Be(TooLargeMessage);
        AssertRefusalOfTheLibrary(error.SourceException);
        server.RequestCount.Should().Be(1);
    }

    [Fact]
    public async Task A_participant_sent_ResourceExhausted_with_another_detail_keeps_its_Grpc_status()
    {
        await using var server = await LoopbackH2cServer.StartRefusingAsync(8, "PARTICIPANT_BACKPRESSURE: slow down");
        await using var provider = ClientWithMaxMessageSize1024(server);
        var reader = provider.GetRequiredService<ILedgerReader>();

        var act = () => reader.GetLedgerEndAsync(cancellationToken: TestContext.Current.CancellationToken);

        var failure = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        failure.Status.Should().Be(new TransportStatus.Grpc(GrpcStatusCode.ResourceExhausted));
        failure.InnerException.Should().BeOfType<RpcException>();
        server.RequestCount.Should().Be(1);
    }

    private static void AssertRefusalOfTheLibrary(Exception? carried)
    {
        var tooLarge = carried.Should().BeOfType<ResponseTooLargeException>().Which;
        tooLarge.Message.Should().Be(TooLargeMessage);
        var refusal = tooLarge.InnerException.Should().BeOfType<RpcException>().Which;
        refusal.StatusCode.Should().Be(StatusCode.ResourceExhausted);
        refusal.Status.Detail.Should().Be("Received message exceeds the maximum configured message size.");
    }

    private static RuntimeCommands.CommandsSubmission Submission() =>
        RuntimeCommands.CommandsSubmission.Single(
            new RuntimeCommands.CreateCommand(
                new RuntimeIdentifier("pkg", "Module", "Template"), new DamlRecord(null, [])));

    private static ServiceProvider ClientWithMaxMessageSize1024(LoopbackH2cServer server)
    {
        var services = new ServiceCollection();
        services.AddLedgerClient(options =>
        {
            options.GrpcAddress = server.GrpcAddress;
            options.UserId = "test-user";
            options.MaxMessageSize = 1024;
            options.Retry = new RetryOptions { Enabled = true, Delay = TimeSpan.FromMilliseconds(1) };
        });
        return services.BuildServiceProvider();
    }
}
