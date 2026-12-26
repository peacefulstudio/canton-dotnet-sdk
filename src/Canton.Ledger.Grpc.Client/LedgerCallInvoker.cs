// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Resilience;
using Canton.Ledger.Kernel.Streams;
using Canton.Ledger.Kernel.Telemetry;
using Canton.Ledger.Kernel.Wire;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Outcomes;
using Google.Protobuf.Reflection;
using Grpc.Core;
using Polly;

namespace Canton.Ledger.Grpc.Client;

internal sealed class LedgerCallInvoker
{
    internal static readonly ActivitySource Source = LedgerActivitySource.Create<LedgerClient>();

    internal const string RetryAttemptActivityName = "LedgerClient.RetryAttempt";

    private readonly ResiliencePipeline _retryPipeline;
    private readonly ITokenProvider? _tokenProvider;
    private readonly LedgerClientOptions _options;
    private readonly string _serverAddress;
    private readonly int _serverPort;
    private readonly TimeProvider _timeProvider;

    internal LedgerCallInvoker(LedgerClientOptions options, ITokenProvider? tokenProvider, TimeProvider? timeProvider = null)
    {
        _options = options;
        _tokenProvider = tokenProvider;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _retryPipeline = RetryPipelineFactory.Create(
            options.Retry, IsTransientRpcFailure, attempt => RecordRetryAttempt(attempt, options), _timeProvider);
        (_serverAddress, _serverPort) = ActivityHelper.ParseServerEndpoint(_options.GrpcAddress);
    }

    /// <summary>
    /// Runs a single unary RPC through the retry pipeline, wrapping only the transport call so
    /// command construction (which fixes a stable <c>command_id</c>) stays above the retry boundary.
    /// Auth headers and the per-attempt deadline are recomputed on each attempt, so every retry is
    /// granted a fresh budget rather than sharing one budget across the whole sequence. A non-null
    /// <paramref name="timeout"/> is the caller's per-call deadline and takes precedence over the
    /// <see cref="LedgerClientOptions.Timeout"/> default; when both are null the call carries no
    /// deadline. A call that is not <paramref name="replayable"/> mutates participant state and skips
    /// the retry pipeline entirely, so a committed call whose response was lost is never re-sent. With retry disabled (the default) the pipeline is empty and the call runs exactly
    /// once. The caller's <paramref name="cancellationToken"/> halts retries promptly.
    /// </summary>
    internal ValueTask<TResponse> InvokeAsync<TResponse>(
        Func<Metadata?, DateTime?, CancellationToken, AsyncUnaryCall<TResponse>> call,
        CancellationToken cancellationToken,
        TimeSpan? timeout = null,
        bool replayable = true)
    {
        async ValueTask<TResponse> Attempt(CancellationToken token)
        {
            ResponseReceipt.RecordAttempt();
            var headers = await GetHeadersAsync(token).ConfigureAwait(false);
            return await call(headers, GetDeadline(timeout), token).ConfigureAwait(false);
        }

        RpcException? sentAttemptFailure = null;

        async ValueTask<TResponse> AttemptUnlessTokenFailsAfterSend(CancellationToken token)
        {
            try
            {
                return await Attempt(token).ConfigureAwait(false);
            }
            catch (TokenAcquisitionException) when (sentAttemptFailure is not null)
            {
                throw new RetryAbandonedException(sentAttemptFailure);
            }
            catch (RpcException failure)
            {
                sentAttemptFailure = failure;
                throw;
            }
        }

        async ValueTask<TResponse> AttemptAndAcknowledge()
        {
            ResponseReceipt.AwaitResponse();
            TResponse response;
            if (replayable)
            {
                try
                {
                    response = await _retryPipeline.ExecuteAsync(AttemptUnlessTokenFailsAfterSend, cancellationToken).ConfigureAwait(false);
                }
                catch (RetryAbandonedException abandoned)
                {
                    throw abandoned.SentAttemptFailure;
                }
            }
            else
            {
                response = await Attempt(cancellationToken).ConfigureAwait(false);
            }

            ResponseReceipt.MarkResponseReceived();
            return response;
        }

        return AttemptAndAcknowledge();
    }

