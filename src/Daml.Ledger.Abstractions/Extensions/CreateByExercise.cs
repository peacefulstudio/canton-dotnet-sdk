// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Daml.Runtime;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;

namespace Daml.Ledger.Abstractions.Extensions;

/// <summary>
/// Create-by-exercise convenience: exercise a choice and lift the contracts it created
/// into typed <see cref="ContractId{TTemplate}"/> values. The single-result
/// (<c>*One*</c>) and multi-result (<c>*Many*</c>) shapes are split so callers name up
/// front how many contracts of the target template they expect, and no outcome is ever
/// silently collapsed into a success shape.
/// </summary>
public static class CreateByExercise
{
    /// <summary>
    /// Exercises <paramref name="choice"/> and lifts the single created
    /// <typeparamref name="TTemplate"/> into an <see cref="ExerciseOutcome{T}"/> over its
    /// <see cref="ContractId{T}"/>. Exactly one created <typeparamref name="TTemplate"/>
    /// yields <see cref="ExerciseOutcome{T}.One"/>; none yields
    /// <see cref="ExerciseOutcome{T}.None"/>; more than one yields
    /// <see cref="ExerciseOutcome{T}.Many"/> carrying every created contract id.
    /// A writer-level <see cref="ExerciseOutcome{T}.Many"/> (multiple root transactions)
    /// is propagated faithfully rather than discarded. Use
    /// <see cref="TryCreateManyByExerciseAsync{TTemplate}(ILedgerWriter,ExerciseCommand,SubmitterInfo,string?,CommandId?,TimeSpan?,Func{CommandsSubmission,CommandsSubmission}?,CancellationToken)"/>
    /// when the choice is expected to create any number of <typeparamref name="TTemplate"/> contracts.
    /// </summary>
    public static Task<ExerciseOutcome<ContractId<TTemplate>>> TryCreateOneByExerciseAsync<TTemplate>(
        this ILedgerWriter writer,
        ExerciseCommand choice,
        SubmitterInfo submitter,
        string? workflowId = null,
        CommandId? commandId = null,
        TimeSpan? timeout = null,
        Func<CommandsSubmission, CommandsSubmission>? configure = null,
        CancellationToken cancellationToken = default)
        where TTemplate : IDamlType
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        ArgumentNullException.ThrowIfNull(writer);

        var submission = writer.TrySubmitSingleAsync(choice, submitter, workflowId, commandId, timeout, RequestingViewOf<TTemplate>(configure), cancellationToken);

