// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Authentication;
using Canton.Ledger.Kernel.Resilience;
using Com.Daml.Ledger.Api.V2;
using AwesomeAssertions;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;
using Status = Grpc.Core.Status;

namespace Canton.Ledger.Grpc.Client.Tests;

public class AuthenticatedCallInvokerTests
{
    private const string AuthorizationKey = CallContextHelper.AuthorizationHeaderName;

    private static readonly Method<GetLedgerEndRequest, GetLedgerEndResponse> UnaryMethod =
        Method(MethodType.Unary, "GetLedgerEnd", GetLedgerEndRequest.Parser, GetLedgerEndResponse.Parser);

    private static readonly Method<GetLedgerEndRequest, GetLedgerEndResponse> ClientStreamingMethod =
        Method(MethodType.ClientStreaming, "FakeClientStreaming", GetLedgerEndRequest.Parser, GetLedgerEndResponse.Parser);

    private static readonly Method<GetUpdatesRequest, GetUpdatesResponse> ServerStreamingMethod =
        Method(MethodType.ServerStreaming, "GetUpdates", GetUpdatesRequest.Parser, GetUpdatesResponse.Parser);

    private static readonly Method<GetUpdatesRequest, GetUpdatesResponse> DuplexStreamingMethod =
        Method(MethodType.DuplexStreaming, "FakeDuplexStreaming", GetUpdatesRequest.Parser, GetUpdatesResponse.Parser);

    private readonly CallInvoker _inner = Substitute.For<CallInvoker>();

    private static LedgerClientOptions Options(TimeSpan? timeout = null, RetryOptions? retry = null) =>
        new()
        {
            GrpcAddress = "https://participant.example:6001",
            Timeout = timeout,
            Retry = retry ?? new RetryOptions(),
        };

    private AuthenticatedCallInvoker CreateInvoker(
        ITokenProvider tokenProvider,
        LedgerClientOptions? options = null,
        ILogger? logger = null) =>
        new(_inner, new LedgerCallInvoker(options ?? Options(), tokenProvider), logger);

    [Fact]
    public async Task AsyncUnaryCall_attaches_a_bearer_authorization_header_from_the_token_provider()
    {
        var captured = StubUnary(Ok(new GetLedgerEndResponse { Offset = 7L }));
        var invoker = CreateInvoker(new StaticTokenProvider("test-token"));

        using var call = invoker.AsyncUnaryCall(
            UnaryMethod, host: null, CallOptionsFor(), new GetLedgerEndRequest());
        var response = await call.ResponseAsync;

        response.Offset.Should().Be(7L);
        AuthorizationHeaderOf(captured.Single().Headers).Should().Be("Bearer test-token");
    }

    [Fact]
    public async Task AsyncUnaryCall_attaches_no_authorization_header_for_ITokenProvider_None()
    {
        var captured = StubUnary(Ok(new GetLedgerEndResponse { Offset = 7L }));
        var invoker = CreateInvoker(ITokenProvider.None);

        using var call = invoker.AsyncUnaryCall(
            UnaryMethod, host: null, CallOptionsFor(), new GetLedgerEndRequest());
        _ = await call.ResponseAsync;

        AuthorizationHeaderOf(captured.Single().Headers).Should().BeNull(
            "ITokenProvider.None signals unauthenticated access, so no Authorization header is sent");
    }

    [Fact]
    public async Task AsyncUnaryCall_preserves_caller_supplied_headers_when_adding_the_authorization_header()
    {
        var captured = StubUnary(Ok(new GetLedgerEndResponse()));
        var invoker = CreateInvoker(new StaticTokenProvider("test-token"));
        var callerHeaders = new Metadata { { "traceparent", "00-abc-def-01" } };

        using var call = invoker.AsyncUnaryCall(
            UnaryMethod, host: null, CallOptionsFor(headers: callerHeaders), new GetLedgerEndRequest());
        _ = await call.ResponseAsync;

        var headers = captured.Single().Headers;
        headers!.GetValue("traceparent").Should().Be("00-abc-def-01");
        AuthorizationHeaderOf(headers).Should().Be("Bearer test-token");
    }

