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

/// <summary>
/// Fluent builder that stages the stream reads and command outcomes a
/// <see cref="FakeLedgerClient"/> replays, keyed by Daml type. Obtain one from
/// <see cref="FakeLedgerClient.Create"/>, chain <c>With*</c> calls, then call
/// <see cref="Build"/>.
/// </summary>
public sealed partial class FakeLedgerClientBuilder
{
    private readonly Dictionary<Type, object> _activeContracts = [];
    private readonly Dictionary<Type, object> _contractEvents = [];
    private readonly Dictionary<Type, object> _ledgerEffects = [];
    private readonly Dictionary<Type, object> _exerciseResults = [];
    private readonly Dictionary<Type, object> _createResults = [];
    private readonly Dictionary<Type, object> _reassignmentResults = [];
    private readonly Dictionary<Type, object> _activeInterfaceContracts = [];
    private readonly Dictionary<Type, object> _interfaceEvents = [];
    private readonly Dictionary<Type, object> _interfaceLedgerEffects = [];
    private readonly Dictionary<LedgerOffset, TransactionResult> _updatesByOffset = [];
    private readonly Dictionary<string, TransactionResult> _updatesById = [];
    private readonly Dictionary<LedgerOffset, TransactionTree> _updateTreesByOffset = [];
    private LedgerOffset? _ledgerEnd;
    private IReadOnlyList<CompletionStreamEvent>? _completionEvents;
    private IReadOnlyList<ConnectedSynchronizer>? _connectedSynchronizers;
    private string? _ledgerApiVersion;
    private IReadOnlyList<ExerciseOutcome<TransactionResult>> _submissionOutcomes = [];
    private SubmitAndWaitResult? _submitAndWaitResult;
    private ExerciseOutcome<TransactionTree>? _transactionTreeOutcome;
    private StagedTrafficCostEstimate? _trafficCostEstimate;
    private PreparedSubmission? _preparedSubmission;
    private ExecutedSubmission? _executedSubmission;
    private TransactionResult? _executedTransaction;
    private PreferredPackages? _preferredPackages;
    private Func<FakeCall, Exception?>? _throwingCallFailure;
    private bool _throwingCallFailureAlsoFromTryMembers;
    private TimeProvider _timeProvider = TimeProvider.System;

