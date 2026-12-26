// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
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
/// An in-memory <see cref="ICantonLedgerClient"/> test double — the full Canton participant
/// surface, so it also satisfies the neutral <see cref="ILedgerClient"/> — that replays canned
/// stream reads, command outcomes, and completion events staged through the fluent
/// <see cref="FakeLedgerClientBuilder"/>. It lets business logic that talks to the ledger
/// client be unit-tested without a live participant and without a mocking framework.
/// </summary>
/// <remarks>
/// The fake replays events; it is not a semantic ledger simulator (no contract-key
/// uniqueness or consuming-choice archival). Its one piece of ledger arithmetic is the ledger
/// end: it starts at the offset staged through <see cref="FakeLedgerClientBuilder.WithLedgerEnd"/>
/// and advances by one offset per committed write, so a caller can read a bounded
/// <c>(fromOffset, toOffset]</c> window around a write. Staged event offsets are left exactly as
/// the builder was given them. Any member or Daml type that was not staged throws a descriptive
/// <see cref="NotSupportedException"/> naming the missing setup, so a test never silently
/// exercises unconfigured behaviour. To test a read of a contract the ledger does not have, stage
/// the not-found failure a participant reports through
/// <see cref="FakeLedgerClientBuilder.WithThrowingCallFailure(Func{FakeCall, Exception}, bool)"/>, which
/// can fail the call for that one contract id, rather than relying on the
/// <see cref="NotSupportedException"/> of an unstaged read. Construct instances through
/// <see cref="Create"/>.
/// </remarks>
public sealed partial class FakeLedgerClient : ICantonLedgerClient, IUnboundedStreamingCapability
{
    private readonly IReadOnlyDictionary<Type, object> _activeContracts;
    private readonly IReadOnlyDictionary<Type, object> _contractEvents;
    private readonly IReadOnlyDictionary<Type, object> _ledgerEffects;
    private readonly IReadOnlyDictionary<Type, object> _exerciseResults;
    private readonly IReadOnlyDictionary<Type, object> _createResults;
    private readonly IReadOnlyList<ExerciseOutcome<TransactionResult>> _submissionOutcomes;
    private readonly SubmitAndWaitResult? _submitAndWaitResult;
    private readonly LedgerOffset? _ledgerEnd;
    private readonly FakeCantonSurface _canton;
    private readonly FakeInteractiveSurface _interactive;
    private readonly FakeInterfaceStreams _interfaces;
    private readonly ConcurrentQueue<CommandId> _submittedCommandIds = new();
    private readonly ConcurrentQueue<RecordedSubmission> _submissions = new();
    private readonly ConcurrentQueue<RecordedTrafficCostEstimate> _trafficCostEstimates = new();
    private long _committedWrites;
    private long _answeredSubmissions;

    internal FakeCallFailures CallFailures { get; init; } = new(null);

    internal bool ThrowingCallFailureAlsoFromTryMembers { get; init; }

    /// <inheritdoc />
    /// <remarks>
    /// <see cref="TimeProvider.System"/> unless the builder was given one through
    /// <see cref="FakeLedgerClientBuilder.WithTimeProvider"/>.
    /// </remarks>
    public TimeProvider TimeProvider { get; internal init; } = TimeProvider.System;

    internal FakeLedgerClient(
        IReadOnlyDictionary<Type, object> activeContracts,
        IReadOnlyDictionary<Type, object> contractEvents,
        IReadOnlyDictionary<Type, object> ledgerEffects,
        IReadOnlyDictionary<Type, object> exerciseResults,
        IReadOnlyDictionary<Type, object> createResults,
        IReadOnlyList<ExerciseOutcome<TransactionResult>> submissionOutcomes,
        SubmitAndWaitResult? submitAndWaitResult,
        LedgerOffset? ledgerEnd,
        FakeCantonSurface canton,
        FakeInteractiveSurface interactive,
        FakeInterfaceStreams interfaces)
    {
        _activeContracts = activeContracts;
        _contractEvents = contractEvents;
        _ledgerEffects = ledgerEffects;
        _exerciseResults = exerciseResults;
        _createResults = createResults;
        _submissionOutcomes = submissionOutcomes;
        _submitAndWaitResult = submitAndWaitResult;
        _ledgerEnd = ledgerEnd;
        _canton = canton;
        _interactive = interactive;
        _interfaces = interfaces;
    }