    [Fact]
    public async Task AsyncUnaryCall_keeps_a_caller_supplied_authorization_header_over_the_provider_token()
    {
        var captured = StubUnary(Ok(new GetLedgerEndResponse()));
        var invoker = CreateInvoker(new StaticTokenProvider("provider-token"));
        var callerHeaders = new Metadata { { AuthorizationKey, "Bearer caller-token" } };

        using var call = invoker.AsyncUnaryCall(
            UnaryMethod, host: null, CallOptionsFor(headers: callerHeaders), new GetLedgerEndRequest());
        _ = await call.ResponseAsync;

        captured.Single().Headers!.Where(entry => entry.Key == AuthorizationKey)
            .Should().ContainSingle().Which.Value.Should().Be("Bearer caller-token");
    }

    [Fact]
    public async Task AsyncUnaryCall_applies_the_configured_Timeout_as_deadline_when_the_caller_sets_none()
    {
        var captured = StubUnary(Ok(new GetLedgerEndResponse()));
        var invoker = CreateInvoker(
            new StaticTokenProvider("test-token"), Options(timeout: TimeSpan.FromSeconds(30)));

        var before = DateTime.UtcNow;
        using var call = invoker.AsyncUnaryCall(
            UnaryMethod, host: null, CallOptionsFor(), new GetLedgerEndRequest());
        _ = await call.ResponseAsync;

        captured.Single().Deadline.Should().NotBeNull()
            .And.Subject.As<DateTime?>()!.Value.Should().BeOnOrAfter(before.AddSeconds(29))
            .And.BeOnOrBefore(DateTime.UtcNow.AddSeconds(31));
    }

    [Fact]
    public async Task AsyncUnaryCall_keeps_the_caller_deadline_when_one_is_set()
    {
        var captured = StubUnary(Ok(new GetLedgerEndResponse()));
        var invoker = CreateInvoker(
            new StaticTokenProvider("test-token"), Options(timeout: TimeSpan.FromSeconds(30)));
        var callerDeadline = DateTime.UtcNow.AddSeconds(5);

        using var call = invoker.AsyncUnaryCall(
            UnaryMethod, host: null, CallOptionsFor(deadline: callerDeadline), new GetLedgerEndRequest());
        _ = await call.ResponseAsync;

        captured.Single().Deadline.Should().Be(callerDeadline);
    }

    [Fact]
    public async Task AsyncUnaryCall_carries_no_deadline_when_neither_caller_nor_options_set_one()
    {
        var captured = StubUnary(Ok(new GetLedgerEndResponse()));
        var invoker = CreateInvoker(new StaticTokenProvider("test-token"), Options(timeout: null));

        using var call = invoker.AsyncUnaryCall(
            UnaryMethod, host: null, CallOptionsFor(), new GetLedgerEndRequest());
        _ = await call.ResponseAsync;

        captured.Single().Deadline.Should().BeNull();
    }

    [Fact]
    public async Task AsyncUnaryCall_sends_a_raw_call_once_when_Retry_is_enabled_and_the_first_attempt_is_unavailable()
    {
        var captured = StubUnary(
            Faulted<GetLedgerEndResponse>(new RpcException(new Status(StatusCode.Unavailable, "down"))),
            Ok(new GetLedgerEndResponse { Offset = 7L }));
        var invoker = CreateInvoker(
            new StaticTokenProvider("test-token"),
            Options(retry: new RetryOptions { Enabled = true, MaxRetryAttempts = 3, Delay = TimeSpan.FromMilliseconds(1) }));

        using var call = invoker.AsyncUnaryCall(
            UnaryMethod, host: null, CallOptionsFor(), new GetLedgerEndRequest());
        var act = async () => await call.ResponseAsync;

        var thrown = await act.Should().ThrowAsync<RpcException>();
        thrown.Which.StatusCode.Should().Be(StatusCode.Unavailable);
        captured.Should().HaveCount(1);
    }