    /// <summary>
    /// Runs a single unary RPC inside a client span and the retry pipeline, projecting the response.
    /// The span is named <c>{TClient}.{caller}</c> on <paramref name="activitySource"/> and tagged with
    /// gRPC semantic-convention attributes for <paramref name="service"/>/<paramref name="method"/>;
    /// <paramref name="configureActivity"/> runs before the call for request-derived tags. A caller
    /// cancellation surfaces as <see cref="OperationCanceledException"/>; an
    /// <paramref name="isExpectedFailure"/> match is rethrown unrecorded as the <see cref="RpcException"/>
    /// for the caller to translate; any other <see cref="RpcException"/>, once the retry pipeline has
    /// given up on it, is recorded on the span and raised as a <see cref="LedgerOperationException"/>
    /// whose commit state follows <paramref name="kind"/>.
    /// </summary>
    internal Task<TProjected> InvokeTracedAsync<TClient, TResponse, TProjected>(
        LedgerCallKind kind,
        ActivitySource activitySource,
        ServiceDescriptor service,
        string method,
        Func<Metadata?, DateTime?, CancellationToken, AsyncUnaryCall<TResponse>> call,
        Func<TResponse, TProjected> project,
        CancellationToken cancellationToken,
        Action<Activity?>? configureActivity = null,
        Predicate<RpcException>? isExpectedFailure = null,
        TimeSpan? timeout = null,
        [CallerMemberName] string callerMemberName = "",
        bool replayable = true) =>
        ExecuteTracedAsync<TClient, TProjected>(
            kind,
            activitySource,
            service,
            method,
            async (_, token) => project(await InvokeAsync(call, token, timeout, replayable).ConfigureAwait(false)),
            cancellationToken,
            configureActivity,
            isExpectedFailure,
            callerMemberName: callerMemberName);

    /// <summary>
    /// Runs a single unary RPC inside a client span and the retry pipeline, discarding the response.
    /// Span and error semantics match <see cref="InvokeTracedAsync{TClient,TResponse,TProjected}"/>.
    /// </summary>
    internal Task InvokeTracedAsync<TClient, TResponse>(
        LedgerCallKind kind,
        ActivitySource activitySource,
        ServiceDescriptor service,
        string method,
        Func<Metadata?, DateTime?, CancellationToken, AsyncUnaryCall<TResponse>> call,
        CancellationToken cancellationToken,
        Action<Activity?>? configureActivity = null,
        TimeSpan? timeout = null,
        [CallerMemberName] string callerMemberName = "",
        bool replayable = true) =>
        ExecuteTracedAsync<TClient, TResponse>(
            kind,
            activitySource,
            service,
            method,
            (_, token) => InvokeAsync(call, token, timeout, replayable).AsTask(),
            cancellationToken,
            configureActivity,
            callerMemberName: callerMemberName);

    /// <summary>
    /// Opens a client span for <paramref name="service"/>/<paramref name="method"/> on
    /// <paramref name="activitySource"/> and runs <paramref name="body"/> inside it, so a multi-call
    /// operation (e.g. server-paginated reads) shares one span and one error envelope. Reclassifies a
    /// caller cancellation to <see cref="OperationCanceledException"/>, rethrows an
    /// <paramref name="isExpectedFailure"/> match unrecorded, and records any other
    /// <see cref="RpcException"/> on the span before raising it as a
    /// <see cref="LedgerOperationException"/> whose commit state follows <paramref name="kind"/>.
    /// </summary>
    internal Task<T> ExecuteTracedAsync<TClient, T>(
        LedgerCallKind kind,
        ActivitySource activitySource,
        ServiceDescriptor service,
        string method,
        Func<Activity?, CancellationToken, Task<T>> body,
        CancellationToken cancellationToken,
        Action<Activity?>? configureActivity = null,
        Predicate<RpcException>? isExpectedFailure = null,
        ActivityKind activityKind = ActivityKind.Client,
        [CallerMemberName] string callerMemberName = "") =>
        ExecuteOutcomeTracedAsync<TClient, T>(
            kind,
            activitySource,
            new ServerCall(service, method),
            body,
            RecordNothing,
            cancellationToken,
            configureActivity,
            isExpectedFailure,
            activityKind,
            callerMemberName);

