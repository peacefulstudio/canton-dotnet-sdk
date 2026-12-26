// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using RuntimeCommands = Daml.Runtime.Commands;

namespace Canton.Ledger.Testing;

public sealed partial class FakeLedgerClient
{
    /// <inheritdoc />
    public Task<PreparedSubmission> PrepareSubmissionAsync(
        RuntimeCommands.CommandsSubmission submission,
        HashingSchemeVersion? hashingSchemeVersion = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(submission);
        return Answering(nameof(PrepareSubmissionAsync), [submission, hashingSchemeVersion, timeout], () => _interactive.PreparedSubmission ?? throw StagingMissing(
            "prepared submission", nameof(PrepareSubmissionAsync), "WithPreparedSubmission"));
    }

    /// <inheritdoc />
    public Task ExecuteSubmissionAsync(
        SignedSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        RecordSigned(submission, timeout);
        return CallFailures.For(nameof(ExecuteSubmissionAsync), [submission, timeout]) is { } failure
            ? Task.FromException(failure)
            : Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<ExecutedSubmission> ExecuteSubmissionAndWaitAsync(
        SignedSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        RecordSigned(submission, timeout);
        return Answering(nameof(ExecuteSubmissionAndWaitAsync), [submission, timeout], () =>
        {
            var executed = _interactive.ExecutedSubmission ?? throw StagingMissing(
                "executed submission", nameof(ExecuteSubmissionAndWaitAsync), "WithExecutedSubmission");
            Interlocked.Increment(ref _committedWrites);
            return executed;
        });
    }

    /// <inheritdoc />
    public Task<TransactionResult> ExecuteSubmissionAndWaitForTransactionAsync(
        SignedSubmission submission,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        RecordSigned(submission, timeout);
        return Answering(nameof(ExecuteSubmissionAndWaitForTransactionAsync), [submission, submitter, timeout], () =>
        {
            var transaction = _interactive.ExecutedTransaction ?? throw StagingMissing(
                "executed transaction", nameof(ExecuteSubmissionAndWaitForTransactionAsync), "WithExecutedTransaction");
            Interlocked.Increment(ref _committedWrites);
            return transaction;
        });
    }

    /// <inheritdoc />
    public Task<PreferredPackages> GetPreferredPackagesAsync(
        IEnumerable<PackageVettingRequirement> requirements,
        SynchronizerId? synchronizerId = null,
        DateTimeOffset? vettingValidAt = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(requirements);
        return Answering(nameof(GetPreferredPackagesAsync), [requirements, synchronizerId, vettingValidAt, timeout], () => _interactive.PreferredPackages ?? throw StagingMissing(
            "preferred packages", nameof(GetPreferredPackagesAsync), "WithPreferredPackages"));
    }

    private void RecordSigned(SignedSubmission submission, TimeSpan? timeout)
    {
        ArgumentNullException.ThrowIfNull(submission);
        ArgumentException.ThrowIfNullOrWhiteSpace(submission.SubmissionId);
        _submissions.Enqueue(new RecordedSubmission.Execution(submission, timeout));
    }
}

/// <summary>
/// The interactive-submission answers a <see cref="FakeLedgerClient"/> replays: the prepared
/// submission, the two execute-and-wait results, and the preferred packages.
/// </summary>
internal sealed record FakeInteractiveSurface(
    PreparedSubmission? PreparedSubmission,
    ExecutedSubmission? ExecutedSubmission,
    TransactionResult? ExecutedTransaction,
    PreferredPackages? PreferredPackages);