    /// <summary>
    /// The command ids every command or reassignment write carried, in submission order — the caller's own
    /// when it supplied one, otherwise the id the fake minted in its place, which is exactly what a
    /// real transport sends the participant. Lets a test assert that a caller-supplied id reaches
    /// the wire unchanged and that an omitted one is replaced rather than dropped. The interactive
    /// executes take a signed submission rather than a command id and are not listed.
    /// </summary>
    public IReadOnlyList<CommandId> SubmittedCommandIds => [.. _submittedCommandIds];

    /// <summary>
    /// The command id the most recent command or reassignment write carried, or
    /// <see langword="null"/> before any such write.
    /// </summary>
    public CommandId? LastSubmittedCommandId => SubmittedCommandIds is [.., var last] ? last : null;

    /// <summary>
    /// Every write the client was handed, one entry per call, in the order the calls were made, so
    /// a test can assert both what each write carried and the sequence of writes. Select one kind
    /// with <c>OfType&lt;RecordedSubmission.Commands&gt;()</c>,
    /// <c>OfType&lt;RecordedSubmission.Reassignment&gt;()</c> or
    /// <c>OfType&lt;RecordedSubmission.Execution&gt;()</c>.
    /// </summary>
    /// <remarks>
    /// Covers <see cref="TryCreateAsync{TTemplate}"/>, <see cref="TryExerciseAsync{TResult}"/>, both
    /// <c>SubmitAndWaitAsync</c> and <c>TrySubmitAndWaitForTransactionAsync</c> overloads,
    /// <see cref="SubmitAsync"/>, <see cref="TrySubmitAndWaitForTransactionTreeAsync"/>,
    /// <see cref="SubmitReassignmentAsync"/>, <see cref="TrySubmitAndWaitForReassignmentAsync{T}"/> and
    /// the three interactive executes (<see cref="ExecuteSubmissionAsync"/>,
    /// <see cref="ExecuteSubmissionAndWaitAsync"/> and
    /// <see cref="ExecuteSubmissionAndWaitForTransactionAsync"/>), the last recorded without its
    /// <c>submitter</c>, which only shapes the transaction it returns.
    /// <see cref="EstimateTrafficCostAsync"/> takes a submission but submits nothing, so it is not
    /// recorded here; see <see cref="TrafficCostEstimates"/>. Each entry carries the per-call
    /// <c>timeout</c> the caller passed.
    /// </remarks>
    public IReadOnlyList<RecordedSubmission> Submissions => [.. _submissions];

    /// <summary>
    /// Every <see cref="EstimateTrafficCostAsync"/> call the client was handed, in call order, each with
    /// the submission as passed and the per-call <c>timeout</c>, so a test can assert what its code asked
    /// the participant to price. A call is recorded whether or not an estimate was staged, and a call
    /// that fails its null check is not.
    /// </summary>
    public IReadOnlyList<RecordedTrafficCostEstimate> TrafficCostEstimates => [.. _trafficCostEstimates];

    /// <summary>Starts a new fluent builder for a <see cref="FakeLedgerClient"/>.</summary>
    /// <returns>An empty builder; stage behaviour on it, then call <see cref="FakeLedgerClientBuilder.Build"/>.</returns>
    public static FakeLedgerClientBuilder Create() => new();