    [Fact]
    public async Task AsyncUnaryCall_retries_transient_failures_with_fresh_auth_headers_per_attempt_inside_a_RawCallReplay_scope()
    {
        var captured = StubUnary(
            Faulted<GetLedgerEndResponse>(new RpcException(new Status(StatusCode.Unavailable, "down"))),
            Ok(new GetLedgerEndResponse { Offset = 7L }));
        var tokenProvider = Substitute.For<ITokenProvider>();
        tokenProvider.GetTokenAsync(Arg.Any<CancellationToken>()).Returns("token-1", "token-2");
        var invoker = CreateInvoker(
            tokenProvider,
            Options(retry: new RetryOptions
            {
                Enabled = true,
                MaxRetryAttempts = 3,
                Delay = TimeSpan.FromMilliseconds(1),
            }));

        using var replay = RawCallReplay.Allow();
        using var call = invoker.AsyncUnaryCall(
            UnaryMethod, host: null, CallOptionsFor(), new GetLedgerEndRequest());
        var response = await call.ResponseAsync;

        response.Offset.Should().Be(7L);
        captured.Select(options => AuthorizationHeaderOf(options.Headers))
            .Should().Equal("Bearer token-1", "Bearer token-2");
    }

    [Fact]
    public async Task AsyncUnaryCall_sends_a_raw_call_once_again_after_the_RawCallReplay_scope_is_disposed()
    {
        var captured = StubUnary(
            Faulted<GetLedgerEndResponse>(new RpcException(new Status(StatusCode.Unavailable, "down"))),
            Ok(new GetLedgerEndResponse { Offset = 7L }));
        var invoker = CreateInvoker(
            new StaticTokenProvider("test-token"),
            Options(retry: new RetryOptions { Enabled = true, MaxRetryAttempts = 3, Delay = TimeSpan.FromMilliseconds(1) }));
        RawCallReplay.Allow().Dispose();

        using var call = invoker.AsyncUnaryCall(
            UnaryMethod, host: null, CallOptionsFor(), new GetLedgerEndRequest());
        var act = async () => await call.ResponseAsync;

        await act.Should().ThrowAsync<RpcException>();
        captured.Should().HaveCount(1);
    }

    [Fact]
    public void BlockingUnaryCall_attaches_a_bearer_authorization_header_from_the_token_provider()
    {
        var captured = StubUnary(Ok(new GetLedgerEndResponse { Offset = 7L }));
        var invoker = CreateInvoker(new StaticTokenProvider("test-token"));

        var response = invoker.BlockingUnaryCall(
            UnaryMethod, host: null, CallOptionsFor(), new GetLedgerEndRequest());

        response.Offset.Should().Be(7L);
        AuthorizationHeaderOf(captured.Single().Headers).Should().Be("Bearer test-token");
    }

    [Fact]
    public async Task AsyncServerStreamingCall_attaches_the_authorization_header_without_a_default_deadline()
    {
        var captured = new List<CallOptions>();
        _inner
            .AsyncServerStreamingCall(
                Arg.Any<Method<GetUpdatesRequest, GetUpdatesResponse>>(),
                Arg.Any<string?>(),
                Arg.Do<CallOptions>(captured.Add),
                Arg.Any<GetUpdatesRequest>())
            .Returns(ServerStreaming(new GetUpdatesResponse()));
        var invoker = CreateInvoker(
            new StaticTokenProvider("test-token"), Options(timeout: TimeSpan.FromSeconds(30)));

        using var call = invoker.AsyncServerStreamingCall(
            ServerStreamingMethod, host: null, CallOptionsFor(), new GetUpdatesRequest());
        var moved = await call.ResponseStream.MoveNext(TestContext.Current.CancellationToken);

        moved.Should().BeTrue();
        call.ResponseStream.Current.Should().NotBeNull();
        AuthorizationHeaderOf(captured.Single().Headers).Should().Be("Bearer test-token");
        captured.Single().Deadline.Should().BeNull(
            "a server stream may legitimately outlive any unary deadline budget");
    }