    /// <summary>
    /// The one span seam every traced operation runs through, including
    /// <see cref="ExecuteTracedAsync{TClient,T}"/>: it opens a span on <paramref name="activitySource"/>
    /// and runs <paramref name="body"/> inside it, so a multi-call operation (e.g. server-paginated
    /// reads) shares one span and one error envelope, then runs <paramref name="recordOutcome"/> on the
    /// returned value so a fault an operation returns rather than throws is recorded where every other
    /// error is recorded — an operation that records nothing passes
    /// <see cref="RecordNothing{TOutcome}"/> and says so. Reclassifies a caller cancellation to
    /// <see cref="OperationCanceledException"/>, rethrows an <paramref name="isExpectedFailure"/> match
    /// unrecorded, and records any other <see cref="RpcException"/> on the span before raising it as a
    /// <see cref="LedgerOperationException"/> whose commit state follows <paramref name="kind"/>. A
    /// <see cref="TokenAcquisitionException"/> before any attempt was sent is raised as a never-sent
    /// <see cref="LedgerOperationException"/> whose commit state is <c>NotCommitted</c> whatever the
    /// <paramref name="kind"/>; one on a retry after a sent attempt failed surfaces that attempt's failure instead. A wire
    /// decode failure is raised as a <see cref="LedgerOperationException"/> only once a response has
    /// been received, so a failure while building the request escapes unchanged.
    /// An operation that composes other traced operations instead of making its own RPC passes a null
    /// <paramref name="serverCall"/> and its own <paramref name="activityKind"/>, so it carries no
    /// server-call tags.
    /// </summary>
    internal Task<TOutcome> ExecuteOutcomeTracedAsync<TClient, TOutcome>(
        LedgerCallKind kind,
        ActivitySource activitySource,
        ServerCall? serverCall,
        Func<Activity?, CancellationToken, Task<TOutcome>> body,
        Action<Activity?, TOutcome> recordOutcome,
        CancellationToken cancellationToken,
        Action<Activity?>? configureActivity = null,
        Predicate<RpcException>? isExpectedFailure = null,
        ActivityKind activityKind = ActivityKind.Client,
        [CallerMemberName] string callerMemberName = "") =>
        ExecuteCoreAsync<TClient, TOutcome>(
            kind,
            activitySource,
            serverCall,
            activityKind,
            async (activity, token) =>
            {
                var outcome = await body(activity, token).ConfigureAwait(false);
                recordOutcome(activity, outcome);
                return outcome;
            },
            configureActivity,
            isExpectedFailure,
            callerMemberName,
            cancellationToken);

    internal static void RecordNothing<TOutcome>(Activity? activity, TOutcome outcome)
    {
    }