    /// <inheritdoc />
    /// <remarks>
    /// Replays the staged rows as staged: a row's <c>Disclosure</c> is whatever the test set on
    /// it, whatever <paramref name="includeDisclosure"/> says.
    /// </remarks>
    public IAsyncEnumerable<AcsSnapshotEntry<T>> SubscribeActiveAsync<T>(
        SubmitterInfo submitter,
        LedgerOffset? activeAtOffset = null,
        bool includeDisclosure = false,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T> =>
        Replay(
            ActiveAt(
                Staged<IReadOnlyList<AcsSnapshotEntry<T>>>(
                    _activeContracts, typeof(T), "active-contract snapshot", $"WithActiveContracts<{typeof(T).Name}>"),
                activeAtOffset),
            cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// Always <see langword="true"/>: a staged stream is replayed to its end whatever
    /// <c>toOffset</c> says, so <c>toOffset: null</c> never throws here. The probe reports the
    /// capability a consumer can rely on, not the endlessness of a real participant tail.
    /// </remarks>
    public bool SupportsUnboundedStreaming => true;

    /// <inheritdoc />
    public IAsyncEnumerable<ContractStreamEvent<T>> SubscribeAsync<T>(
        SubmitterInfo submitter,
        LedgerOffset? fromOffset = null,
        LedgerOffset? toOffset = null,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T> =>
        Replay(
            Within(
                Staged<IReadOnlyList<ContractStreamEvent<T>>>(
                    _contractEvents, typeof(T), "contract stream", $"WithContractEvents<{typeof(T).Name}>"),
                fromOffset,
                toOffset),
            cancellationToken);

    /// <inheritdoc />
    public IAsyncEnumerable<ContractStreamEvent<T>> SubscribeLedgerEffectsAsync<T>(
        SubmitterInfo submitter,
        LedgerOffset? fromOffset = null,
        LedgerOffset? toOffset = null,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T> =>
        Replay(
            Within(
                Staged<IReadOnlyList<ContractStreamEvent<T>>>(
                    _ledgerEffects, typeof(T), "ledger-effects stream", $"WithLedgerEffects<{typeof(T).Name}>"),
                fromOffset,
                toOffset),
            cancellationToken);

    /// <inheritdoc />
    public Task<ExerciseOutcome<TResult>> TryExerciseAsync<TResult>(
        ExerciseCommand command,
        SubmitterInfo submitter,
        string? workflowId = null,
        CommandId? commandId = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(command);
        var effectiveCommandId = RecordSingleCommandSubmission(
            command, submitter, workflowId ?? $"exercise-{command.Choice.Value.ToLowerInvariant()}", commandId, timeout);
        return AnsweringTry(nameof(TryExerciseAsync), [command, submitter, workflowId, commandId, timeout], () =>
            Staged<ExerciseOutcome<TResult>>(
                _exerciseResults, typeof(TResult), "exercise outcome", $"WithExerciseResult<{typeof(TResult).Name}>")
                .WithCommandId(effectiveCommandId.Value)
                .WithOperation(LedgerOperation.Of(command)));
    }

    /// <inheritdoc />
    public Task<ExerciseOutcome<ContractId<TTemplate>>> TryCreateAsync<TTemplate>(
        TTemplate payload,
        SubmitterInfo submitter,
        string? workflowId = null,
        CommandId? commandId = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        where TTemplate : ITemplate
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(payload);
        var effectiveCommandId = RecordSingleCommandSubmission(
            CreateCommand.For(payload),
            submitter,
            workflowId ?? $"create-{typeof(TTemplate).Name.ToLowerInvariant()}",
            commandId,
            timeout);
        return AnsweringTry(nameof(TryCreateAsync), [payload, submitter, workflowId, commandId, timeout], () =>
            Staged<ExerciseOutcome<ContractId<TTemplate>>>(
                _createResults, typeof(TTemplate), "create outcome", $"WithCreateResult<{typeof(TTemplate).Name}>")
                .WithCommandId(effectiveCommandId.Value)
                .WithOperation(LedgerOperation.Creating(TTemplate.TemplateId)));
    }

    /// <inheritdoc />
    public Task<SubmitAndWaitResult> SubmitAndWaitAsync(
        CommandsSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(submission);
        return SubmittingAndWaiting(submission, timeout, [submission, timeout]);
    }

    /// <inheritdoc />
    public Task<SubmitAndWaitResult> SubmitAndWaitAsync(
        CommandsSubmission submission,
        SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(submission);
        return SubmittingAndWaiting(submission.WithSubmitter(submitter), timeout, [submission, submitter, timeout]);
    }

    /// <inheritdoc />
    public Task<ExerciseOutcome<TransactionResult>> TrySubmitAndWaitForTransactionAsync(
        CommandsSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(submission);
        return SubmittingAndWaitingForTransaction(submission, timeout, [submission, timeout]);
    }

    /// <inheritdoc />
    public Task<ExerciseOutcome<TransactionResult>> TrySubmitAndWaitForTransactionAsync(
        CommandsSubmission submission,
        SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(submission);
        return SubmittingAndWaitingForTransaction(
            submission.WithSubmitter(submitter), timeout, [submission, submitter, timeout]);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Returns the staged seed advanced by one offset for every outcome-returning write
    /// (<see cref="TryCreateAsync{TTemplate}"/>, <see cref="TryExerciseAsync{TResult}"/>,
    /// <see cref="TrySubmitAndWaitForTransactionAsync(CommandsSubmission, TimeSpan?, CancellationToken)"/>,
    /// <see cref="TrySubmitAndWaitForTransactionTreeAsync"/>,
    /// <see cref="TrySubmitAndWaitForReassignmentAsync{T}"/>) that committed since this client was
    /// built, and for every <see cref="SubmitAndWaitAsync(CommandsSubmission, TimeSpan?, CancellationToken)"/>
    /// that returned its staged result, so two reads either side of a committed write bracket that
    /// write. The fire-and-forget <see cref="SubmitAsync"/> and <see cref="SubmitReassignmentAsync"/> report no outcome and so
    /// never advance it.
    /// </remarks>
    public Task<LedgerOffset> GetLedgerEndAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        return Answering(nameof(GetLedgerEndAsync), [timeout], () => _ledgerEnd is { } seeded
            ? LedgerOffset.At(seeded.Value + Interlocked.Read(ref _committedWrites))
            : throw new NotSupportedException(
                $"FakeLedgerClient has no ledger end staged for '{nameof(GetLedgerEndAsync)}'. Stage one with " +
                "FakeLedgerClient.Create().WithLedgerEnd(...).Build() before exercising this path."));
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Task<SubmitAndWaitResult> SubmittingAndWaiting(
        CommandsSubmission submission, TimeSpan? timeout, object?[] arguments)
    {
        var sent = Recorded(submission, timeout);
        return Answering(nameof(SubmitAndWaitAsync), arguments, () =>
        {
            var staged = _submitAndWaitResult ?? throw StagingMissing(
                "submit-and-wait result", nameof(SubmitAndWaitAsync), "WithSubmitAndWaitResult");
            Interlocked.Increment(ref _committedWrites);
            return staged with { CommandId = sent.CommandId!.Value };
        });
    }

    private Task<ExerciseOutcome<TransactionResult>> SubmittingAndWaitingForTransaction(
        CommandsSubmission submission, TimeSpan? timeout, object?[] arguments)
    {
        var sent = Recorded(submission, timeout);
        return AnsweringTry(nameof(TrySubmitAndWaitForTransactionAsync), arguments, () =>
        {
            var staged = NextSubmissionOutcome();
            return RecordingRequestedInterfaces(staged, submission).WithCommandId(SentCommandId(sent.CommandId));
        });
    }

    private Task<T> Answering<T>(string member, object?[] arguments, Func<T> answer) =>
        CallFailures.For(member, arguments) is { } failure ? Task.FromException<T>(failure) : Task.FromResult(answer());

    private Task<ExerciseOutcome<T>> AnsweringTry<T>(
        string member, object?[] arguments, Func<ExerciseOutcome<T>> answer) =>
        ThrowingCallFailureAlsoFromTryMembers && CallFailures.For(member, arguments) is { } failure
            ? Task.FromException<ExerciseOutcome<T>>(failure)
            : Task.FromResult(AdvancingLedgerEndOnCommit(answer()));

    private ExerciseOutcome<TransactionResult> NextSubmissionOutcome()
    {
        if (_submissionOutcomes.Count == 0)
        {
            throw StagingMissing(
                "submission outcome", nameof(TrySubmitAndWaitForTransactionAsync), "WithSubmissionOutcome");
        }

        var position = Interlocked.Increment(ref _answeredSubmissions) - 1;
        return _submissionOutcomes[(int)Math.Min(position, _submissionOutcomes.Count - 1)];
    }

    private CommandId RecordSubmittedCommandId(CommandId? commandId)
    {
        var effective = commandId ?? MintedCommandId();
        _submittedCommandIds.Enqueue(effective);
        return effective;
    }

    private CommandId RecordSingleCommandSubmission(
        ICommand command, SubmitterInfo submitter, string workflowId, CommandId? commandId, TimeSpan? timeout)
    {
        var effective = RecordSubmittedCommandId(commandId);
        _submissions.Enqueue(new RecordedSubmission.Commands(CommandsSubmission.Single(command)
            .WithSubmitter(submitter)
            .WithCommandId(effective)
            .WithWorkflowId(new WorkflowId(workflowId)), timeout));
        return effective;
    }

    private CommandsSubmission Recorded(CommandsSubmission submission, TimeSpan? timeout)
    {
        var sent = submission.WithCommandId(RecordSubmittedCommandId(submission.CommandId));
        _submissions.Enqueue(new RecordedSubmission.Commands(sent, timeout));
        return sent;
    }

    private ReassignmentSubmission RecordedReassignment(ReassignmentSubmission submission, TimeSpan? timeout)
    {
        var sent = submission.WithCommandId(RecordSubmittedCommandId(submission.CommandId));
        _submissions.Enqueue(new RecordedSubmission.Reassignment(sent, timeout));
        return sent;
    }

    private static string SentCommandId(CommandId? commandId) => (commandId ?? MintedCommandId()).Value;

    private static CommandId MintedCommandId() => IdMinting.MintCommandId();

    private static ExerciseOutcome<TransactionResult> RecordingRequestedInterfaces(
        ExerciseOutcome<TransactionResult> staged, CommandsSubmission submission) =>
        staged is ExerciseOutcome<TransactionResult>.One one && submission.InterfaceViewRequests.Count > 0
            ? new ExerciseOutcome<TransactionResult>.One(
                one.Result.WithRequestedInterfaces(submission.InterfaceViewRequests))
            : staged;

    private ExerciseOutcome<T> AdvancingLedgerEndOnCommit<T>(ExerciseOutcome<T> outcome)
    {
        if (outcome is not (ExerciseOutcome<T>.DamlError or ExerciseOutcome<T>.InfraError))
        {
            Interlocked.Increment(ref _committedWrites);
        }

        return outcome;
    }

    private static TStaged Staged<TStaged>(
        IReadOnlyDictionary<Type, object> registry,
        Type key,
        string what,
        string builderCall)
    {
        if (registry.TryGetValue(key, out var staged))
        {
            return (TStaged)staged;
        }

        throw new NotSupportedException(
            $"FakeLedgerClient has no {what} staged for Daml type '{key.Name}'. Stage one with " +
            $"FakeLedgerClient.Create().{builderCall}(...).Build() before exercising this path.");
    }

    private static async IAsyncEnumerable<TItem> Replay<TItem>(
        IReadOnlyList<TItem> items,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return item;
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    private static IReadOnlyList<AcsSnapshotEntry<T>> ActiveAt<T>(
        IReadOnlyList<AcsSnapshotEntry<T>> entries,
        LedgerOffset? activeAtOffset)
        where T : ITemplate, IDamlRecord<T> =>
        activeAtOffset is not { } snapshotOffset
            ? entries
            : entries.Where(entry => OffsetOf(entry) is not { } created || created.Value <= snapshotOffset.Value).ToArray();

    private static IReadOnlyList<ContractStreamEvent<T>> Within<T>(
        IReadOnlyList<ContractStreamEvent<T>> events,
        LedgerOffset? fromOffset,
        LedgerOffset? toOffset)
        where T : ITemplate, IDamlRecord<T> =>
        fromOffset is null && toOffset is null
            ? events
            : events.Where(streamEvent => IsWithin(OffsetOf(streamEvent), fromOffset, toOffset)).ToArray();

    private static bool IsWithin(LedgerOffset? offset, LedgerOffset? fromOffset, LedgerOffset? toOffset)
    {
        if (offset is not { } at)
        {
            return true;
        }

        return (fromOffset is not { } beginExclusive || at.Value > beginExclusive.Value)
            && (toOffset is not { } endInclusive || at.Value <= endInclusive.Value);
    }

    private static IReadOnlyList<CompletionStreamEvent> After(
        IReadOnlyList<CompletionStreamEvent> events,
        LedgerOffset beginExclusiveOffset) =>
        events.Where(streamEvent => OffsetOf(streamEvent) is not { } at || at.Value > beginExclusiveOffset.Value).ToArray();

    private static LedgerOffset? OffsetOf(CompletionStreamEvent streamEvent) => streamEvent switch
    {
        CompletionStreamEvent.CommandAccepted accepted => accepted.Completion.Offset,
        CompletionStreamEvent.CommandRejected rejected => rejected.Completion.Offset,
        CompletionStreamEvent.Checkpoint checkpoint => checkpoint.Offset,
        _ => null,
    };

    private static LedgerOffset? OffsetOf<T>(AcsSnapshotEntry<T> entry)
        where T : ITemplate, IDamlRecord<T> => entry switch
    {
        AcsSnapshotEntry<T>.Created created => created.Offset,
        AcsSnapshotEntry<T>.Unclassified unclassified => unclassified.Offset,
        _ => null,
    };

    private static LedgerOffset? OffsetOf<T>(ContractStreamEvent<T> streamEvent)
        where T : ITemplate, IDamlRecord<T> => streamEvent switch
    {
        ContractStreamEvent<T>.Created created => created.Offset,
        ContractStreamEvent<T>.Archived archived => archived.Offset,
        ContractStreamEvent<T>.Exercised exercised => exercised.Offset,
        ContractStreamEvent<T>.Assigned assigned => assigned.Offset,
        ContractStreamEvent<T>.Unassigned unassigned => unassigned.Offset,
        ContractStreamEvent<T>.Unclassified unclassified => unclassified.Offset,
        ContractStreamEvent<T>.Checkpoint checkpoint => checkpoint.Offset,
        _ => null,
    };
}