        return ProjectCommittedAsync(submission, ProjectSingleCreated<TTemplate>);
    }

    /// <summary>
    /// Exercises <paramref name="choice"/> and lifts every created
    /// <typeparamref name="TTemplate"/> into an <see cref="ExerciseOutcome{T}"/> over the
    /// <see cref="EquatableArray{T}">EquatableArray&lt;ContractId&lt;TTemplate&gt;&gt;</see>
    /// that <see cref="TransactionResultExtensions.All{T}"/> projects, so two outcomes over the
    /// same created contracts compare equal.
    /// A conforming writer yields only <see cref="ExerciseOutcome{T}.One"/> (whose array holds
    /// all created <typeparamref name="TTemplate"/> contracts, in transaction order — it may be
    /// empty when the choice created none), <see cref="ExerciseOutcome{T}.DamlError"/>,
    /// <see cref="ExerciseOutcome{T}.InfraError"/>, or
    /// <see cref="ExerciseOutcome{T}.CommittedUndecodable"/> (a success response the client could
    /// not read; the command committed, so do not resubmit it). A writer-level
    /// <see cref="ExerciseOutcome{T}.None"/> or <see cref="ExerciseOutcome{T}.Many"/> is
    /// only reachable from a non-conforming writer and is propagated faithfully rather
    /// than collapsed.
    /// </summary>
    public static Task<ExerciseOutcome<EquatableArray<ContractId<TTemplate>>>> TryCreateManyByExerciseAsync<TTemplate>(
        this ILedgerWriter writer,
        ExerciseCommand choice,
        SubmitterInfo submitter,
        string? workflowId = null,
        CommandId? commandId = null,
        TimeSpan? timeout = null,
        Func<CommandsSubmission, CommandsSubmission>? configure = null,
        CancellationToken cancellationToken = default)
        where TTemplate : IDamlType
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        ArgumentNullException.ThrowIfNull(writer);

        var submission = writer.TrySubmitSingleAsync(choice, submitter, workflowId, commandId, timeout, RequestingViewOf<TTemplate>(configure), cancellationToken);

        return ProjectCommittedAsync(
            submission,
            result => new ExerciseOutcome<EquatableArray<ContractId<TTemplate>>>.One(result.All<TTemplate>()));
    }

    /// <summary>
    /// Exercises <paramref name="choice"/> and returns the single created
    /// <typeparamref name="TTemplate"/> contract id, throwing on any other outcome.
    /// Throws <see cref="LedgerOperationException"/> when the choice created no
    /// <typeparamref name="TTemplate"/> (expected exactly one), when it created more than
    /// one (use
    /// <see cref="CreateManyByExerciseAsync{TTemplate}(ILedgerWriter,ExerciseCommand,SubmitterInfo,string?,CommandId?,TimeSpan?,Func{CommandsSubmission,CommandsSubmission}?,CancellationToken)"/>
    /// instead), or on a Daml or infrastructure error.
    /// When the cancellation token is already cancelled and the outcome is an infrastructure
    /// error, a bare <see cref="OperationCanceledException"/> is thrown instead of the
    /// <see cref="LedgerOperationException"/>; the command id, status and commit state are
    /// not available from it.
    /// For structured handling, use
    /// <see cref="TryCreateOneByExerciseAsync{TTemplate}(ILedgerWriter,ExerciseCommand,SubmitterInfo,string?,CommandId?,TimeSpan?,Func{CommandsSubmission,CommandsSubmission}?,CancellationToken)"/>.
    /// </summary>
    public static Task<ContractId<TTemplate>> CreateOneByExerciseAsync<TTemplate>(
        this ILedgerWriter writer,
        ExerciseCommand choice,
        SubmitterInfo submitter,
        string? workflowId = null,
        CommandId? commandId = null,
        TimeSpan? timeout = null,
        Func<CommandsSubmission, CommandsSubmission>? configure = null,
        CancellationToken cancellationToken = default)
        where TTemplate : IDamlType
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        ArgumentNullException.ThrowIfNull(writer);
        var submittedCommandId = WriterExtensionHelpers.CommandIdOrMint(commandId);
        var pending = writer.TryCreateOneByExerciseAsync<TTemplate>(choice, submitter, workflowId, submittedCommandId, timeout, configure, cancellationToken);

        return UnwrapSingleCreatedAsync<TTemplate>(pending, submittedCommandId, cancellationToken);
    }

    private static async Task<ContractId<TTemplate>> UnwrapSingleCreatedAsync<TTemplate>(
        Task<ExerciseOutcome<ContractId<TTemplate>>> pending,
        CommandId submittedCommandId,
        CancellationToken cancellationToken)
        where TTemplate : IDamlType
    {
        var outcome = await pending.ConfigureAwait(false);

        return OutcomeUnwrapPolicy.Value(
            outcome,
            ValueIntent.RequireOne,
            "TryCreateOneByExerciseAsync",
            static () => $"Exercising the choice yielded no result (None) for {typeof(TTemplate).Name}; expected exactly one.",
            static count => $"Exercising the choice yielded Many ({count}) for {typeof(TTemplate).Name}; expected exactly one. Use CreateManyByExerciseAsync to collect them.",
            submittedCommandId,
            cancellationToken);
    }

    /// <summary>
    /// Exercises <paramref name="choice"/> and returns every created
    /// <typeparamref name="TTemplate"/> contract id in transaction order, throwing on
    /// error. Carried as the
    /// <see cref="EquatableArray{T}">EquatableArray&lt;ContractId&lt;TTemplate&gt;&gt;</see>
    /// <see cref="TransactionResultExtensions.All{T}"/> projects, so two results over the same
    /// created contracts compare equal; it may be empty when the choice created no
    /// <typeparamref name="TTemplate"/>. Throws
    /// <see cref="LedgerOperationException"/> on a Daml or infrastructure error, or when a
    /// non-conforming writer yields a <c>None</c> / <c>Many</c> outcome.
    /// When the cancellation token is already cancelled and the outcome is an infrastructure
    /// error, a bare <see cref="OperationCanceledException"/> is thrown instead of the
    /// <see cref="LedgerOperationException"/>; the command id, status and commit state are
    /// not available from it.
    /// For structured handling, use
    /// <see cref="TryCreateManyByExerciseAsync{TTemplate}(ILedgerWriter,ExerciseCommand,SubmitterInfo,string?,CommandId?,TimeSpan?,Func{CommandsSubmission,CommandsSubmission}?,CancellationToken)"/>.
    /// </summary>
    public static Task<EquatableArray<ContractId<TTemplate>>> CreateManyByExerciseAsync<TTemplate>(
        this ILedgerWriter writer,
        ExerciseCommand choice,
        SubmitterInfo submitter,
        string? workflowId = null,
        CommandId? commandId = null,
        TimeSpan? timeout = null,
        Func<CommandsSubmission, CommandsSubmission>? configure = null,
        CancellationToken cancellationToken = default)
        where TTemplate : IDamlType
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        ArgumentNullException.ThrowIfNull(writer);
        var submittedCommandId = WriterExtensionHelpers.CommandIdOrMint(commandId);
        var pending = writer.TryCreateManyByExerciseAsync<TTemplate>(choice, submitter, workflowId, submittedCommandId, timeout, configure, cancellationToken);

        return UnwrapAllCreatedAsync<TTemplate>(pending, submittedCommandId, cancellationToken);
    }

    private static async Task<EquatableArray<ContractId<TTemplate>>> UnwrapAllCreatedAsync<TTemplate>(
        Task<ExerciseOutcome<EquatableArray<ContractId<TTemplate>>>> pending,
        CommandId submittedCommandId,
        CancellationToken cancellationToken)
        where TTemplate : IDamlType
    {
        var outcome = await pending.ConfigureAwait(false);

        return OutcomeUnwrapPolicy.Value(
            outcome,
            ValueIntent.RequireOne,
            "TryCreateManyByExerciseAsync",
            static () => $"Exercising the choice yielded no result (None) for {typeof(TTemplate).Name}; a conforming writer returns One carrying every created contract.",
            static count => $"Exercising the choice yielded Many ({count}) for {typeof(TTemplate).Name}; a conforming writer returns One carrying every created contract.",
            submittedCommandId,
            cancellationToken);
    }

    internal static async Task<ExerciseOutcome<TProjected>> ProjectCommittedAsync<TProjected>(
        Task<ExerciseOutcome<TransactionResult>> submission,
        Func<TransactionResult, ExerciseOutcome<TProjected>> project)
    {
        var outcome = await submission.ConfigureAwait(false);

        return outcome.ProjectCommitted(project);
    }

    private static Func<CommandsSubmission, CommandsSubmission>? RequestingViewOf<T>(
        Func<CommandsSubmission, CommandsSubmission>? configure)
        where T : IDamlType =>
        T.DamlTypeId.Kind == DamlTypeKind.Interface
            ? submission => (configure is null ? submission : configure(submission))?.WithInterfaceViewRequest<T>()!
            : configure;

    internal static ExerciseOutcome<ContractId<TTemplate>> ProjectSingleCreated<TTemplate>(TransactionResult result)
        where TTemplate : IDamlType
    {
        var created = result.All<TTemplate>();
        return created.Count switch
        {
            1 => new ExerciseOutcome<ContractId<TTemplate>>.One(created[0]),
            0 => new ExerciseOutcome<ContractId<TTemplate>>.None(),
            _ => new ExerciseOutcome<ContractId<TTemplate>>.Many([.. created.Select(id => id.Value)]),
        };
    }
}
