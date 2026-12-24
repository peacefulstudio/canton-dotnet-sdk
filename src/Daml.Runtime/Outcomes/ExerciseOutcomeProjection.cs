// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;

namespace Daml.Runtime.Outcomes;

/// <summary>
/// Projects a transaction-level <see cref="ExerciseOutcome{T}"/> (as returned by
/// <c>ILedgerWriter.TrySubmitAndWaitForTransactionAsync</c>) onto a typed result outcome,
/// running a caller-supplied projector over the committed transaction while propagating every
/// non-committed outcome faithfully. Centralises the outcome-mapping switch that codegen-emitted
/// <c>Try&lt;Choice&gt;Async</c> exercisers would otherwise each inline, so the exhaustive handling of
/// every <see cref="ExerciseOutcome{T}"/> variant lives — and is unit-tested — in one place.
/// </summary>
public static class ExerciseOutcomeProjection
{
    /// <summary>
    /// Maps an <see cref="ExerciseOutcome{T}"/> over <see cref="TransactionResult"/> onto an
    /// <see cref="ExerciseOutcome{T}"/> over <typeparamref name="TProjected"/>:
    /// <list type="bullet">
    ///   <item><see cref="ExerciseOutcome{T}.One"/> — the transaction committed;
    ///   <paramref name="projectCommitted"/> is invoked on it and its result returned unchanged (so
    ///   the projector may itself yield <c>One</c>, <c>None</c>, or <c>Many</c>).</item>
    ///   <item><see cref="ExerciseOutcome{T}.None"/> / <see cref="ExerciseOutcome{T}.Many"/> — re-wrapped
    ///   over <typeparamref name="TProjected"/>, <c>Many</c> carrying the same <c>ContractIds</c>.
    ///   These are only reachable from a non-conforming writer — a conforming
    ///   <c>TrySubmitAndWaitForTransactionAsync</c> yields <c>One</c>, <c>DamlError</c>,
    ///   <c>InfraError</c>, or <c>CommittedUndecodable</c> (a success response the client could not
    ///   read) — and are propagated faithfully rather than collapsed into a success shape or a
    ///   thrown exception, so a committed transaction is never misread as a submission failure and blindly
    ///   resubmitted.</item>
    ///   <item><see cref="ExerciseOutcome{T}.DamlError"/> / <see cref="ExerciseOutcome{T}.InfraError"/> /
    ///   <see cref="ExerciseOutcome{T}.CommittedUndecodable"/> —
    ///   re-wrapped over <typeparamref name="TProjected"/> with every field preserved.</item>
    /// </list>
    /// Whatever arm results carries the <see cref="ExerciseOutcome{T}.CommandId"/> and <see cref="ExerciseOutcome{T}.Operation"/> of
    /// <paramref name="outcome"/>.
    /// </summary>
    /// <typeparam name="TProjected">The projected success payload type.</typeparam>
    /// <param name="outcome">The transaction-level outcome to project.</param>
    /// <param name="projectCommitted">Projects the committed <see cref="TransactionResult"/> onto a typed
    /// result outcome. Invoked only for the <see cref="ExerciseOutcome{T}.One"/> case.</param>
    /// <returns>The projected outcome over <typeparamref name="TProjected"/>.</returns>
    public static ExerciseOutcome<TProjected> ProjectCommitted<TProjected>(
        this ExerciseOutcome<TransactionResult> outcome,
        Func<TransactionResult, ExerciseOutcome<TProjected>> projectCommitted)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(projectCommitted);

        var projected = outcome switch
        {
            ExerciseOutcome<TransactionResult>.One one => projectCommitted(one.Result),
            ExerciseOutcome<TransactionResult>.None => new ExerciseOutcome<TProjected>.None(),
            ExerciseOutcome<TransactionResult>.Many many => new ExerciseOutcome<TProjected>.Many(many.ContractIds),
            ExerciseOutcome<TransactionResult>.DamlError e => new ExerciseOutcome<TProjected>.DamlError(e.Category, e.ErrorId, e.Message, e.Metadata),
            ExerciseOutcome<TransactionResult>.InfraError e => new ExerciseOutcome<TProjected>.InfraError(e.Status, e.Message, e.Category, e.SourceException),
            ExerciseOutcome<TransactionResult>.CommittedUndecodable e => new ExerciseOutcome<TProjected>.CommittedUndecodable(e.UpdateId, e.Message, e.SourceException),
            _ => throw new UnreachableException($"Unexpected outcome {outcome.GetType().Name} from TrySubmitAndWaitForTransactionAsync."),
        };

