// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Ledger.Abstractions;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;

namespace Canton.Ledger.Abstractions;

/// <summary>
/// Typed accessors over <see cref="TransactionResult.ExercisedEvents"/> that deserialize a
/// choice's <see cref="ExercisedEvent.ExerciseResult"/> into a typed return value (e.g.
/// <c>choice GetTrailingTwap : Decimal</c>). The result decodes through the generated choice
/// descriptor the event's own interface id, then template id, resolves to, so variants, enums,
/// generic types and collections decode too. When no generated binding resolves, or its result type
/// is not assignable to the requested type, the result decodes through
/// <see cref="DamlValueExtensions.FromDamlValue{TResult}"/> instead, and a <see cref="DamlValue"/>
/// target receives the raw value.
/// </summary>
public static class TransactionResultExerciseExtensions
{
    /// <summary>
    /// Returns the typed return value of the single exercised event whose
    /// <see cref="ExercisedEvent.ChoiceName"/> equals <paramref name="choiceName"/> (ordinal),
    /// decoded through the resolved generated choice descriptor, or through
    /// <see cref="DamlValueExtensions.FromDamlValue{TResult}"/> when none resolves.
    /// </summary>
    /// <returns>
    /// The decoded return value, or <c>null</c> when the choice result legitimately decodes to
    /// <c>null</c> (e.g. an <c>Optional</c>- or unit-shaped choice return).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="result"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="choiceName"/> is <c>null</c> or empty.</exception>
    /// <exception cref="InvalidOperationException">Zero or more than one event matches <paramref name="choiceName"/>.</exception>
    /// <exception cref="LedgerOperationException">
    /// The transaction committed, but a matching choice result could not be decoded as
    /// <typeparamref name="TReturn"/>, for example a Daml <c>Numeric</c> that overflows
    /// <see cref="decimal"/>. <see cref="LedgerOperationException.CommitState"/> is
    /// <see cref="CommitState.Committed"/> and <see cref="LedgerOperationException.UpdateId"/> is
    /// the transaction's <see cref="TransactionResult.UpdateId"/>; do not resubmit the command.
    /// The decode failure is the <see cref="Exception.InnerException"/>.
    /// </exception>
    public static TReturn? ExerciseResult<TReturn>(this TransactionResult result, string choiceName)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrEmpty(choiceName);

        var matches = MatchingExercisedEvents(result, choiceName);
        return matches.Count switch
        {
            1 => DecodeCommitted<TReturn>(result, matches[0]),
            0 => throw new InvalidOperationException(
                $"Transaction contains no exercised event for choice '{choiceName}'."),
            _ => throw new InvalidOperationException(
                $"Transaction contains {matches.Count} exercised events for choice '{choiceName}', expected exactly 1."),
        };
    }

    /// <summary>
    /// <see cref="ChoiceName"/>-typed overload of
    /// <see cref="ExerciseResult{TReturn}(TransactionResult, string)"/>, matching the typed
    /// submission surface of <c>Daml.Runtime</c> command types.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="result"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="choiceName"/> is a default (uninitialized) <see cref="ChoiceName"/>,
    /// or zero or more than one event matches it.
    /// </exception>
    /// <exception cref="LedgerOperationException">
    /// The transaction committed, but a matching choice result could not be decoded as
    /// <typeparamref name="TReturn"/>, for example a Daml <c>Numeric</c> that overflows
    /// <see cref="decimal"/>. <see cref="LedgerOperationException.CommitState"/> is
    /// <see cref="CommitState.Committed"/> and <see cref="LedgerOperationException.UpdateId"/> is
    /// the transaction's <see cref="TransactionResult.UpdateId"/>; do not resubmit the command.
    /// The decode failure is the <see cref="Exception.InnerException"/>.
    /// </exception>
    public static TReturn? ExerciseResult<TReturn>(this TransactionResult result, ChoiceName choiceName) =>
        result.ExerciseResult<TReturn>(choiceName.Value);

    /// <summary>
    /// Returns the typed return values of every exercised event whose
    /// <see cref="ExercisedEvent.ChoiceName"/> equals <paramref name="choiceName"/> (ordinal),
    /// in transaction order. Returns an empty collection when no event matches.
    /// </summary>
    /// <returns>
    /// The decoded return values in transaction order. An element is <c>null</c> when that choice
    /// result legitimately decodes to <c>null</c> (e.g. an <c>Optional</c>- or unit-shaped choice
    /// return).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="result"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="choiceName"/> is <c>null</c> or empty.</exception>
    /// <exception cref="LedgerOperationException">
    /// The transaction committed, but a matching choice result could not be decoded as
    /// <typeparamref name="TReturn"/>, for example a Daml <c>Numeric</c> that overflows
    /// <see cref="decimal"/>. <see cref="LedgerOperationException.CommitState"/> is
    /// <see cref="CommitState.Committed"/> and <see cref="LedgerOperationException.UpdateId"/> is
    /// the transaction's <see cref="TransactionResult.UpdateId"/>; do not resubmit the command.
    /// The decode failure is the <see cref="Exception.InnerException"/>.
    /// </exception>
    public static IReadOnlyList<TReturn?> AllExerciseResults<TReturn>(this TransactionResult result, string choiceName)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrEmpty(choiceName);

        var matches = MatchingExercisedEvents(result, choiceName);
        var results = new TReturn?[matches.Count];
        for (var i = 0; i < matches.Count; i++)
        {
            results[i] = DecodeCommitted<TReturn>(result, matches[i]);
        }
        return results;
    }

    /// <summary>
    /// <see cref="ChoiceName"/>-typed overload of
    /// <see cref="AllExerciseResults{TReturn}(TransactionResult, string)"/>, matching the typed
    /// submission surface of <c>Daml.Runtime</c> command types.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="result"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="choiceName"/> is a default (uninitialized) <see cref="ChoiceName"/>.
    /// </exception>
    /// <exception cref="LedgerOperationException">
    /// The transaction committed, but a matching choice result could not be decoded as
    /// <typeparamref name="TReturn"/>, for example a Daml <c>Numeric</c> that overflows
    /// <see cref="decimal"/>. <see cref="LedgerOperationException.CommitState"/> is
    /// <see cref="CommitState.Committed"/> and <see cref="LedgerOperationException.UpdateId"/> is
    /// the transaction's <see cref="TransactionResult.UpdateId"/>; do not resubmit the command.
    /// The decode failure is the <see cref="Exception.InnerException"/>.
    /// </exception>
    public static IReadOnlyList<TReturn?> AllExerciseResults<TReturn>(this TransactionResult result, ChoiceName choiceName) =>
        result.AllExerciseResults<TReturn>(choiceName.Value);

    private static TReturn DecodeCommitted<TReturn>(TransactionResult result, ExercisedEvent exercised)
    {
        try
        {
            return ExercisedResultDecoder.Decode<TReturn>(exercised);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new LedgerOperationException(
                $"Transaction '{result.UpdateId}' committed, but the result of choice '{exercised.ChoiceName.Value}' "
                + $"could not be decoded as {typeof(TReturn)}; do not resubmit the command, read the transaction "
                + $"by its update id instead: {ex.Message}",
                result.UpdateId,
                ex);
        }
    }

    private static List<ExercisedEvent> MatchingExercisedEvents(TransactionResult result, string choiceName)
    {
        var matches = new List<ExercisedEvent>(result.ExercisedEvents.Count);
        foreach (var exercised in result.ExercisedEvents)
        {
            if (string.Equals(exercised.ChoiceName.Value, choiceName, StringComparison.Ordinal))
            {
                matches.Add(exercised);
            }
        }
        return matches;
    }
}
