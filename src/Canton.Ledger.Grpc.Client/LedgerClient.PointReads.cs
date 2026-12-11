// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Resilience;
using Canton.Ledger.Kernel.Telemetry;
using Canton.Ledger.Kernel.Wire;
using Com.Daml.Ledger.Api.V2;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Google.Protobuf;
using RuntimeCommands = Daml.Runtime.Commands;

namespace Canton.Ledger.Grpc.Client;

internal sealed partial class LedgerClient
{
    /// <inheritdoc />
    public Task<TransactionResult> GetUpdateByOffsetAsync(
        LedgerOffset offset,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        return GetTransactionByOffsetAsync(offset, submitter, [], GrpcTransactionResultProjector.ProjectAcsDelta, timeout, cancellationToken);
    }

    internal Task<Transaction> ReadTransactionByOffsetAsync(
        LedgerOffset offset,
        RuntimeCommands.SubmitterInfo submitter,
        IReadOnlyList<DamlTypeDescriptor> interfaceViews,
        CancellationToken cancellationToken) =>
        GetTransactionByOffsetAsync(offset, submitter, interfaceViews, transaction => transaction, timeout: null, cancellationToken);

    private Task<TProjection> GetTransactionByOffsetAsync<TProjection>(
        LedgerOffset offset,
        RuntimeCommands.SubmitterInfo submitter,
        IReadOnlyList<DamlTypeDescriptor> interfaceViews,
        Func<Transaction, TProjection> project,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(offset, LedgerOffset.Begin);

        var request = new GetUpdateByOffsetRequest
        {
            Offset = offset.Value,
            UpdateFormat = GrpcSubscribeRequestBuilder.BuildTransactionUpdateFormat(submitter, interfaceViews),
        };

        return _invoker.InvokeTracedAsync<LedgerClient, GetUpdateResponse, TProjection>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            UpdateService.Descriptor,
            "GetUpdateByOffset",
            (headers, deadline, token) => _updateService.GetUpdateByOffsetAsync(request, headers, deadline, token),
            response => ProjectPointRead(response, $"offset {offset.Value}", project),
            cancellationToken,
            timeout: timeout,
            configureActivity: activity =>
            {
                activity?.SetTag(LedgerActivityTagNames.CantonOffset, offset.Value);
                activity.SetSubmitterTags(submitter, _options);
            });
    }

    /// <inheritdoc />
    public Task<TransactionResult> GetUpdateByIdAsync(
        string updateId,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        ArgumentException.ThrowIfNullOrWhiteSpace(updateId);

        var request = new GetUpdateByIdRequest
        {
            UpdateId = updateId,
            UpdateFormat = GrpcSubscribeRequestBuilder.BuildTransactionUpdateFormat(submitter),
        };

        return _invoker.InvokeTracedAsync<LedgerClient, GetUpdateResponse, TransactionResult>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            UpdateService.Descriptor,
            "GetUpdateById",
            (headers, deadline, token) => _updateService.GetUpdateByIdAsync(request, headers, deadline, token),
            response => ProjectPointReadTransaction(response, $"id {updateId}"),
            cancellationToken,
            timeout: timeout,
            configureActivity: activity =>
            {
                activity?.SetTag(LedgerActivityTagNames.CantonUpdateId, updateId);
                activity.SetSubmitterTags(submitter, _options);
            });
    }

    /// <inheritdoc />
    public Task<TransactionResult> GetUpdateByHashAsync(
        ReadOnlyMemory<byte> transactionHash,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        TransactionHashArgument.ThrowIfEmpty(transactionHash, nameof(transactionHash));

        var request = new GetUpdateByHashRequest
        {
            TransactionHash = ByteString.CopyFrom(transactionHash.Span),
            UpdateFormat = GrpcSubscribeRequestBuilder.BuildTransactionUpdateFormat(submitter),
        };

        return _invoker.InvokeTracedAsync<LedgerClient, GetUpdateResponse, TransactionResult>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            UpdateService.Descriptor,
            "GetUpdateByHash",
            (headers, deadline, token) => _updateService.GetUpdateByHashAsync(request, headers, deadline, token),
            response => ProjectPointReadTransaction(response, $"hash {Convert.ToHexString(transactionHash.Span)}"),
            cancellationToken,
            timeout: timeout,
            configureActivity: activity => activity.SetSubmitterTags(submitter, _options));
    }

    /// <inheritdoc />
    public Task<CompletionByHashResult> GetCompletionByHashAsync(
        ReadOnlyMemory<byte> transactionHash,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        TransactionHashArgument.ThrowIfEmpty(transactionHash, nameof(transactionHash));

        var request = new GetCompletionByHashRequest { TransactionHash = ByteString.CopyFrom(transactionHash.Span) };

        return _invoker.InvokeTracedAsync<LedgerClient, GetCompletionByHashResponse, CompletionByHashResult>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            CommandCompletionService.Descriptor,
            "GetCompletionByHash",
            (headers, deadline, token) => _commandCompletionService.GetCompletionByHashAsync(request, headers, deadline, token),
            ProjectCompletionByHash,
            cancellationToken,
            timeout: timeout);
    }

    private static CompletionByHashResult ProjectCompletionByHash(GetCompletionByHashResponse response) =>
        MalformedResponse.Decoding(
            response,
            wire => CompletionByHashAssembly.Assemble(
                wire.AcceptedCompletion is null ? null : GrpcCompletionProjector.Project(wire.AcceptedCompletion),
                wire.LastRejectedCompletions.Select(GrpcCompletionProjector.Project)));

    /// <inheritdoc />
    public Task<TransactionTree> GetUpdateTreeByOffsetAsync(
        LedgerOffset offset,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        return GetTransactionByOffsetAsync(offset, submitter, [], GrpcTransactionTreeProjector.Project, timeout, cancellationToken);
    }

    private static TransactionResult ProjectPointReadTransaction(GetUpdateResponse response, string lookupDescription) =>
        ProjectPointRead(response, lookupDescription, GrpcTransactionResultProjector.ProjectAcsDelta);

    internal static TProjection ProjectPointRead<TProjection>(
        GetUpdateResponse response,
        string lookupDescription,
        Func<Transaction, TProjection> project)
    {
        if (response.UpdateCase != GetUpdateResponse.UpdateOneofCase.Transaction)
        {
            throw new InvalidOperationException(
                $"Update at {lookupDescription} is a {response.UpdateCase}, not a Transaction; "
                + "point reads only project transaction-shaped updates.");
        }

        try
        {
            return project(response.Transaction);
        }
        catch (Exception decodeFailure) when (MalformedResponse.IsWireDecodeFailure(decodeFailure))
        {
            throw MalformedResponse.CouldNotDecodeTransaction(lookupDescription, decodeFailure);
        }
    }
}
