// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Daml.Ledger.Abstractions;
using Daml.Runtime;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Daml.Runtime.Streams;

namespace Canton.Ledger.Testing;

public sealed partial class FakeLedgerClient
{
    /// <inheritdoc />
    public Task<CommandId> SubmitAsync(
        CommandsSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(submission);
        var sent = Recorded(submission, timeout);
        return Answering(nameof(SubmitAsync), [submission, timeout], () => sent.CommandId!.Value);
    }

    /// <inheritdoc />
    public Task<CommandId> SubmitReassignmentAsync(
        ReassignmentSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(submission);
        var sent = RecordedReassignment(submission, timeout);
        return Answering(nameof(SubmitReassignmentAsync), [submission, timeout], () => sent.CommandId!.Value);
    }

    /// <inheritdoc />
    public Task<ExerciseOutcome<ContractStreamEvent<T>>> TrySubmitAndWaitForReassignmentAsync<T>(
        ReassignmentSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(submission);
        var sent = RecordedReassignment(submission, timeout);
        return AnsweringTry(nameof(TrySubmitAndWaitForReassignmentAsync), [submission, timeout], () =>
            Staged<ExerciseOutcome<ContractStreamEvent<T>>>(
                _canton.ReassignmentResults, typeof(T), "reassignment outcome", $"WithReassignmentResult<{typeof(T).Name}>")
                .WithCommandId(SentCommandId(sent.CommandId)));
    }

    /// <inheritdoc />
    public Task<ExerciseOutcome<TransactionTree>> TrySubmitAndWaitForTransactionTreeAsync(
        CommandsSubmission submission,
        SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(submission);
        var sent = Recorded(submission.WithSubmitter(submitter), timeout);
        return AnsweringTry(nameof(TrySubmitAndWaitForTransactionTreeAsync), [submission, submitter, timeout], () =>
        {
            var staged = _canton.TransactionTreeOutcome ?? throw StagingMissing(
                "transaction tree outcome",
                nameof(TrySubmitAndWaitForTransactionTreeAsync),
                "WithTransactionTree");
            return staged.WithCommandId(SentCommandId(sent.CommandId));
        });
    }

    /// <inheritdoc />
    public IAsyncEnumerable<CompletionStreamEvent> CompletionStreamAsync(
        SubmitterInfo submitter,
        LedgerOffset? beginExclusiveOffset = null,
        CancellationToken cancellationToken = default) =>
        Replay(After(StagedCompletions(), beginExclusiveOffset ?? LedgerOffset.Begin), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<ConnectedSynchronizer>> GetConnectedSynchronizersAsync(
        Party? party = null,
        string? participantId = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        return Answering(nameof(GetConnectedSynchronizersAsync), [party, participantId, timeout], () => _canton.ConnectedSynchronizers ?? throw StagingMissing(
            "connected synchronizers", nameof(GetConnectedSynchronizersAsync), "WithConnectedSynchronizers"));
    }

    /// <inheritdoc />
    public Task<string> GetLedgerApiVersionAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        return Answering(nameof(GetLedgerApiVersionAsync), [timeout], () => _canton.LedgerApiVersion ?? throw StagingMissing(
            "Ledger API version", nameof(GetLedgerApiVersionAsync), "WithLedgerApiVersion"));
    }

    /// <inheritdoc />
    public Task<TransactionResult> GetUpdateByOffsetAsync(
        LedgerOffset offset,
        SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentOutOfRangeException.ThrowIfEqual(offset, LedgerOffset.Begin);
        return Answering(nameof(GetUpdateByOffsetAsync), [offset, submitter, timeout], () => _canton.UpdatesByOffset.TryGetValue(offset, out var result)
            ? result
            : throw StagingMissing($"update at offset {offset.Value}", nameof(GetUpdateByOffsetAsync), "WithUpdateByOffset"));
    }

    /// <inheritdoc />
    public Task<TransactionResult> GetUpdateByIdAsync(
        string updateId,
        SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentException.ThrowIfNullOrWhiteSpace(updateId);
        return Answering(nameof(GetUpdateByIdAsync), [updateId, submitter, timeout], () => _canton.UpdatesById.TryGetValue(updateId, out var result)
            ? result
            : throw StagingMissing($"update with id '{updateId}'", nameof(GetUpdateByIdAsync), "WithUpdateById"));
    }

    /// <inheritdoc />
    public Task<TransactionTree> GetUpdateTreeByOffsetAsync(
        LedgerOffset offset,
        SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentOutOfRangeException.ThrowIfEqual(offset, LedgerOffset.Begin);
        return Answering(nameof(GetUpdateTreeByOffsetAsync), [offset, submitter, timeout], () => _canton.UpdateTreesByOffset.TryGetValue(offset, out var tree)
            ? tree
            : throw StagingMissing(
                $"transaction tree at offset {offset.Value}",
                nameof(GetUpdateTreeByOffsetAsync),
                "WithUpdateTreeByOffset"));
    }

    /// <inheritdoc />
    public Task<TrafficCostEstimate?> EstimateTrafficCostAsync(
        CommandsSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(submission);
        _trafficCostEstimates.Enqueue(new RecordedTrafficCostEstimate(submission, timeout));
        return Answering(nameof(EstimateTrafficCostAsync), [submission, timeout], () => _canton.TrafficCostEstimate is { } staged
            ? staged.Estimate
            : throw StagingMissing(
                "traffic-cost estimate", nameof(EstimateTrafficCostAsync), "WithTrafficCostEstimate"));
    }

    private IReadOnlyList<CompletionStreamEvent> StagedCompletions() =>
        _canton.CompletionEvents ?? throw StagingMissing(
            "completion events", nameof(CompletionStreamAsync), "WithCompletionEvents");

    private static NotSupportedException StagingMissing(string what, string member, string builderCall) =>
        new($"FakeLedgerClient has no {what} staged for '{member}'. Stage it with " +
            $"FakeLedgerClient.Create().{builderCall}(...).Build() before exercising this path.");
}

/// <summary>
/// The Canton-specific behaviour a <see cref="FakeLedgerClient"/> replays beyond the neutral
/// <see cref="Daml.Ledger.Abstractions.ILedgerClient"/> surface: staged reassignment and
/// transaction-tree outcomes, completion-stream events, connected synchronizers, the Ledger API
/// version, the traffic-cost estimate, point-read transactions keyed by offset and id, and the
/// tree-shaped point read keyed by offset.
/// </summary>
internal sealed record FakeCantonSurface(
    IReadOnlyDictionary<Type, object> ReassignmentResults,
    ExerciseOutcome<TransactionTree>? TransactionTreeOutcome,
    IReadOnlyList<CompletionStreamEvent>? CompletionEvents,
    IReadOnlyList<ConnectedSynchronizer>? ConnectedSynchronizers,
    string? LedgerApiVersion,
    StagedTrafficCostEstimate? TrafficCostEstimate,
    IReadOnlyDictionary<LedgerOffset, TransactionResult> UpdatesByOffset,
    IReadOnlyDictionary<string, TransactionResult> UpdatesById,
    IReadOnlyDictionary<LedgerOffset, TransactionTree> UpdateTreesByOffset);

/// <summary>
/// A staged traffic-cost answer, boxed so that staging "the participant served no estimation" is
/// distinguishable from staging nothing at all.
/// </summary>
/// <param name="Estimate">The estimate to reply with, or <see langword="null"/> for a participant
/// that served no estimation.</param>
internal sealed record StagedTrafficCostEstimate(TrafficCostEstimate? Estimate);