    /// <summary>
    /// Stages the clock the fake reports as <see cref="FakeLedgerClient.TimeProvider"/>, the one a
    /// <c>timeout</c> argument is measured on. Pass a <c>FakeTimeProvider</c> to expire a timeout
    /// deterministically.
    /// </summary>
    /// <param name="timeProvider">The clock the fake's timeouts run on.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithTimeProvider(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
        return this;
    }

    /// <summary>
    /// Stages the offset <see cref="FakeLedgerClient.GetLedgerEndAsync"/> starts from. The end
    /// advances by one offset per committed write, so an event a caller expects to find in a
    /// bounded window opened around the <c>n</c>th write belongs at <paramref name="offset"/>
    /// plus <c>n</c>.
    /// </summary>
    /// <param name="offset">The ledger end offset before any write.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithLedgerEnd(LedgerOffset offset)
    {
        _ledgerEnd = offset;
        return this;
    }

    /// <summary>
    /// Stages the active-contract-set snapshot entries that
    /// <see cref="FakeLedgerClient.SubscribeActiveAsync{T}"/> replays for <typeparamref name="T"/>.
    /// The sequence must end the way a participant ends a snapshot: on a single terminal
    /// <see cref="AcsSnapshotEntry{T}.Checkpoint"/> or <see cref="AcsSnapshotEntry{T}.StreamError"/>,
    /// in last position, with nothing staged after it. Use
    /// <see cref="WithMalformedActiveContracts{T}"/> to stage a snapshot that breaks that contract
    /// on purpose.
    /// </summary>
    /// <typeparam name="T">The Daml template or interface marker the snapshot is for.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="events"/> reaches no terminal entry, or stages an entry after one.
    /// </exception>
    public FakeLedgerClientBuilder WithActiveContracts<T>(params AcsSnapshotEntry<T>[] events)
        where T : ITemplate, IDamlRecord<T>
    {
        ArgumentNullException.ThrowIfNull(events);
        _activeContracts[typeof(T)] = AcsSnapshotContract.Terminated(events, nameof(events));
        return this;
    }

    /// <summary>
    /// Stages active-contract-set snapshot entries for <typeparamref name="T"/> <em>without</em> the
    /// terminal-entry check <see cref="WithActiveContracts{T}"/> applies, so
    /// <see cref="FakeLedgerClient.SubscribeActiveAsync{T}"/> replays a snapshot no participant can
    /// produce — one that stops short of its terminal entry, or carries rows after it.
    /// </summary>
    /// <remarks>
    /// This exists for one job: driving a consumer's own truncation or fault handling from the
    /// malformed input it is written to reject. Reach for it only when the broken shape <em>is</em>
    /// the subject of the test — a snapshot staged here proves nothing about behaviour against a
    /// real ledger, because the ledger never emits one.
    /// </remarks>
    /// <typeparam name="T">The Daml template or interface marker the snapshot is for.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithMalformedActiveContracts<T>(params AcsSnapshotEntry<T>[] events)
        where T : ITemplate, IDamlRecord<T>
    {
        ArgumentNullException.ThrowIfNull(events);
        _activeContracts[typeof(T)] = events.ToArray();
        return this;
    }

    /// <summary>
    /// Stages the contract stream events that <see cref="FakeLedgerClient.SubscribeAsync{T}"/>
    /// (the ACS-delta shape) replays for <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="T">The Daml template or interface marker the stream is for.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="events"/> stages an <see cref="ContractStreamEvent{T}.Exercised"/> event, which the ACS-delta shape never emits.
    /// </exception>
    public FakeLedgerClientBuilder WithContractEvents<T>(params ContractStreamEvent<T>[] events)
        where T : ITemplate, IDamlRecord<T>
    {
        ArgumentNullException.ThrowIfNull(events);
        _contractEvents[typeof(T)] = StreamShapeContract.AcsDelta(events, nameof(events));
        return this;
    }

    /// <summary>
    /// Stages the contract stream events that
    /// <see cref="FakeLedgerClient.SubscribeLedgerEffectsAsync{T}"/> (the ledger-effects shape)
    /// replays for <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="T">The Daml template or interface marker the stream is for.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="events"/> stages an <see cref="ContractStreamEvent{T}.Archived"/> event, which the ledger-effects shape never emits.
    /// </exception>
    public FakeLedgerClientBuilder WithLedgerEffects<T>(params ContractStreamEvent<T>[] events)
        where T : ITemplate, IDamlRecord<T>
    {
        ArgumentNullException.ThrowIfNull(events);
        _ledgerEffects[typeof(T)] = StreamShapeContract.LedgerEffects(events, nameof(events));
        return this;
    }

    /// <summary>
    /// Stages the interface-view snapshot entries that
    /// <see cref="FakeLedgerClient.SubscribeActiveAsync{TInterface, TView}"/> replays for
    /// <typeparamref name="TInterface"/>. The sequence must end the way a participant ends a
    /// snapshot: on a single terminal
    /// <see cref="InterfaceAcsSnapshotEntry{TInterface, TView}.Checkpoint"/> or
    /// <see cref="InterfaceAcsSnapshotEntry{TInterface, TView}.StreamError"/>, in last position,
    /// with nothing staged after it. Use
    /// <see cref="WithMalformedActiveInterfaceContracts{TInterface, TView}"/> to stage a snapshot
    /// that breaks that contract on purpose.
    /// </summary>
    /// <typeparam name="TInterface">The Daml interface marker the snapshot is for.</typeparam>
    /// <typeparam name="TView">The interface's view record.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="entries"/> reaches no terminal entry, or stages an entry after one.
    /// </exception>
    public FakeLedgerClientBuilder WithActiveInterfaceContracts<TInterface, TView>(
        params InterfaceAcsSnapshotEntry<TInterface, TView>[] entries)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView>
    {
        ArgumentNullException.ThrowIfNull(entries);
        _activeInterfaceContracts[typeof(TInterface)] =
            AcsSnapshotContract.Terminated<TInterface, TView>(entries, nameof(entries));
        return this;
    }

    /// <summary>
    /// Stages interface-view snapshot entries for <typeparamref name="TInterface"/> <em>without</em>
    /// the terminal-entry check <see cref="WithActiveInterfaceContracts{TInterface, TView}"/>
    /// applies, so <see cref="FakeLedgerClient.SubscribeActiveAsync{TInterface, TView}"/> replays a
    /// snapshot no participant can produce — one that stops short of its terminal entry, or carries
    /// rows after it.
    /// </summary>
    /// <remarks>
    /// This exists for one job: driving a consumer's own truncation or fault handling from the
    /// malformed input it is written to reject. Reach for it only when the broken shape <em>is</em>
    /// the subject of the test — a snapshot staged here proves nothing about behaviour against a
    /// real ledger, because the ledger never emits one.
    /// </remarks>
    /// <typeparam name="TInterface">The Daml interface marker the snapshot is for.</typeparam>
    /// <typeparam name="TView">The interface's view record.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithMalformedActiveInterfaceContracts<TInterface, TView>(
        params InterfaceAcsSnapshotEntry<TInterface, TView>[] entries)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView>
    {
        ArgumentNullException.ThrowIfNull(entries);
        _activeInterfaceContracts[typeof(TInterface)] = entries.ToArray();
        return this;
    }

    /// <summary>
    /// Stages the interface stream events that
    /// <see cref="FakeLedgerClient.SubscribeAsync{TInterface, TView}"/> (the ACS-delta shape)
    /// replays for <typeparamref name="TInterface"/>.
    /// </summary>
    /// <typeparam name="TInterface">The Daml interface marker the stream is for.</typeparam>
    /// <typeparam name="TView">The interface's view record.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="events"/> stages an <see cref="InterfaceStreamEvent{TInterface, TView}.Exercised"/> event, which the ACS-delta shape never emits.
    /// </exception>
    public FakeLedgerClientBuilder WithInterfaceEvents<TInterface, TView>(
        params InterfaceStreamEvent<TInterface, TView>[] events)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView>
    {
        ArgumentNullException.ThrowIfNull(events);
        _interfaceEvents[typeof(TInterface)] = StreamShapeContract.AcsDelta<TInterface, TView>(events, nameof(events));
        return this;
    }

    /// <summary>
    /// Stages the interface stream events that
    /// <see cref="FakeLedgerClient.SubscribeLedgerEffectsAsync{TInterface, TView}"/> (the
    /// ledger-effects shape) replays for <typeparamref name="TInterface"/>.
    /// </summary>
    /// <typeparam name="TInterface">The Daml interface marker the stream is for.</typeparam>
    /// <typeparam name="TView">The interface's view record.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="events"/> stages an <see cref="InterfaceStreamEvent{TInterface, TView}.Archived"/> event, which the ledger-effects shape never emits.
    /// </exception>
    public FakeLedgerClientBuilder WithInterfaceLedgerEffects<TInterface, TView>(
        params InterfaceStreamEvent<TInterface, TView>[] events)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView>
    {
        ArgumentNullException.ThrowIfNull(events);
        _interfaceLedgerEffects[typeof(TInterface)] = StreamShapeContract.LedgerEffects<TInterface, TView>(events, nameof(events));
        return this;
    }

    /// <summary>
    /// Stages the outcome that <see cref="FakeLedgerClient.TryExerciseAsync{TResult}"/> returns
    /// for choice result type <typeparamref name="TResult"/>.
    /// </summary>
    /// <typeparam name="TResult">The choice result type the outcome is for.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithExerciseResult<TResult>(ExerciseOutcome<TResult> outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        _exerciseResults[typeof(TResult)] = outcome;
        return this;
    }

    /// <summary>
    /// Stages the outcome that <see cref="FakeLedgerClient.TryCreateAsync{TTemplate}"/> returns
    /// for template type <typeparamref name="TTemplate"/>.
    /// </summary>
    /// <typeparam name="TTemplate">The template type the create outcome is for.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithCreateResult<TTemplate>(ExerciseOutcome<ContractId<TTemplate>> outcome)
        where TTemplate : ITemplate
    {
        ArgumentNullException.ThrowIfNull(outcome);
        _createResults[typeof(TTemplate)] = outcome;
        return this;
    }

    /// <summary>
    /// Stages the outcome that
    /// <see cref="FakeLedgerClient.TrySubmitAndWaitForTransactionAsync(CommandsSubmission, TimeSpan?, CancellationToken)"/>
    /// (and its <see cref="SubmitterInfo"/>-carrying overload) returns. Staging one outcome answers
    /// every submission with it; staging several answers the first submission with the first, the
    /// second with the second, and so on, and every submission after the last with the last one — a
    /// stale-context rejection followed by a success, say. Staging again replaces the sequence.
    /// </summary>
    /// <param name="outcomes">The outcomes to reply with, in submission order; at least one.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentException"><paramref name="outcomes"/> is empty or holds a null outcome.</exception>
    public FakeLedgerClientBuilder WithSubmissionOutcome(params ExerciseOutcome<TransactionResult>[] outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        if (outcomes.Length == 0 || Array.Exists(outcomes, outcome => outcome is null))
        {
            throw new ArgumentException("Stage at least one outcome, and no null outcome.", nameof(outcomes));
        }

        _submissionOutcomes = [.. outcomes];
        return this;
    }

    /// <summary>
    /// Stages the result that
    /// <see cref="FakeLedgerClient.SubmitAndWaitAsync(CommandsSubmission, TimeSpan?, CancellationToken)"/>
    /// (and its <see cref="SubmitterInfo"/>-carrying overload) returns for every submission, with
    /// its <see cref="SubmitAndWaitResult.CommandId"/> replaced by the command id the submission
    /// carried, as a participant reports it.
    /// </summary>
    /// <param name="result">The result to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithSubmitAndWaitResult(SubmitAndWaitResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        _submitAndWaitResult = result;
        return this;
    }

    /// <summary>
    /// Stages the outcome that
    /// <see cref="FakeLedgerClient.TrySubmitAndWaitForTransactionTreeAsync"/> returns for every
    /// submission.
    /// </summary>
    /// <param name="outcome">The tree-shaped outcome to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithTransactionTree(ExerciseOutcome<TransactionTree> outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        _transactionTreeOutcome = outcome;
        return this;
    }

    /// <summary>
    /// Stages the outcome that <see cref="FakeLedgerClient.TrySubmitAndWaitForReassignmentAsync{T}"/>
    /// returns for projected reassignment type <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="T">The template or interface marker the reassignment is projected as.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithReassignmentResult<T>(ExerciseOutcome<ContractStreamEvent<T>> outcome)
        where T : ITemplate, IDamlRecord<T>
    {
        ArgumentNullException.ThrowIfNull(outcome);
        _reassignmentResults[typeof(T)] = outcome;
        return this;
    }

    /// <summary>
    /// Stages the completion-stream events that <see cref="FakeLedgerClient.CompletionStreamAsync"/>
    /// replays, in order. Staging an empty sequence drains to nothing; leaving completions unstaged
    /// makes <see cref="FakeLedgerClient.CompletionStreamAsync"/> throw.
    /// </summary>
    /// <param name="events">The completion events to replay.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithCompletionEvents(params CompletionStreamEvent[] events)
    {
        ArgumentNullException.ThrowIfNull(events);
        _completionEvents = events.ToArray();
        return this;
    }

    /// <summary>
    /// Stages the synchronizers that
    /// <see cref="FakeLedgerClient.GetConnectedSynchronizersAsync"/> returns.
    /// </summary>
    /// <param name="synchronizers">The connected synchronizers to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithConnectedSynchronizers(params ConnectedSynchronizer[] synchronizers)
    {
        ArgumentNullException.ThrowIfNull(synchronizers);
        _connectedSynchronizers = synchronizers.ToArray();
        return this;
    }

    /// <summary>
    /// Stages the version that <see cref="FakeLedgerClient.GetLedgerApiVersionAsync"/> returns.
    /// </summary>
    /// <param name="version">The Ledger API version string to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithLedgerApiVersion(string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        _ledgerApiVersion = version;
        return this;
    }

    /// <summary>
    /// Stages the transaction that <see cref="FakeLedgerClient.GetUpdateByOffsetAsync"/> returns for
    /// <paramref name="offset"/>. The real transports list only the created and archived contracts the
    /// participant marks as part of the ACS delta, as a submit does; the fake replays the staged
    /// transaction as it is, so stage the lists the real client would report.
    /// </summary>
    /// <param name="offset">The absolute offset the point read looks up.</param>
    /// <param name="transaction">The transaction to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithUpdateByOffset(LedgerOffset offset, TransactionResult transaction)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(offset, LedgerOffset.Begin);
        ArgumentNullException.ThrowIfNull(transaction);
        _updatesByOffset[offset] = transaction;
        return this;
    }

    /// <summary>
    /// Stages the transaction that <see cref="FakeLedgerClient.GetUpdateByIdAsync"/> returns for
    /// <paramref name="updateId"/>. The real transports list only the created and archived contracts the
    /// participant marks as part of the ACS delta, as a submit does; the fake replays the staged
    /// transaction as it is, so stage the lists the real client would report.
    /// </summary>
    /// <param name="updateId">The update id the point read looks up.</param>
    /// <param name="transaction">The transaction to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithUpdateById(string updateId, TransactionResult transaction)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(updateId);
        ArgumentNullException.ThrowIfNull(transaction);
        _updatesById[updateId] = transaction;
        return this;
    }

    /// <summary>
    /// Stages the tree that <see cref="FakeLedgerClient.GetUpdateTreeByOffsetAsync"/> returns for
    /// <paramref name="offset"/>. Staged separately from
    /// <see cref="WithUpdateByOffset(LedgerOffset, TransactionResult)"/>: this fake replays already-projected
    /// values rather than a wire response, and the two point reads return different types, so a staged
    /// <see cref="TransactionResult"/> cannot answer the tree read. On the real transports both reads
    /// ask the participant for the same ledger-effects shape and list the same created and archived
    /// contracts: the ACS-delta view. Stage a <see cref="TransactionResult"/> whose created and archived
    /// lists are that view, since the fake replays it without filtering.
    /// </summary>
    /// <param name="offset">The absolute offset the tree point read looks up.</param>
    /// <param name="tree">The transaction tree to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithUpdateTreeByOffset(LedgerOffset offset, TransactionTree tree)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(offset, LedgerOffset.Begin);
        ArgumentNullException.ThrowIfNull(tree);
        _updateTreesByOffset[offset] = tree;
        return this;
    }

    /// <summary>
    /// Stages the answer that <see cref="FakeLedgerClient.EstimateTrafficCostAsync"/> returns for
    /// every submission. Staging <see langword="null"/> replays a participant that served no
    /// estimation — the distinct case from a present estimation reporting zero — while leaving the
    /// estimate unstaged makes <see cref="FakeLedgerClient.EstimateTrafficCostAsync"/> throw.
    /// </summary>
    /// <param name="estimate">The estimate to reply with, or <see langword="null"/> for none.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithTrafficCostEstimate(TrafficCostEstimate? estimate)
    {
        _trafficCostEstimate = new StagedTrafficCostEstimate(estimate);
        return this;
    }

    /// <summary>
    /// Stages the submission <see cref="FakeLedgerClient.PrepareSubmissionAsync"/> returns for every
    /// call. Leaving it unstaged makes that member throw.
    /// </summary>
    /// <param name="prepared">The prepared submission to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithPreparedSubmission(PreparedSubmission prepared)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        _preparedSubmission = prepared;
        return this;
    }

    /// <summary>
    /// Stages the result <see cref="FakeLedgerClient.ExecuteSubmissionAndWaitAsync"/> returns. Each
    /// such call is a committed write and advances the ledger end by one offset. Leaving it unstaged
    /// makes that member throw.
    /// </summary>
    /// <param name="executed">The execution result to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithExecutedSubmission(ExecutedSubmission executed)
    {
        ArgumentNullException.ThrowIfNull(executed);
        _executedSubmission = executed;
        return this;
    }

    /// <summary>
    /// Stages the transaction <see cref="FakeLedgerClient.ExecuteSubmissionAndWaitForTransactionAsync"/>
    /// returns. Each such call is a committed write and advances the ledger end by one offset.
    /// Leaving it unstaged makes that member throw.
    /// </summary>
    /// <param name="transaction">The transaction to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithExecutedTransaction(TransactionResult transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        _executedTransaction = transaction;
        return this;
    }

    /// <summary>
    /// Stages the answer <see cref="FakeLedgerClient.GetPreferredPackagesAsync"/> returns for every
    /// request. Leaving it unstaged makes that member throw.
    /// </summary>
    /// <param name="preferred">The preferred packages to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithPreferredPackages(PreferredPackages preferred)
    {
        ArgumentNullException.ThrowIfNull(preferred);
        _preferredPackages = preferred;
        return this;
    }

    /// <summary>
    /// Stages the failure every <em>throwing</em> member of the built <see cref="FakeLedgerClient"/>
    /// raises from its returned task, as the very instance staged, so a test can drive its handling of a
    /// failed call the way a real transport fails, without a participant. The throwing members are the
    /// ones that return a result or a command id directly: the ledger-end, synchronizer and version
    /// reads, <c>SubmitAndWaitAsync</c>, <c>SubmitAsync</c>, <c>SubmitReassignmentAsync</c>, the point
    /// and typed reads, <c>GetDisclosureAsync</c>, <c>EstimateTrafficCostAsync</c> and the
    /// interactive-submission members.
    /// </summary>
    /// <remarks>
    /// By default this covers the throwing members only. The <c>Try*</c> members keep returning the
    /// <see cref="ExerciseOutcome{T}"/> staged for them and the streams keep yielding their staged
    /// events, because a real transport does not throw from those either; pass
    /// <c>alsoFromTryMembers: true</c> to make the <c>Try*</c> members raise the failure as well.
    /// A null argument still throws synchronously ahead of the staged failure, and a member with
    /// neither an answer nor a failure staged still throws its <see cref="NotSupportedException"/>.
    /// The fake raises the instance exactly as staged and does not derive its
    /// <see cref="LedgerOperationException.CommitState"/> from the member called, so stage a failure whose
    /// commit state suits the members under test: under the failure contract a failed read reports
    /// <see cref="CommitState.NotCommitted"/>, so stage it accordingly. To stage a failure that carries
    /// both a <see cref="LedgerOperationException.Status"/> and an explicit
    /// <see cref="LedgerOperationException.CommitState"/> — a read that got no answer, say — build it with
    /// the <see cref="LedgerOperationException"/> constructor that takes a <see cref="TransportStatus"/>
    /// followed by a <see cref="CommitState"/>.
    /// </remarks>
    /// <param name="failure">The exception every throwing member raises.</param>
    /// <param name="alsoFromTryMembers">
    /// <see langword="true"/> to raise <paramref name="failure"/> from the <c>Try*</c> members too, so a
    /// test can pin how an exception such as <see cref="OperationCanceledException"/> propagates out of
    /// a <c>Try*</c> call: <c>TryCreateAsync</c>, <c>TryExerciseAsync</c>, both
    /// <c>TrySubmitAndWaitForTransactionAsync</c> overloads, <c>TrySubmitAndWaitForTransactionTreeAsync</c>
    /// and <c>TrySubmitAndWaitForReassignmentAsync</c>. Each records its submission first and then raises
    /// the failure without advancing the ledger end. The default, <see langword="false"/>, leaves them
    /// returning their staged outcome.
    /// </param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithThrowingCallFailure(Exception failure, bool alsoFromTryMembers = false)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return WithThrowingCallFailure(_ => failure, alsoFromTryMembers);
    }

    /// <summary>
    /// Stages a delegate the built <see cref="FakeLedgerClient"/> asks, on every call of a throwing
    /// member, whether that call fails, so a test can fail one call and let the others answer: the
    /// second call of a member, say, or a read of one contract id.
    /// </summary>
    /// <remarks>
    /// The members covered, the handling of <c>Try*</c> members and streams, and the way the failure is
    /// raised are those of <see cref="WithThrowingCallFailure(Exception, bool)"/>. The delegate runs after
    /// the member has validated its arguments and recorded its submission, once per call, and may run
    /// concurrently when the client is called concurrently. A later call of either overload replaces
    /// what an earlier one staged.
    /// </remarks>
    /// <param name="failureFor">
    /// Receives the <see cref="FakeCall"/> describing the call. The exception it returns is raised from
    /// the member's task; <see langword="null"/> lets the call answer from what the builder staged.
    /// </param>
    /// <param name="alsoFromTryMembers">
    /// <see langword="true"/> to ask <paramref name="failureFor"/> about calls of the <c>Try*</c> members
    /// too. The default, <see langword="false"/>, leaves them returning their staged outcome without
    /// asking.
    /// </param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithThrowingCallFailure(
        Func<FakeCall, Exception?> failureFor, bool alsoFromTryMembers = false)
    {
        ArgumentNullException.ThrowIfNull(failureFor);
        _throwingCallFailure = failureFor;
        _throwingCallFailureAlsoFromTryMembers = alsoFromTryMembers;
        return this;
    }

    /// <summary>Builds a <see cref="FakeLedgerClient"/> from the currently staged behaviour.</summary>
    /// <returns>
    /// A fake whose behaviour is a snapshot of this builder; later mutation of the builder does
    /// not affect an already-built client.
    /// </returns>
    public FakeLedgerClient Build() => new(
        new Dictionary<Type, object>(_activeContracts),
        new Dictionary<Type, object>(_contractEvents),
        new Dictionary<Type, object>(_ledgerEffects),
        new Dictionary<Type, object>(_exerciseResults),
        new Dictionary<Type, object>(_createResults),
        _submissionOutcomes,
        _submitAndWaitResult,
        _ledgerEnd,
        new FakeCantonSurface(
            new Dictionary<Type, object>(_reassignmentResults),
            _transactionTreeOutcome,
            _completionEvents,
            _connectedSynchronizers,
            _ledgerApiVersion,
            _trafficCostEstimate,
            new Dictionary<LedgerOffset, TransactionResult>(_updatesByOffset),
            new Dictionary<string, TransactionResult>(_updatesById),
            new Dictionary<LedgerOffset, TransactionTree>(_updateTreesByOffset)),
        new FakeInteractiveSurface(
            _preparedSubmission,
            _executedSubmission,
            _executedTransaction,
            _preferredPackages),
        new FakeInterfaceStreams(
            new Dictionary<Type, object>(_activeInterfaceContracts),
            new Dictionary<Type, object>(_interfaceEvents),
            new Dictionary<Type, object>(_interfaceLedgerEffects)))
    {
        TypedReads = SnapshotTypedReads(),
        CallFailures = new FakeCallFailures(_throwingCallFailure),
        TimeProvider = _timeProvider,
        ThrowingCallFailureAlsoFromTryMembers = _throwingCallFailureAlsoFromTryMembers,
    };
}