    [Fact]
    public async Task AsyncClientStreamingCall_attaches_the_authorization_header_and_forwards_the_request_stream()
    {
        var captured = new List<CallOptions>();
        var writer = Substitute.For<IClientStreamWriter<GetLedgerEndRequest>>();
        _inner
            .AsyncClientStreamingCall(
                Arg.Any<Method<GetLedgerEndRequest, GetLedgerEndResponse>>(),
                Arg.Any<string?>(),
                Arg.Do<CallOptions>(captured.Add))
            .Returns(ClientStreaming(writer, new GetLedgerEndResponse { Offset = 7L }));
        var invoker = CreateInvoker(new StaticTokenProvider("test-token"));

        using var call = invoker.AsyncClientStreamingCall(ClientStreamingMethod, host: null, CallOptionsFor());
        var request = new GetLedgerEndRequest();
        await call.RequestStream.WriteAsync(request, TestContext.Current.CancellationToken);
        await call.RequestStream.CompleteAsync();
        var response = await call.ResponseAsync;

        response.Offset.Should().Be(7L);
        await writer.Received(1).WriteAsync(request, Arg.Any<CancellationToken>());
        await writer.Received(1).CompleteAsync();
        AuthorizationHeaderOf(captured.Single().Headers).Should().Be("Bearer test-token");
    }

    [Fact]
    public async Task AsyncDuplexStreamingCall_attaches_the_authorization_header_and_bridges_both_streams()
    {
        var captured = new List<CallOptions>();
        var writer = Substitute.For<IClientStreamWriter<GetUpdatesRequest>>();
        _inner
            .AsyncDuplexStreamingCall(
                Arg.Any<Method<GetUpdatesRequest, GetUpdatesResponse>>(),
                Arg.Any<string?>(),
                Arg.Do<CallOptions>(captured.Add))
            .Returns(DuplexStreaming(writer, new GetUpdatesResponse()));
        var invoker = CreateInvoker(new StaticTokenProvider("test-token"));

        using var call = invoker.AsyncDuplexStreamingCall(DuplexStreamingMethod, host: null, CallOptionsFor());
        var request = new GetUpdatesRequest();
        await call.RequestStream.WriteAsync(request, TestContext.Current.CancellationToken);
        var moved = await call.ResponseStream.MoveNext(TestContext.Current.CancellationToken);

        moved.Should().BeTrue();
        await writer.Received(1).WriteAsync(request, Arg.Any<CancellationToken>());
        AuthorizationHeaderOf(captured.Single().Headers).Should().Be("Bearer test-token");
    }

    [Fact]
    public async Task A_failed_unary_call_leaves_no_unobserved_task_exception_behind()
    {
        const string marker = "unary-unobserved-marker";
        StubUnary(Faulted<GetLedgerEndResponse>(new RpcException(new Status(StatusCode.Unavailable, marker))));
        var invoker = CreateInvoker(new StaticTokenProvider("test-token"));
        using var unobserved = new UnobservedFaultWatch(marker);

        await FailOneUnaryCallAsync(invoker);

        unobserved.CollectGarbage().Should().BeFalse(
            "the response-headers task of a failed raw call is created eagerly and nobody awaits it");
    }

    [Fact]
    public async Task A_server_stream_whose_token_acquisition_fails_leaves_no_unobserved_task_exception_behind()
    {
        const string marker = "stream-unobserved-marker";
        var invoker = CreateInvoker(FailingTokenProvider(marker));
        using var unobserved = new UnobservedFaultWatch(marker);

        await FailOneServerStreamAsync(invoker);

        unobserved.CollectGarbage().Should().BeFalse(
            "the response-headers task of a stream that never opened is created eagerly and nobody awaits it");
    }

    [Fact]
    public async Task Disposing_a_raw_unary_call_during_the_retry_backoff_stops_the_next_attempt_with_a_Cancelled_RpcException()
    {
        using var backoff = await StartRetryingUnaryCallAsync(CancellationToken.None);

        backoff.Call.Dispose();
        backoff.Time.Advance(TimeSpan.FromHours(1));
        var act = async () => await backoff.Call.ResponseAsync;

        var thrown = await act.Should().ThrowAsync<RpcException>();
        thrown.Which.Status.Should().Be(new Status(StatusCode.Cancelled, "gRPC call disposed."));
        backoff.Attempts.Should().HaveCount(1);
    }

