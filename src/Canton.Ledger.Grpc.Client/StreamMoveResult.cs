// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using Canton.Ledger.Kernel.Streams;
using Canton.Ledger.Kernel.Wire;
using Grpc.Core;

namespace Canton.Ledger.Grpc.Client;

internal readonly record struct StreamMoveResult
{
    private static readonly StreamMoveResult AdvancedMove = new(true, null);
    private static readonly StreamMoveResult ExhaustedMove = new(false, null);

    private StreamMoveResult(bool moved, RpcException? fault)
    {
        Moved = moved;
        Fault = fault;
    }

    public bool Moved { get; }

    private RpcException? Fault { get; }

    public static async Task<StreamMoveResult> NextAsync<TResponse>(
        IAsyncStreamReader<TResponse> stream,
        CancellationToken cancellationToken)
    {
        try
        {
            return await stream.MoveNext(cancellationToken).ConfigureAwait(false)
                ? AdvancedMove
                : ExhaustedMove;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (RpcException ex) when (CallerCancellation.Signals(ex, cancellationToken))
        {
            throw CallerCancellation.AsOperationCanceled(ex, cancellationToken);
        }
        catch (RpcException ex)
        {
            return new StreamMoveResult(false, ex);
        }
    }

    public StreamFault? RecordFault(Activity? activity, LedgerClientOptions options)
    {
        if (Fault is not { } fault) return null;

        if (RpcCallEnding.OversizedMessage(fault, options) is { } tooLarge)
        {
            var refused = tooLarge.ToStreamFault();
            activity.RecordInfraError(refused.Status, options.StatusDescriptionOf(refused.Status, refused.Message));
            return refused;
        }

        activity.RecordGrpcError(fault, options);
        return RpcCallEnding.StreamFaulted(fault).ToStreamFault();
    }
}