        return projected.WithOriginOf(outcome);
    }

    /// <summary>
    /// The Exercise-result projection: finds the exercise of <paramref name="choice"/> on
    /// <paramref name="contractId"/> in a committed <paramref name="transaction"/> and decodes its
    /// result through the choice's <c>ResultDecoder</c> into <see cref="ExerciseOutcome{T}.One"/>.
    /// Codegen-emitted <c>Try&lt;Choice&gt;Async</c> exercisers call this from the projector they hand
    /// to <see cref="ProjectCommitted{TProjected}"/>; hand-written bindings may do the same.
    /// </summary>
    /// <remarks>
    /// An exercised event matches when it carries <paramref name="contractId"/>, the choice name, and
    /// the identity of <typeparamref name="TOwner"/>. A template owner is compared by package name,
    /// module and entity with the event's template id, so package-id drift from an upgrade still
    /// matches while a template of the same module and entity in another package, or an event that
    /// names no package, does not. An interface owner is compared by exact package id, module and
    /// entity with the event's interface id, because interfaces are not upgradeable. An exercise of the
    /// same choice on another contract in the same transaction is not a match.
    /// A result that fails to decode, and a transaction with no matching exercised event, are returned as
    /// <see cref="ExerciseOutcome{T}.CommittedUndecodable"/> because the command already committed; an
    /// <see cref="OperationCanceledException"/> from the decoder propagates.
    /// </remarks>
    /// <typeparam name="TOwner">The template or interface marker that declares the choice.</typeparam>
    /// <typeparam name="TArg">The choice argument type.</typeparam>
    /// <typeparam name="TResult">The choice result type.</typeparam>
    /// <param name="transaction">The committed transaction to read.</param>
    /// <param name="choice">The generated choice descriptor, supplying the choice name and result decoder.</param>
    /// <param name="contractId">The contract the choice was exercised on.</param>
    /// <returns><see cref="ExerciseOutcome{T}.One"/> carrying the decoded result, or
    /// <see cref="ExerciseOutcome{T}.CommittedUndecodable"/> when decoding fails or the transaction carries
    /// no matching exercised event (a custom writer dropped exercised events, or the transaction was
    /// requested without them (<c>ACS_DELTA</c>)); its message says which.</returns>
    public static ExerciseOutcome<TResult> ProjectChoiceResult<TOwner, TArg, TResult>(
        this TransactionResult transaction,
        Choice<TOwner, TArg, TResult> choice,
        string contractId)
        where TOwner : IDamlType
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(contractId);

        return ExerciseResultProjector.Project(
            transaction,
            TOwner.DamlTypeId,
            choice.Name,
            result => choice.ResultDecoder(ReadCarried(result, choice)),
            contractId);
    }

    /// <summary>
    /// The by-key Exercise-result projection: finds the root exercise of a committed
    /// <paramref name="transaction"/> and decodes its result through the choice's <c>ResultDecoder</c>,
    /// pairing it with the contract the ledger resolved the key to. Codegen-emitted
    /// <c>Try&lt;Choice&gt;ByKeyAsync</c> exercisers call this from the projector they hand to
    /// <see cref="ProjectCommitted{TProjected}"/>.
    /// </summary>
    /// <remarks>
    /// The root exercise is the one exercised event that no other exercised event's
    /// <c>[node_id, last_descendant_node_id]</c> range encloses; the order of the transaction's event list
    /// is not relied on. It must belong to <typeparamref name="TOwner"/> (compared by package name, module
    /// and entity, as <see cref="ProjectChoiceResult{TOwner, TArg, TResult}"/> does) and carry the choice
    /// name. An event that carries no node ids encloses nothing and is enclosed by nothing, so a transaction
    /// holding a single exercised event resolves to it. A result that fails to decode, and a transaction with
    /// no single root exercise, are returned as <see cref="ExerciseOutcome{T}.CommittedUndecodable"/> because
    /// the command already committed; an <see cref="OperationCanceledException"/> from the decoder propagates.
    /// </remarks>
    /// <typeparam name="TOwner">The keyed template that declares the choice.</typeparam>
    /// <typeparam name="TArg">The choice argument type.</typeparam>
    /// <typeparam name="TResult">The choice result type.</typeparam>
    /// <param name="transaction">The committed transaction to read.</param>
    /// <param name="choice">The generated choice descriptor, supplying the choice name and result decoder.</param>
    /// <returns><see cref="ExerciseOutcome{T}.One"/> carrying the resolved contract id and the decoded result,
    /// or <see cref="ExerciseOutcome{T}.CommittedUndecodable"/> when decoding fails or the transaction has no
    /// single root exercise of the choice on <typeparamref name="TOwner"/>: a custom writer dropped exercised
    /// events, or returned several exercised events without node ids, or the transaction was requested without
    /// exercised events (<c>ACS_DELTA</c>). Node ids cannot be set from outside the SDK, so a custom writer whose
    /// transaction nests exercises builds a <see cref="TransactionTree"/> and returns
    /// <see cref="TransactionTreeExtensions.ToTransactionResult"/> of it, which numbers the nodes.</returns>
    public static ExerciseOutcome<ByKeyExercise<TOwner, TResult>> ProjectByKeyExercise<TOwner, TArg, TResult>(
        this TransactionResult transaction,
        Choice<TOwner, TArg, TResult> choice)
        where TOwner : IDamlType
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(choice);

        return ExerciseResultProjector.ProjectRootExercise<TOwner, TResult>(
            transaction,
            TOwner.DamlTypeId,
            choice.Name,
            result => choice.ResultDecoder(ReadCarried(result, choice)));
    }

    internal static DamlValue ReadCarried<TOwner, TArg, TResult>(
        DamlValue result, Choice<TOwner, TArg, TResult> choice)
        where TOwner : IDamlType =>
        result is DamlUndecodedJson undecoded
            ? UndecodedJsonReader.ReadWith(undecoded, typeof(TResult).Name, choice.ResultJsonReader)
            : result;
}