    [Fact]
    public async Task Disposing_a_raw_unary_call_mid_attempt_on_a_real_channel_throws_the_grpc_dotnet_disposed_status()
    {
        var handler = new NeverAnsweringHandler();
        using var channel = GrpcChannel.ForAddress(
            "http://participant.example:6001", new GrpcChannelOptions { HttpHandler = handler });
        var invoker = new AuthenticatedCallInvoker(
            channel.CreateCallInvoker(),
            new LedgerCallInvoker(Options(), new StaticTokenProvider("test-token")));
        var call = invoker.AsyncUnaryCall(
            UnaryMethod, host: null, CallOptionsFor(), new GetLedgerEndRequest());
        await handler.RequestReceived.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        call.Dispose();
        var act = async () => await call.ResponseAsync;

        var thrown = await act.Should().ThrowAsync<RpcException>();
        thrown.Which.Status.Should().Be(new Status(StatusCode.Cancelled, "gRPC call disposed."));
    }

    [Fact]
    public async Task Cancelling_the_caller_token_during_the_retry_backoff_throws_an_OperationCanceledException_carrying_that_token()
    {
        using var callerCancellation = new CancellationTokenSource();
        using var backoff = await StartRetryingUnaryCallAsync(callerCancellation.Token);

        await callerCancellation.CancelAsync();
        backoff.Time.Advance(TimeSpan.FromHours(1));
        var act = async () => await backoff.Call.ResponseAsync;

        var thrown = await act.Should().ThrowAsync<OperationCanceledException>();
        thrown.Which.CancellationToken.Should().Be(callerCancellation.Token);
        backoff.Attempts.Should().HaveCount(1);
    }

    [Fact]
    public async Task Cancelling_the_caller_token_and_disposing_during_the_retry_backoff_reports_the_caller_cancellation()
    {
        using var callerCancellation = new CancellationTokenSource();
        using var backoff = await StartRetryingUnaryCallAsync(callerCancellation.Token);

        await callerCancellation.CancelAsync();
        backoff.Call.Dispose();
        backoff.Time.Advance(TimeSpan.FromHours(1));
        var act = async () => await backoff.Call.ResponseAsync;

        var thrown = await act.Should().ThrowAsync<OperationCanceledException>();
        thrown.Which.CancellationToken.Should().Be(callerCancellation.Token);
    }

    [Fact]
    public async Task A_client_stream_whose_token_acquisition_fails_leaves_no_unobserved_task_exception_behind()
    {
        const string marker = "client-stream-unobserved-marker";
        var invoker = CreateInvoker(FailingTokenProvider(marker));
        using var unobserved = new UnobservedFaultWatch(marker);

        await FailOneClientStreamAsync(invoker);

        unobserved.CollectGarbage().Should().BeFalse(
            "the writer and response-headers tasks of a client stream that never opened are created eagerly");
    }

    [Fact]
    public async Task A_duplex_stream_whose_token_acquisition_fails_leaves_no_unobserved_task_exception_behind()
    {
        const string marker = "duplex-stream-unobserved-marker";
        var invoker = CreateInvoker(FailingTokenProvider(marker));
        using var unobserved = new UnobservedFaultWatch(marker);

        await FailOneDuplexStreamAsync(invoker);

        unobserved.CollectGarbage().Should().BeFalse(
            "the writer and response-headers tasks of a duplex stream that never opened are created eagerly");
    }

    private async Task<RetryingUnaryCall> StartRetryingUnaryCallAsync(CancellationToken callerToken)
    {
        var attempts = StubUnary(
            Faulted<GetLedgerEndResponse>(new RpcException(new Status(StatusCode.Unavailable, "down"))),
            Ok(new GetLedgerEndResponse { Offset = 7L }));
        var time = new BackoffAnnouncingTimeProvider();
        var invoker = new AuthenticatedCallInvoker(
            _inner,
            new LedgerCallInvoker(
                Options(retry: new RetryOptions { Enabled = true, MaxRetryAttempts = 3, Delay = TimeSpan.FromSeconds(10) }),
                new StaticTokenProvider("test-token"),
                time));

        var replay = RawCallReplay.Allow();
        var call = invoker.AsyncUnaryCall(
            UnaryMethod, host: null, new CallOptions(cancellationToken: callerToken), new GetLedgerEndRequest());
        await time.BackoffStarted.WaitAsync(TestContext.Current.CancellationToken);
        return new RetryingUnaryCall(call, time, attempts, replay);
    }

