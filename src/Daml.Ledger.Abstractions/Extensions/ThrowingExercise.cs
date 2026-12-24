// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Threading;
using System.Threading.Tasks;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;

namespace Daml.Ledger.Abstractions.Extensions;

/// <summary>
/// Throwing convenience overloads over <see cref="ILedgerWriter"/>.
/// These wrap the structured <c>Try*</c> primitives and throw on error outcomes.
/// </summary>
public static class ThrowingExercise
{
    /// <summary>
    /// Exercises a choice using a multi-party <see cref="SubmitterInfo"/> and returns
    /// the typed result. Throws <see cref="LedgerOperationException"/> on a Daml error or an
    /// error outcome.
    /// When the cancellation token is already cancelled and the outcome is an infrastructure
    /// error, a bare <see cref="OperationCanceledException"/> is thrown instead of the
    /// <see cref="LedgerOperationException"/>; the command id, status and commit state are
    /// not available from it.
    /// For structured error handling, use
    /// <see cref="ILedgerWriter.TryExerciseAsync{TResult}(ExerciseCommand,SubmitterInfo,string?,CommandId?,TimeSpan?,CancellationToken)"/> instead.
    /// </summary>
    public static Task<TResult> ExerciseAsync<TResult>(
        this ILedgerWriter writer,
        ExerciseCommand command,
        SubmitterInfo submitter,
        string? workflowId = null,
        CommandId? commandId = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(command);
        var submittedCommandId = WriterExtensionHelpers.CommandIdOrMint(commandId);
        var pending = writer.TryExerciseAsync<TResult>(command, submitter, workflowId, submittedCommandId, timeout, cancellationToken);

        return UnwrapResultAsync(pending, submittedCommandId, cancellationToken);
    }

    private static async Task<TResult> UnwrapResultAsync<TResult>(
        Task<ExerciseOutcome<TResult>> pending,
        CommandId submittedCommandId,
        CancellationToken cancellationToken)
    {
        var outcome = await pending.ConfigureAwait(false);
        return outcome.GetResultOrThrow(submittedCommandId, cancellationToken);
    }

    /// <summary>
    /// Exercises a void choice with an explicit submitter, throwing on failure.
    /// Submits the exercise as a single-command transaction and discards the result.
    /// A <c>None</c> outcome throws <see cref="LedgerOperationException"/>: a method whose
    /// contract is to throw on failure cannot return normally when the writer reports that
    /// the submission produced no transaction.
    /// A <c>Many</c> outcome succeeds: the transaction committed, so reporting it as a
    /// submission failure would risk a resubmission of already-accepted work. A
    /// <c>CommittedUndecodable</c> outcome succeeds for the same reason — the transaction
    /// committed, only its response could not be decoded, which this void caller discards
    /// regardless.
    /// Structured Daml errors also throw <see cref="LedgerOperationException"/>, and so do
    /// infrastructure errors unless the token is already cancelled.
    /// When the cancellation token is already cancelled and the outcome is an infrastructure
    /// error, a bare <see cref="OperationCanceledException"/> is thrown instead of the
    /// <see cref="LedgerOperationException"/>; the command id, status and commit state are
    /// not available from it.
    /// For structured error handling, use
    /// <see cref="SingleCommandExtensions.TrySubmitSingleAsync(ILedgerWriter,ICommand,SubmitterInfo,string?,CommandId?,TimeSpan?,Func{CommandsSubmission,CommandsSubmission}?,CancellationToken)"/> instead.
    /// </summary>
    public static Task ExerciseAsync(
        this ILedgerWriter writer,
        ExerciseCommand command,
        SubmitterInfo submitter,
        string? workflowId = null,
        CommandId? commandId = null,
        TimeSpan? timeout = null,
        Func<CommandsSubmission, CommandsSubmission>? configure = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        ArgumentNullException.ThrowIfNull(writer);
        var submittedCommandId = WriterExtensionHelpers.CommandIdOrMint(commandId);
        var pending = writer.TrySubmitSingleAsync(command, submitter, workflowId, submittedCommandId, timeout, configure, cancellationToken);

        return DiscardOutcomeAsync(pending, submittedCommandId, cancellationToken);
    }

    private static async Task DiscardOutcomeAsync(
        Task<ExerciseOutcome<TransactionResult>> pending,
        CommandId submittedCommandId,
        CancellationToken cancellationToken)
    {
        var outcome = await pending.ConfigureAwait(false);
        OutcomeUnwrapPolicy.Discard(outcome, DiscardIntent.RejectNone, "TrySubmitSingleAsync", submittedCommandId, cancellationToken);
    }

    private static T GetResultOrThrow<T>(this ExerciseOutcome<T> outcome, CommandId commandId, CancellationToken cancellationToken) =>
        OutcomeUnwrapPolicy.Value(
            outcome,
            ValueIntent.RequireOne,
            "TryExerciseAsync",
            static () => "TryExerciseAsync returned no result (None); expected exactly one. Use TryExerciseAsync for structured handling.",
            static count => $"TryExerciseAsync returned Many ({count} results); use TryCreateManyByExerciseAsync to collect created contract ids, or inspect the TransactionResult directly.",
            commandId,
            cancellationToken);
}