    private async Task<T> ExecuteCoreAsync<TClient, T>(
        LedgerCallKind kind,
        ActivitySource activitySource,
        ServerCall? serverCall,
        ActivityKind activityKind,
        Func<Activity?, CancellationToken, Task<T>> body,
        Action<Activity?>? configureActivity,
        Predicate<RpcException>? isExpectedFailure,
        string callerMemberName,
        CancellationToken cancellationToken)
    {
        using var activity = LedgerActivitySource.StartActivity<TClient>(activitySource, activityKind, callerMemberName);
        if (serverCall is { } call)
        {
            TagServerCall(activity, call.Descriptor, call.Method);
        }
        configureActivity?.Invoke(activity);
        var receipt = ResponseReceipt.OpenForCurrentCall();

        try
        {
            return await body(activity, cancellationToken).ConfigureAwait(false);
        }
        catch (RpcException ex) when (CallerCancellation.Signals(ex, cancellationToken))
        {
            throw CallerCancellation.AsOperationCanceled(ex, cancellationToken);
        }
        catch (RpcException ex) when (isExpectedFailure?.Invoke(ex) == true)
        {
            throw;
        }
        catch (RpcException ex) when (RpcCallEnding.OversizedMessage(ex, _options) is { } tooLarge)
        {
            var refused = tooLarge.ToException(kind, receipt.CommandId);
            var status = new TransportStatus.UndecodableBody();
            activity.RecordInfraError(status, _options.StatusDescriptionOf(status, refused.Message));
            throw refused;
        }
        catch (RpcException ex)
        {
            activity.RecordGrpcError(ex, _options);
            var rejection = RpcCallEnding.Rejected(ex, afterRetry: receipt.Retried);
            activity.SetDamlErrorTags(rejection.Error, _options.EmitPartyAndContractSpanTags);
            throw rejection.ToException(kind, receipt.CommandId);
        }
        catch (TokenAcquisitionException tokenFailure)
        {
            var neverSent = new LedgerCallEnding.NeverSent(tokenFailure).ToException(kind, receipt.CommandId);
            activity.RecordInfraError(new TransportStatus.NoResponse(), neverSent.Message);
            throw neverSent;
        }
        catch (Exception decodeFailure) when (receipt.ResponseReceived
            && (MalformedResponse.IsWireDecodeFailure(decodeFailure) || decodeFailure is ResponseTooLargeException))
        {
            var undecodable = RpcCallEnding.Undecodable(decodeFailure).ToException(kind, receipt.CommandId);
            var status = new TransportStatus.UndecodableBody();
            activity.RecordInfraError(status, _options.StatusDescriptionOf(status, undecodable.Message));
            throw undecodable;
        }
    }

    internal Task<Metadata?> GetHeadersAsync(CancellationToken cancellationToken) =>
        CallContextHelper.GetHeadersAsync(_tokenProvider, cancellationToken);

    /// <summary>
    /// Resolves the headers a stream opens with. A <see cref="TokenAcquisitionException"/> comes back
    /// as the <see cref="StreamOpening.Fault"/> the stream ends with, and is recorded on
    /// <paramref name="activity"/>, instead of being thrown.
    /// </summary>
    internal async Task<StreamOpening> OpenStreamAsync(Activity? activity, CancellationToken cancellationToken)
    {
        try
        {
            return new StreamOpening(await GetHeadersAsync(cancellationToken).ConfigureAwait(false), Fault: null);
        }
        catch (TokenAcquisitionException tokenFailure)
        {
            var fault = new LedgerCallEnding.NeverSent(tokenFailure).ToStreamFault();
            activity.RecordInfraError(fault.Status, fault.Message);
            return new StreamOpening(Headers: null, fault);
        }
    }

    internal DateTime? GetDeadline(TimeSpan? perCallTimeout = null) =>
        CallContextHelper.GetDeadline(PerCallTimeout.Resolve(perCallTimeout, _options.Timeout), _timeProvider);

    internal void TagServerCall(Activity? activity, ServiceDescriptor service, string method) =>
        activity.SetGrpcCallTags(service, method, _serverAddress, _serverPort);

    private static bool IsTransientRpcFailure(Exception exception) =>
        exception is RpcException { StatusCode: StatusCode.Unavailable or StatusCode.DeadlineExceeded };

    private static void RecordRetryAttempt(RetryAttempt attempt, LedgerClientOptions options)
    {
        using var activity = Source.StartActivity(RetryAttemptActivityName, ActivityKind.Internal);
        if (activity is null) return;

        activity.SetTag(LedgerActivityTagNames.RetryAttempt, attempt.AttemptNumber);
        activity.SetTag(LedgerActivityTagNames.RetryDelayMs, attempt.RetryDelay.TotalMilliseconds);
        if (attempt.Exception is RpcException rpcException)
        {
            activity.SetStatus(ActivityStatusCode.Error, options.StatusDescriptionOf(rpcException));
            activity.SetTag(ActivityHelper.RpcGrpcStatusCode, (int)rpcException.StatusCode);
            activity.SetTag(ActivityHelper.ErrorType, rpcException.StatusCode.ToString());
        }
    }
}

internal readonly record struct StreamOpening(Metadata? Headers, StreamFault? Fault);