    private sealed record RetryingUnaryCall(
        AsyncUnaryCall<GetLedgerEndResponse> Call,
        BackoffAnnouncingTimeProvider Time,
        List<CallOptions> Attempts,
        IDisposable Replay) : IDisposable
    {
        public void Dispose() => Replay.Dispose();
    }

    private static ITokenProvider FailingTokenProvider(string marker)
    {
        var tokenProvider = Substitute.For<ITokenProvider>();
        tokenProvider.GetTokenAsync(Arg.Any<CancellationToken>())
            .Returns<string>(_ => throw new InvalidOperationException(marker));
        return tokenProvider;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task FailOneClientStreamAsync(AuthenticatedCallInvoker invoker)
    {
        using var call = invoker.AsyncClientStreamingCall(ClientStreamingMethod, host: null, CallOptionsFor());
        var act = async () => await call.ResponseAsync;
        await act.Should().ThrowAsync<TokenAcquisitionException>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task FailOneDuplexStreamAsync(AuthenticatedCallInvoker invoker)
    {
        using var call = invoker.AsyncDuplexStreamingCall(DuplexStreamingMethod, host: null, CallOptionsFor());
        var act = async () => await call.ResponseStream.MoveNext(TestContext.Current.CancellationToken);
        await act.Should().ThrowAsync<TokenAcquisitionException>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task FailOneUnaryCallAsync(AuthenticatedCallInvoker invoker)
    {
        using var call = invoker.AsyncUnaryCall(
            UnaryMethod, host: null, CallOptionsFor(), new GetLedgerEndRequest());
        var act = async () => await call.ResponseAsync;
        await act.Should().ThrowAsync<RpcException>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task FailOneServerStreamAsync(AuthenticatedCallInvoker invoker)
    {
        using var call = invoker.AsyncServerStreamingCall(
            ServerStreamingMethod, host: null, CallOptionsFor(), new GetUpdatesRequest());
        var act = async () => await call.ResponseStream.MoveNext(TestContext.Current.CancellationToken);
        await act.Should().ThrowAsync<TokenAcquisitionException>();
    }

    private static CallOptions CallOptionsFor(Metadata? headers = null, DateTime? deadline = null) =>
        new(headers: headers, deadline: deadline, cancellationToken: TestContext.Current.CancellationToken);

    private static string? AuthorizationHeaderOf(Metadata? headers) =>
        headers?.FirstOrDefault(entry => entry.Key == AuthorizationKey)?.Value;

    private List<CallOptions> StubUnary(params AsyncUnaryCall<GetLedgerEndResponse>[] calls)
    {
        var captured = new List<CallOptions>();
        _inner
            .AsyncUnaryCall(
                Arg.Any<Method<GetLedgerEndRequest, GetLedgerEndResponse>>(),
                Arg.Any<string?>(),
                Arg.Do<CallOptions>(captured.Add),
                Arg.Any<GetLedgerEndRequest>())
            .Returns(calls[0], calls[1..]);
        return captured;
    }

    private static Method<TRequest, TResponse> Method<TRequest, TResponse>(
        MethodType type, string name, MessageParser<TRequest> requestParser, MessageParser<TResponse> responseParser)
        where TRequest : IMessage<TRequest>
        where TResponse : IMessage<TResponse> =>
        new(
            type,
            "com.daml.ledger.api.v2.FakeService",
            name,
            Marshallers.Create(message => message.ToByteArray(), requestParser.ParseFrom),
            Marshallers.Create(message => message.ToByteArray(), responseParser.ParseFrom));

    private static AsyncUnaryCall<T> Ok<T>(T value) =>
        new(
            Task.FromResult(value),
            Task.FromResult(new Metadata()),
            () => Status.DefaultSuccess,
            () => new Metadata(),
            () => { });

    [Fact]
    public async Task AsyncServerStreamingCall_logs_a_failing_dispose_of_an_abandoned_call_instead_of_swallowing_it()
    {
        var disposeFailure = new ObjectDisposedException("call");
        _inner
            .AsyncServerStreamingCall(
                Arg.Any<Method<GetUpdatesRequest, GetUpdatesResponse>>(),
                Arg.Any<string?>(),
                Arg.Any<CallOptions>(),
                Arg.Any<GetUpdatesRequest>())
            .Returns(new AsyncServerStreamingCall<GetUpdatesResponse>(
                new FakeStreamReader<GetUpdatesResponse>([new GetUpdatesResponse()]),
                Task.FromResult(new Metadata()),
                () => Status.DefaultSuccess,
                () => new Metadata(),
                () => throw disposeFailure));

        using var loggerFactory = new CapturingLoggerFactory();
        var invoker = CreateInvoker(ITokenProvider.None, logger: loggerFactory.CreateLogger("test"));

        var call = invoker.AsyncServerStreamingCall(
            ServerStreamingMethod, host: null, CallOptionsFor(), new GetUpdatesRequest());
        await call.ResponseStream.MoveNext(TestContext.Current.CancellationToken);

        var dispose = () => call.Dispose();

        dispose.Should().NotThrow("a best-effort dispose of an abandoned call must not surface to the caller");
        loggerFactory.Records.Should().Contain(record =>
            record.Level == LogLevel.Debug && record.Exception == disposeFailure);
    }

    private static AsyncUnaryCall<T> Faulted<T>(RpcException exception) =>
        new(
            Task.FromException<T>(exception),
            Task.FromResult(new Metadata()),
            () => exception.Status,
            () => exception.Trailers,
            () => { });

    private static AsyncServerStreamingCall<T> ServerStreaming<T>(params T[] items) =>
        new(
            new FakeStreamReader<T>(items),
            Task.FromResult(new Metadata()),
            () => Status.DefaultSuccess,
            () => new Metadata(),
            () => { });

    private static AsyncClientStreamingCall<TRequest, TResponse> ClientStreaming<TRequest, TResponse>(
        IClientStreamWriter<TRequest> writer, TResponse response) =>
        new(
            writer,
            Task.FromResult(response),
            Task.FromResult(new Metadata()),
            () => Status.DefaultSuccess,
            () => new Metadata(),
            () => { });

    private static AsyncDuplexStreamingCall<TRequest, TResponse> DuplexStreaming<TRequest, TResponse>(
        IClientStreamWriter<TRequest> writer, params TResponse[] items) =>
        new(
            writer,
            new FakeStreamReader<TResponse>(items),
            Task.FromResult(new Metadata()),
            () => Status.DefaultSuccess,
            () => new Metadata(),
            () => { });
}

internal sealed class UnobservedFaultWatch : IDisposable
{
    private readonly string _marker;
    private bool _reported;

    internal UnobservedFaultWatch(string marker)
    {
        _marker = marker;
        TaskScheduler.UnobservedTaskException += OnUnobserved;
    }

    internal bool CollectGarbage()
    {
        for (var pass = 0; pass < 3; pass++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        return Volatile.Read(ref _reported);
    }

    public void Dispose() => TaskScheduler.UnobservedTaskException -= OnUnobserved;

    private void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs args)
    {
        if (args.Exception.ToString().Contains(_marker, StringComparison.Ordinal))
            Volatile.Write(ref _reported, true);
    }
}

internal sealed class BackoffAnnouncingTimeProvider : FakeTimeProvider
{
    private readonly TaskCompletionSource _backoffStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Task BackoffStarted => _backoffStarted.Task;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        _backoffStarted.TrySetResult();
        return timer;
    }
}

internal sealed class NeverAnsweringHandler : HttpMessageHandler
{
    private readonly TaskCompletionSource _requestReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Task RequestReceived => _requestReceived.Task;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        _requestReceived.TrySetResult();
        await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        throw new InvalidOperationException("unreachable");
    }
}
