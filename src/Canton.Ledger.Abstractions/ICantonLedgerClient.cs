// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Ledger.Abstractions;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Daml.Runtime.Streams;
using RuntimeCommands = Daml.Runtime.Commands;

namespace Canton.Ledger.Abstractions;

/// <summary>
/// The Canton participant client surface: everything on <see cref="ILedgerClient"/>
/// plus the operations that are specific to a Canton node and absent from the upstream
/// abstraction — fire-and-forget submission, the command completion stream,
/// connected-synchronizer and Ledger API version discovery, offset/id point reads,
/// tree-shaped submission, and traffic-cost estimation.
/// This is the type registered in dependency injection, alongside <see cref="ILedgerClient"/> and the
/// narrower reader, writer and streamer service types, all served by one adapter registration — under
/// a singleton transport they resolve to the same instance, under a transient one to an adapter each.
/// So consumers of the flagship fire path reach these operations through the injected abstraction
/// without downcasting to the concrete <c>LedgerClient</c> — keeping the client mockable and decoratable.
/// </summary>
/// <remarks>
/// <para>
/// <b>Failure contract.</b> One contract covers every call on this interface and the narrower reader,
/// writer and streamer interfaces it inherits, on the gRPC and the JSON Ledger API transport alike, so
/// a caller handles a dead or failing ledger the same way on either.
/// </para>
/// <list type="bullet">
/// <item>
/// <description>
/// <b>Throwing calls</b> raise <see cref="LedgerOperationException"/> for every failure that comes from
/// the participant or the wire: no connection, no answer within the deadline, a rejection, or a response
/// body that cannot be decoded. The exception carries the transport-native
/// <see cref="LedgerOperationException.Status"/>; the
/// <see cref="LedgerOperationException.Category"/>, <see cref="LedgerOperationException.ErrorId"/> and
/// <see cref="LedgerOperationException.Metadata"/> the participant sent, when it sent them; the
/// <see cref="LedgerOperationException.CommitState"/> its kind of call decides; and the transport's own
/// exception as <see cref="Exception.InnerException"/>.
/// </description>
/// </item>
/// <item>
/// <description>
/// <b>Status is transport-native.</b> A dead address is <see cref="TransportStatus.Grpc"/> with
/// <c>Unavailable</c> on gRPC and <see cref="TransportStatus.NoResponse"/> on JSON; a deadline overrun is
/// <see cref="TransportStatus.Grpc"/> with <c>DeadlineExceeded</c> on gRPC and
/// <see cref="TransportStatus.NoResponse"/> on JSON; a participant that answered over HTTP is
/// <see cref="TransportStatus.Http"/>; a body that cannot be decoded is
/// <see cref="TransportStatus.UndecodableBody"/> on both. <see cref="TransportStatus.NoResponse"/> is
/// reported by gRPC only for a call that was never sent because the token could not be acquired
/// (<see cref="CommitState.NotCommitted"/>, see below). A caller that must behave the same on both
/// transports branches on <see cref="LedgerOperationException.Category"/> and <see cref="LedgerOperationException.CommitState"/>,
/// not on the status arm.
/// </description>
/// </item>
/// <item>
/// <description>
/// <b>Commit state follows the kind of call.</b> A read, a prepare and a snapshot commit nothing, so
/// their failures are always <see cref="CommitState.NotCommitted"/>. A submission that only waits for
/// acceptance (<see cref="SubmitAsync"/>, <see cref="SubmitReassignmentAsync"/>,
/// <see cref="ExecuteSubmissionAsync"/>) and a submission that waits for its effect
/// (<c>SubmitAndWaitAsync</c>, the <c>ExecuteSubmissionAndWait*</c> calls) report
/// <see cref="CommitState.Unknown"/> when no answer arrived, and take the state from the error when the
/// participant answered with one: <see cref="CommitState.NotCommitted"/> for a structured rejection,
/// <see cref="CommitState.Unknown"/> for a <see cref="LedgerOperationException.Category"/> of
/// <c>DeadlineExceededRequestStateUnknown</c> or <c>Unknown</c>, with two error ids taking precedence over the
/// category: <c>DUPLICATE_COMMAND</c> is <see cref="CommitState.Committed"/> because the ledger already accepted
/// a command with that command id (<see cref="CommitState.Unknown"/> when its <c>accepted</c> metadata is
/// <c>"false"</c>), and <c>SUBMISSION_ALREADY_IN_FLIGHT</c> is <see cref="CommitState.Unknown"/>, and
/// <see cref="CommitState.Unknown"/> for a failure that names no structured error. They differ only on a
/// 2xx answer whose body cannot be read: an acceptance-only call stays
/// <see cref="CommitState.Unknown"/>, a call that waits for its effect is
/// <see cref="CommitState.Committed"/>.
/// </description>
/// </item>
/// <item>
/// <description>
/// <b>Try calls do not throw those failures.</b> The <c>Try*</c> members return an
/// <see cref="ExerciseOutcome{T}"/>: <see cref="ExerciseOutcome{T}.DamlError"/> for a rejection,
/// <see cref="ExerciseOutcome{T}.InfraError"/> for a missing answer or a deadline overrun, and
/// <see cref="ExerciseOutcome{T}.CommittedUndecodable"/> when the command committed but the transaction
/// cannot be decoded — do not resubmit that one.
/// </description>
/// </item>
/// <item>
/// <description>
/// <b>Streams end with a value.</b> A failure after the stream opened, or while opening it, is the stream's
/// last entry, a terminal error entry such as <see cref="CompletionStreamEvent.StreamError"/>, and the
/// enumeration then completes. The one exception is the active-contract-set snapshot reads that resolve the
/// ledger end first (a snapshot with no offset): a failure there is a
/// <see cref="LedgerOperationException"/> with <see cref="CommitState.NotCommitted"/> raised when the
/// enumeration starts, not when the call returns.
/// </description>
/// </item>
/// <item>
/// <description>
/// <b>Caller cancellation is not a failure of the ledger.</b> Cancelling the
/// <see cref="CancellationToken"/> raises <see cref="OperationCanceledException"/> (or a subtype such as
/// <see cref="TaskCanceledException"/>) from throwing calls and Try calls alike, and ends a stream with the
/// same exception rather than a terminal error entry.
/// </description>
/// </item>
/// <item>
/// <description>
/// <b>Caller errors are outside the contract.</b> A null or malformed argument throws its usual
/// <see cref="ArgumentException"/> type synchronously at the call, before anything is sent, and never
/// becomes a <see cref="LedgerOperationException"/>.
/// </description>
/// </item>
/// <item>
/// <description>
/// <b>A token that cannot be acquired means nothing was sent.</b> On both transports, a configured token
/// provider that throws, returns a blank token, or (on the JSON Ledger API) outlasts the call's timeout
/// before any attempt of the call went out is reported as <see cref="TransportStatus.NoResponse"/> with
/// <see cref="CommitState.NotCommitted"/>, whatever the call's kind: a <see cref="LedgerOperationException"/>
/// from a throwing call, an <see cref="ExerciseOutcome{T}.InfraError"/> from a <c>Try*</c> call, a terminal
/// error entry on a stream. Each carries a <see cref="TokenAcquisitionException"/>, whose
/// <see cref="Exception.InnerException"/> is what the provider raised. A token that cannot be fetched for a
/// retry after an earlier attempt went out and failed is not reported this way: that attempt may have been
/// applied, so the call reports its failure instead.
/// </description>
/// </item>
/// </list>
/// </remarks>
public interface ICantonLedgerClient : ILedgerClient
{
    /// <summary>
    /// Fire-and-forget submission: hands the commands to the participant and
    /// returns once they are accepted for processing, yielding the
    /// <c>command_id</c> for correlating the eventual completion. The verdict
    /// on the transaction itself is not awaited here — observe it on
    /// <see cref="CompletionStreamAsync"/>.
    /// </summary>
    /// <remarks>
    /// A true fire path with no client-side pending-set: the consumer
    /// correlates completions by <c>command_id</c>/<c>submission_id</c> and owns
    /// its own offset. The returned <see cref="RuntimeCommands.CommandId"/> is the
    /// effective id the participant recorded — minted here when the submission
    /// omits one — and a failed call reports it on
    /// <see cref="LedgerOperationException.CommandId"/>. After a transport failure,
    /// resolve that id with <see cref="RecoveryExtensions.RecoverAsync"/> before retrying (by hand
    /// or via a resilience policy such as Polly): a resubmitted consuming exercise
    /// that already committed is rejected with <c>CONTRACT_NOT_FOUND</c> rather than
    /// deduplicated. Re-invoking with a fresh, command_id-less
    /// submission instead mints a new id and double-submits, because the
    /// participant may have accepted the first attempt before the failure
    /// surfaced.
    /// </remarks>
    /// <param name="submission">The commands to hand to the participant.</param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="ArgumentNullException"><paramref name="submission"/> is <see langword="null"/>, thrown synchronously at the call.</exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed. When the participant could not be reached, did not answer within the deadline, or answered
    /// with a failure that names no structured error, <see cref="LedgerOperationException.CommitState"/> is
    /// <see cref="CommitState.Unknown"/>: the participant may have accepted the submission before the failure
    /// surfaced, so resolve <see cref="LedgerOperationException.CommandId"/> with <see cref="RecoveryExtensions.RecoverAsync"/> before resubmitting. A structured participant rejection is
    /// <see cref="CommitState.NotCommitted"/>, except a <see cref="LedgerOperationException.Category"/> of
    /// <c>DeadlineExceededRequestStateUnknown</c> or <c>Unknown</c>, which stays <see cref="CommitState.Unknown"/>,
    /// and two error ids that take precedence over the category: <c>DUPLICATE_COMMAND</c> is
    /// <see cref="CommitState.Committed"/> (the ledger already accepted a command with that command id, so do not
    /// resubmit it; <see cref="CommitState.Unknown"/> when its <c>accepted</c> metadata is <c>"false"</c>), and
    /// <c>SUBMISSION_ALREADY_IN_FLIGHT</c> is <see cref="CommitState.Unknown"/>.
    /// An acknowledgement the client cannot read is <see cref="CommitState.Unknown"/> too.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<RuntimeCommands.CommandId> SubmitAsync(
        RuntimeCommands.CommandsSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fire-and-forget reassignment submission: submits an <see cref="UnassignCommand"/> or
    /// <see cref="AssignCommand"/> through <c>CommandSubmissionService.SubmitReassignment</c> and
    /// returns once the participant accepts it, yielding the <c>command_id</c> for correlating the
    /// eventual completion. The resulting <c>Unassigned</c>/<c>Assigned</c> event is observed on
    /// <c>SubscribeAsync</c> or <see cref="CompletionStreamAsync"/>, not awaited here.
    /// Source and target synchronizer ids are required on the command.
    /// </summary>
    /// <remarks>
    /// The two-step unassign→assign dance is the consumer's: capture the <c>reassignment_id</c> from
    /// the resulting <c>UnassignedEvent</c> and pass it to a follow-up <see cref="AssignCommand"/>.
    /// The returned <see cref="RuntimeCommands.CommandId"/> is the effective id the participant
    /// recorded — minted here when omitted — and a failed call reports it on
    /// <see cref="LedgerOperationException.CommandId"/>; after a transport failure, resolve that id with
    /// <see cref="RecoveryExtensions.RecoverAsync"/> before retrying.
    /// </remarks>
    /// <param name="submission">The reassignment submission to hand to the participant.</param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="ArgumentNullException"><paramref name="submission"/> is <see langword="null"/>, thrown synchronously at the call.</exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed. When the participant could not be reached, did not answer within the deadline, or answered
    /// with a failure that names no structured error, <see cref="LedgerOperationException.CommitState"/> is
    /// <see cref="CommitState.Unknown"/>: the participant may have accepted the submission before the failure
    /// surfaced, so resolve <see cref="LedgerOperationException.CommandId"/> with <see cref="RecoveryExtensions.RecoverAsync"/> before resubmitting. A structured participant rejection is
    /// <see cref="CommitState.NotCommitted"/>, except a <see cref="LedgerOperationException.Category"/> of
    /// <c>DeadlineExceededRequestStateUnknown</c> or <c>Unknown</c>, which stays <see cref="CommitState.Unknown"/>,
    /// and two error ids that take precedence over the category: <c>DUPLICATE_COMMAND</c> is
    /// <see cref="CommitState.Committed"/> (the ledger already accepted a command with that command id, so do not
    /// resubmit it; <see cref="CommitState.Unknown"/> when its <c>accepted</c> metadata is <c>"false"</c>), and
    /// <c>SUBMISSION_ALREADY_IN_FLIGHT</c> is <see cref="CommitState.Unknown"/>.
    /// An acknowledgement the client cannot read is <see cref="CommitState.Unknown"/> too.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<RuntimeCommands.CommandId> SubmitReassignmentAsync(
        ReassignmentSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Submits an <see cref="UnassignCommand"/> or <see cref="AssignCommand"/> through
    /// <c>CommandService.SubmitAndWaitForReassignment</c> and awaits the resulting reassignment,
    /// projecting it into the typed read-side <see cref="ContractStreamEvent{T}.Unassigned"/> /
    /// <see cref="ContractStreamEvent{T}.Assigned"/> variant wrapped in the shared
    /// <see cref="ExerciseOutcome{T}"/> — one typed representation whether a reassignment
    /// is observed or caused. Source and target synchronizer ids are required on the command.
    /// </summary>
    /// <typeparam name="T">The template or interface marker the resulting contract is projected as.</typeparam>
    /// <param name="submission">The reassignment submission to submit and await.</param>
    /// <param name="timeout">
    /// Per-call deadline for the submit-and-wait RPC. Takes precedence over
    /// <c>LedgerClientOptions.Timeout</c>; null uses the configured default. Overrunning it
    /// surfaces as an <see cref="ExerciseOutcome{T}.InfraError"/>, never as caller cancellation.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <remarks>
    /// The projected <c>Unassigned</c>/<c>Assigned</c> variants now carry the <c>reassignment_id</c>
    /// and <c>reassignment_counter</c> the participant reported, so a consumer driving the
    /// unassign→assign dance reads the id straight off the returned event.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="submission"/> is <see langword="null"/>, thrown synchronously at the call.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<ExerciseOutcome<ContractStreamEvent<T>>> TrySubmitAndWaitForReassignmentAsync<T>(
        ReassignmentSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>;

    /// <summary>
    /// Submits commands, waits for the resulting transaction, and returns it with its parent/child
    /// hierarchy intact — which exercise caused which sub-creates and sub-exercises.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The tree-shaped counterpart to
    /// <see cref="ILedgerWriter.TrySubmitAndWaitForTransactionAsync(RuntimeCommands.CommandsSubmission, RuntimeCommands.SubmitterInfo, TimeSpan?, CancellationToken)"/>,
    /// which returns the same transaction flattened into separate created/archived/exercised lists.
    /// Neither shape is a superset of the other on the wire: the flat overload takes the participant's
    /// ACS-delta view (creates and archives), while hierarchy is only meaningful over the ledger-effects
    /// view (creates and exercises), which this method always requests. Callers that want the flattened
    /// shape as well project the tree with <see cref="TransactionTreeExtensions.ToTransactionResult"/>
    /// rather than submitting twice: it keeps the created and archived contracts the participant marks as
    /// part of the ACS delta, so it reports the same contracts the flat overload does, a contract created
    /// and archived within the one transaction included in neither.
    /// </para>
    /// <para>
    /// Only events the submitting parties are entitled to see are returned. An event whose parent
    /// exercise the participant filtered out attaches to the nearest enclosing exercise those parties
    /// can still see, or surfaces as a root when none remains.
    /// </para>
    /// <para>
    /// A committed transaction whose events cannot describe a tree yields
    /// <see cref="ExerciseOutcome{T}.CommittedUndecodable"/> carrying the reason, never a silently wrong tree.
    /// </para>
    /// <para>
    /// A committed transaction that cannot be decoded, for example because a payload has no loaded
    /// generated type, is returned as <see cref="ExerciseOutcome{T}.CommittedUndecodable"/>, never as a
    /// failure: do not resubmit, and read the transaction by its
    /// <see cref="ExerciseOutcome{T}.CommittedUndecodable.UpdateId"/> when it carries one.
    /// </para>
    /// </remarks>
    /// <param name="submission">The commands to submit.</param>
    /// <param name="submitter">The parties to submit as, and to read the resulting events as.</param>
    /// <param name="timeout">Overrides the client's configured request timeout when supplied.</param>
    /// <param name="cancellationToken">Cancels the submission.</param>
    /// <returns>
    /// <see cref="ExerciseOutcome{T}.One"/> carrying the committed transaction as a tree,
    /// <see cref="ExerciseOutcome{T}.DamlError"/> when the participant rejected the commands, or
    /// <see cref="ExerciseOutcome{T}.InfraError"/> on a transport failure or a per-call timeout, or
    /// <see cref="ExerciseOutcome{T}.CommittedUndecodable"/> when the committed transaction cannot be
    /// decoded or cannot describe a tree.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="submission"/> is <see langword="null"/>, thrown synchronously at the call.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<ExerciseOutcome<TransactionTree>> TrySubmitAndWaitForTransactionTreeAsync(
        RuntimeCommands.CommandsSubmission submission,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Materializes the active-contract-set snapshot for a Daml interface, decoding each row's
    /// participant-computed interface view into <typeparamref name="TView"/>. The gRPC counterpart
    /// of <see cref="IPqsClient.QueryAsync{TInterface, TView}(CancellationToken)"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Drains <see cref="ILedgerStreamer.SubscribeActiveAsync{T}"/> over
    /// <typeparamref name="TInterface"/> — which already asks the participant for an
    /// <c>InterfaceFilter</c> with the view included, and already projects the view record
    /// (not the implementing template's create-arguments) onto each snapshot row — and decodes
    /// that record through the generated view type's <c>FromRecord</c> factory. Both type
    /// arguments are explicit (<c>QueryActiveAsync&lt;IHolding, HoldingView&gt;(party)</c>)
    /// because the queried interface and its view are distinct types; the
    /// <see cref="IHasView{TView}"/> constraint ties them.
    /// </para>
    /// <para>
    /// Each returned element carries the contract's last-update offset and synchronizer id. The
    /// last-update offset identifies the update that most recently created or assigned that
    /// contract; it may point at a pruned update and is not a resume offset. To resume after the
    /// snapshot, use <see cref="ILedgerStreamer.SubscribeActiveAsync{TInterface, TView}"/> and retain
    /// its terminal checkpoint, which this materializing convenience consumes and discards.
    /// </para>
    /// <para>
    /// This is a materializing convenience, not a streaming read: it cannot hand a fault back
    /// in-band, so a snapshot that faults, carries a row the projector could not classify, or ends
    /// without its terminal checkpoint throws <see cref="LedgerOperationException"/> rather than
    /// returning a short list that looks complete; <paramref name="unreadableRows"/> set to
    /// <see cref="UnreadableRows.Return"/> opts out of that for the unclassified row alone. The in-band terminal-<c>StreamError</c>
    /// contract binds the <c>await foreach</c> streaming surfaces; stay on
    /// <see cref="ILedgerStreamer.SubscribeActiveAsync{TInterface, TView}"/> for value-shaped
    /// fault handling.
    /// </para>
    /// <para>
    /// Both shipped transports project the participant-computed view, so both serve this method.
    /// A snapshot row whose view the participant did not compute — an absent view, or one carrying
    /// a <c>viewStatus</c> other than <c>OK</c> — and a row whose view did not decode into
    /// <typeparamref name="TView"/> both reach the drain as an unclassified row and throw
    /// <see cref="LedgerOperationException"/> rather than yielding an empty view record, unless
    /// <paramref name="unreadableRows"/> is <see cref="UnreadableRows.Return"/>.
    /// </para>
    /// </remarks>
    /// <typeparam name="TInterface">The generated Daml interface marker (e.g. <c>IHolding</c>).</typeparam>
    /// <typeparam name="TView">The interface's view record (e.g. <c>HoldingView</c>).</typeparam>
    /// <param name="submitter">The submitter authorization whose combined parties scope visibility.</param>
    /// <param name="activeAtOffset">Snapshot offset; <see langword="null"/> means the current ledger end.</param>
    /// <param name="includeDisclosure">
    /// <see langword="true"/> asks the participant for each contract's <c>created_event_blob</c>, so every
    /// returned <see cref="ActiveContract{TContract}"/> carries a <see cref="ActiveContract{TContract}.Disclosure"/>
    /// naming the implementing template. <see langword="false"/>, the default, leaves it <see langword="null"/>.
    /// </param>
    /// <param name="timeout">
    /// Wall-clock bound on the whole snapshot, measured on <see cref="ILedgerStreamer.TimeProvider"/>;
    /// <see langword="null"/>, the default, applies none. Expiry before the terminal checkpoint throws
    /// <see cref="LedgerOperationException"/> with <see cref="LedgerOperationException.Category"/>
    /// <see cref="DamlErrorCategory.DeadlineExceededRequestStateUnknown"/>,
    /// <see cref="LedgerOperationException.Status"/> <see cref="TransportStatus.NoResponse"/> and
    /// <see cref="CommitState.NotCommitted"/>, and cancels the underlying stream. Cancelling
    /// <paramref name="cancellationToken"/> wins over an expired timeout.
    /// </param>
    /// <param name="unreadableRows">
    /// What to do with a row whose interface view the SDK cannot read.
    /// <see cref="UnreadableRows.Fail"/>, the default, throws <see cref="LedgerOperationException"/> on the
    /// first one. <see cref="UnreadableRows.Return"/> keeps draining and lists each one on
    /// <see cref="ActiveSnapshot{TRow}.Unreadable"/>. A fault, a missing checkpoint, an expired
    /// <paramref name="timeout"/> and cancellation fail the same way under both.
    /// </param>
    /// <param name="cancellationToken">Cancels the underlying snapshot stream cleanly.</param>
    /// <returns>
    /// The readable interface contracts, each wrapped with its last-update offset and synchronizer id, in
    /// delivery order. <see cref="ActiveSnapshot{TRow}.Unreadable"/> is empty under
    /// <see cref="UnreadableRows.Fail"/>.
    /// </returns>
    /// <exception cref="LedgerOperationException">
    /// The snapshot faulted, carried an unclassified row under <see cref="UnreadableRows.Fail"/>, ended without
    /// its terminal checkpoint, or did not reach it within <paramref name="timeout"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="timeout"/> is negative and is not <see cref="Timeout.InfiniteTimeSpan"/>, or is
    /// longer than 4,294,967,294 milliseconds (about 49.7 days), the longest window the drain's timer
    /// supports. Zero is legal and fails at once with the deadline error.
    /// </exception>
    Task<ActiveSnapshot<ActiveContract<InterfaceContract<TInterface, TView>>>> QueryActiveAsync<TInterface, TView>(
        RuntimeCommands.SubmitterInfo submitter,
        LedgerOffset? activeAtOffset = null,
        bool includeDisclosure = false,
        TimeSpan? timeout = null,
        UnreadableRows unreadableRows = UnreadableRows.Fail,
        CancellationToken cancellationToken = default)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView>
    {
        PerCallTimeoutRule.ThrowIfInvalidDrainWindow(timeout);

        return ToActiveContractsAsync(InterfaceSnapshotArmReader<TInterface, TView>.DrainAsync(
            token => SubscribeActiveAsync(
                new ViewDescriptor<TInterface, TView>(), submitter, activeAtOffset, includeDisclosure, token),
            timeout,
            unreadableRows,
            TimeProvider,
            cancellationToken));

        static async Task<ActiveSnapshot<ActiveContract<InterfaceContract<TInterface, TView>>>> ToActiveContractsAsync(
            Task<ActiveSnapshot<InterfaceAcsSnapshotEntry<TInterface, TView>.Created>> draining) =>
            (await draining.ConfigureAwait(false)).Select(ToActiveContract);

        static ActiveContract<InterfaceContract<TInterface, TView>> ToActiveContract(
            InterfaceAcsSnapshotEntry<TInterface, TView>.Created row) =>
            new(
                new InterfaceContract<TInterface, TView>(row.ContractId, row.Payload) { Key = row.Key },
                row.Offset,
                row.SynchronizerId)
            {
                Disclosure = row.Disclosure,
            };
    }

    /// <summary>
    /// Streams command completions for the submitter's parties as they arrive,
    /// surfacing each response as a <see cref="CompletionStreamEvent"/>:
    /// <see cref="CompletionStreamEvent.CommandAccepted"/> carries the neutral
    /// <see cref="Completion"/> payload and the resulting update id for an accepted
    /// command, <see cref="CompletionStreamEvent.CommandRejected"/> carries the neutral
    /// <see cref="Completion"/> and the rejection <see cref="CompletionStatus"/>,
    /// <see cref="CompletionStreamEvent.Checkpoint"/> carries the participant's offset
    /// checkpoints so the resume offset keeps advancing during quiet periods, and a
    /// mid-stream transport fault or a completion whose payload cannot be decoded is
    /// surfaced in-band as a terminal
    /// <see cref="CompletionStreamEvent.StreamError"/> rather than thrown,
    /// at parity with the update stream. The consumer correlates each completion by
    /// <see cref="Completion.CommandId"/> and persists its own offset; the client holds
    /// no correlation or recovery state. To catch the completion of a command you are
    /// about to <see cref="SubmitAsync"/>, capture the offset before submitting and pass
    /// it as <paramref name="beginExclusiveOffset"/> — a completion can be emitted before
    /// the stream is opened. A caller cancelling via <paramref name="cancellationToken"/>
    /// gets an <see cref="OperationCanceledException"/>, not a
    /// <see cref="CompletionStreamEvent.StreamError"/>.
    /// </summary>
    /// <remarks>
    /// Enumeration may end at any time, possibly having yielded nothing. A caller that wants
    /// to keep following reopens from the highest offset it has observed — which may be the
    /// offset it passed in as <paramref name="beginExclusiveOffset"/> — and supplies its own
    /// backoff, because the call may return immediately. An ordinary ending carries no closing
    /// entry: <see cref="CompletionStreamEvent.Checkpoint"/> is emitted on the participant's own
    /// cadence rather than as a terminator, so a caller that observed nothing resumes from the
    /// offset it started from, and an immediate reopen is the right answer.
    /// <para>
    /// An enumeration that ends with a terminal <see cref="CompletionStreamEvent.StreamError"/>
    /// invites a reopen only when its <see cref="CompletionStreamEvent.StreamError.ErrorId"/> says
    /// the condition is self-clearing: <c>STALE_STREAM_AUTHORIZATION</c> resolves on a fresh stream,
    /// or fails with an explicit authentication or permission denial, while a fault the participant
    /// will report again — a window the participant answered with <c>413</c>, say — reproduces
    /// itself on the next call. The client never reopens the stream for you; reading the code is how a
    /// caller tells the two apart.
    /// </para>
    /// <para>
    /// The transports differ in what happens before such an ending. The gRPC client never retries a
    /// stream, so a transient fault such as a participant restart ends it at once. The JSON Ledger API
    /// client reads the stream as a series of windows and, when its <c>Retry</c> option is enabled,
    /// re-sends a window request whose connection was refused, reset or failed DNS before any response,
    /// with the same begin offset, so nothing is skipped or repeated and a brief restart can pass
    /// unnoticed. Every other window failure ends the stream, as on gRPC: a status-code answer, a
    /// body that fails after its headers arrived, a failing token provider, and the named
    /// <c>HttpClient</c>'s own timeout, the only bound on a window that never answers.
    /// </para>
    /// </remarks>
    /// <param name="submitter">The parties whose completions the stream carries.</param>
    /// <param name="beginExclusiveOffset">
    /// Exclusive lower bound: the stream resumes strictly after this offset, so a persisted
    /// <see cref="Completion.Offset"/> or <see cref="CompletionStreamEvent.Checkpoint.Offset"/>
    /// never re-delivers the entry already seen at that offset. <c>null</c> means
    /// <see cref="LedgerOffset.Begin"/>.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was cancelled; thrown rather than reported as a
    /// <see cref="CompletionStreamEvent.StreamError"/>. The JSON transport throws it at the call when the token is already
    /// cancelled, the gRPC transport on enumeration.
    /// </exception>
    IAsyncEnumerable<CompletionStreamEvent> CompletionStreamAsync(
        RuntimeCommands.SubmitterInfo submitter,
        LedgerOffset? beginExclusiveOffset = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the synchronizers the participant is currently connected to.
    /// </summary>
    /// <param name="party">
    /// Optional party whose connection permissions scope the result. Null returns
    /// every synchronizer the participant is connected to, with an unspecified
    /// permission on each entry.
    /// </param>
    /// <param name="participantId">
    /// Optional participant id, for a participant querying another participant's
    /// mapping. Null defaults to the host participant.
    /// </param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<IReadOnlyList<ConnectedSynchronizer>> GetConnectedSynchronizersAsync(
        Party? party = null,
        string? participantId = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the Ledger API version reported by the participant.
    /// </summary>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<string> GetLedgerApiVersionAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the JSON Web Keys that <paramref name="party"/> signs with on <paramref name="synchronizerId"/>,
    /// through <c>JoseService.GetJwks</c>.
    /// </summary>
    /// <remarks>
    /// Each element is one JWK as JSON text per RFC 7517, exactly as the gRPC service returns it. The JSON
    /// Ledger API answers with JWK objects instead and the JSON client writes each one back as its JSON text,
    /// so the key members match across transports but their order and whitespace may differ; compare keys as
    /// JSON, not as strings. Only the party's protocol signing keys are returned, and the participant serves
    /// the route without authentication. The JSON route is marked experimental upstream.
    /// </remarks>
    /// <param name="synchronizerId">The synchronizer holding the party's signing public keys.</param>
    /// <param name="party">The party whose keys are requested.</param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The party's keys, empty when the participant reports none.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="synchronizerId"/> or <paramref name="party"/> is <c>default</c>.</exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// The error id <c>SYNCHRONIZER_NOT_FOUND</c> means the participant does not know the synchronizer, and
    /// <c>PARTY_SIGNING_KEYS_NOT_FOUND</c> means it holds no signing keys for the party on it. A malformed
    /// synchronizer or party id is rejected as an invalid argument.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<IReadOnlyList<string>> GetJwksAsync(
        SynchronizerId synchronizerId,
        Party party,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Looks up a single update by its absolute offset, projected the same way as
    /// <see cref="ILedgerWriter.TrySubmitAndWaitForTransactionAsync"/>'s success case. The
    /// <paramref name="submitter"/>'s combined <c>ActAs ∪ ReadAs</c> parties scope
    /// visibility, with no template/interface restriction — every event those
    /// parties witness on the update is returned.
    /// </summary>
    /// <remarks>
    /// Asks for the participant's ledger-effects view and lists the creates and archives the participant
    /// marks as part of the ACS delta, as the submit does: a contract created and archived within the one
    /// transaction is in neither list, and the target of a consuming exercise is listed as archived.
    /// <see cref="TransactionResult.ExercisedEvents"/> still lists every exercise.
    /// </remarks>
    /// <param name="offset">The absolute offset of the update to look up. Must be past
    /// <see cref="LedgerOffset.Begin"/>.</param>
    /// <param name="submitter">The parties whose visibility scopes the lookup.</param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="offset"/> is <see cref="LedgerOffset.Begin"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The update at <paramref name="offset"/> is a reassignment or topology
    /// transaction rather than a ledger transaction, or the transaction payload
    /// is malformed (a required field is unset, or a value cannot be decoded) and
    /// cannot be projected.
    /// </exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<TransactionResult> GetUpdateByOffsetAsync(
        LedgerOffset offset,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Looks up a single update by its update id, projected the same way as
    /// <see cref="ILedgerWriter.TrySubmitAndWaitForTransactionAsync"/>'s success case. The
    /// <paramref name="submitter"/>'s combined <c>ActAs ∪ ReadAs</c> parties scope
    /// visibility, with no template/interface restriction — every event those
    /// parties witness on the update is returned.
    /// </summary>
    /// <remarks>
    /// Asks for the participant's ledger-effects view and lists the creates and archives the participant
    /// marks as part of the ACS delta, as the submit does: a contract created and archived within the one
    /// transaction is in neither list, and the target of a consuming exercise is listed as archived.
    /// <see cref="TransactionResult.ExercisedEvents"/> still lists every exercise.
    /// </remarks>
    /// <param name="updateId">The id of the update to look up.</param>
    /// <param name="submitter">The parties whose visibility scopes the lookup.</param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">
    /// The update with <paramref name="updateId"/> is a reassignment or topology
    /// transaction rather than a ledger transaction, or the transaction payload
    /// is malformed (a required field is unset, or a value cannot be decoded) and
    /// cannot be projected.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="updateId"/> is <see langword="null"/>, thrown synchronously at the call.</exception>
    /// <exception cref="ArgumentException"><paramref name="updateId"/> is blank, thrown synchronously at the call.</exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<TransactionResult> GetUpdateByIdAsync(
        string updateId,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Looks up the update a prepared transaction became, by the hash of the prepared transaction, through
    /// <c>UpdateService.GetUpdateByHash</c>, projected the same way as <see cref="GetUpdateByIdAsync"/>. The
    /// <paramref name="submitter"/>'s combined <c>ActAs ∪ ReadAs</c> parties scope visibility, with no
    /// template/interface restriction — every event those parties witness on the update is returned.
    /// </summary>
    /// <remarks>
    /// The hash is <see cref="PreparedSubmission.Hash"/>, so only an update that came from the interactive
    /// submission flow can be found this way. The participant keeps the hash only for updates it received on
    /// Canton 3.6 or later.
    /// </remarks>
    /// <param name="transactionHash">The hash of the prepared transaction, as <see cref="PreparedSubmission.Hash"/> carries it.</param>
    /// <param name="submitter">The parties whose visibility scopes the lookup.</param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="ArgumentException"><paramref name="transactionHash"/> is empty, thrown synchronously at the call.</exception>
    /// <exception cref="InvalidOperationException">
    /// The update with <paramref name="transactionHash"/> is a reassignment or topology
    /// transaction rather than a ledger transaction, or the transaction payload
    /// is malformed (a required field is unset, or a value cannot be decoded) and
    /// cannot be projected.
    /// </exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// The error id <c>UPDATE_NOT_FOUND</c> means no update the <paramref name="submitter"/> can see carries the
    /// hash, which includes an update the participant received before Canton 3.6 and one it has pruned.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<TransactionResult> GetUpdateByHashAsync(
        ReadOnlyMemory<byte> transactionHash,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Looks up a single update by its absolute offset and returns it with its parent/child hierarchy
    /// intact — which exercise caused which sub-creates and sub-exercises. The tree-shaped counterpart
    /// to <see cref="GetUpdateByOffsetAsync"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Always reads the participant's ledger-effects view, because hierarchy is only meaningful over
    /// creates and exercises. <see cref="GetUpdateByOffsetAsync"/> asks for that same view over the same
    /// RPC and differs only in projection: it flattens the response into created/archived/exercised
    /// lists, while this method rebuilds the parent/child structure from the node ids already carried on
    /// those events.
    /// </para>
    /// <para>
    /// Flattening the tree with <see cref="TransactionTreeExtensions.ToTransactionResult"/> gives back
    /// <see cref="GetUpdateByOffsetAsync"/>'s created and archived lists: both keep only the created and
    /// archived contracts the participant marks as part of the ACS delta, so a contract created and
    /// archived within the one transaction is in neither list.
    /// </para>
    /// <para>
    /// The <paramref name="submitter"/>'s combined <c>ActAs ∪ ReadAs</c> parties scope visibility, with
    /// no template or interface restriction. An event whose parent exercise the participant filtered
    /// out attaches to the nearest enclosing exercise those parties can still see, or surfaces as a
    /// root when none remains, so node-id gaps are normal and tolerated.
    /// </para>
    /// </remarks>
    /// <param name="offset">The absolute offset of the update to look up. Must be past
    /// <see cref="LedgerOffset.Begin"/>.</param>
    /// <param name="submitter">The parties whose visibility scopes the lookup.</param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="offset"/> is <see cref="LedgerOffset.Begin"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The update at <paramref name="offset"/> is a reassignment or topology transaction rather than a
    /// ledger transaction, its payload is malformed, or its node ids cannot describe a tree. A tree
    /// that cannot be rebuilt reaches the caller on both transports as a
    /// <see cref="LedgerOperationException"/> with <see cref="TransportStatus.UndecodableBody"/> and
    /// <see cref="CommitState.NotCommitted"/>, whose <see cref="Exception.InnerException"/> is a
    /// <c>MalformedResponseException</c> carrying the <c>MalformedTransactionTreeException</c>. Catch
    /// <see cref="LedgerOperationException"/> or this base type rather than the derived ones. A tree
    /// that cannot be rebuilt fails loudly instead of coming back silently wrong.
    /// </exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<TransactionTree> GetUpdateTreeByOffsetAsync(
        LedgerOffset offset,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks the participant what <paramref name="submission"/> would cost in synchronizer traffic,
    /// without submitting it and without changing ledger state.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The estimate comes from the participant's interactive-submission prepare step, so the commands
    /// are fully interpreted to produce it: invalid commands fail here exactly as they would on
    /// submission, and the call costs about what a submission costs. Authorization is looser than
    /// submitting, though — the caller's token needs only <em>read</em> rights for the parties in
    /// <see cref="RuntimeCommands.CommandsSubmission.ActAs"/>, not act rights, because nothing is
    /// executed. The prepared transaction is discarded; this call prices a submission rather than
    /// beginning an external-signing flow.
    /// </para>
    /// <para>
    /// The workflow id on <paramref name="submission"/> is not carried — the prepare step has no field
    /// for it.
    /// </para>
    /// </remarks>
    /// <param name="submission">The commands to price, exactly as they would be submitted.</param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// The participant's estimate, or <see langword="null"/> when it returned none — a participant may
    /// omit the estimation, and one with traffic control disabled does. An estimation that is present
    /// but reports zero is a zero-cost estimate, not an absent one.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="submission"/> is <see langword="null"/>, thrown synchronously at the call.</exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<TrafficCostEstimate?> EstimateTrafficCostAsync(
        RuntimeCommands.CommandsSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads one contract by id through <c>ContractService.GetContract</c>, decoded into
    /// <typeparamref name="T"/>. The <paramref name="submitter"/>'s combined <c>ActAs ∪ ReadAs</c>
    /// parties are the querying parties whose visibility scopes the lookup. The result carries no
    /// offset, because the participant never populates the created event's offset on this call.
    /// </summary>
    /// <param name="contractId">The id of the contract to read.</param>
    /// <param name="submitter">The parties whose visibility scopes the lookup.</param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<CreatedContract<T>> GetContractAsync<T>(
        ContractId<T> contractId,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>;

    /// <summary>
    /// Reads the creation and archival of one contract through
    /// <c>EventQueryService.GetEventsByContractId</c>, decoded into <typeparamref name="T"/>. The
    /// <paramref name="submitter"/>'s combined <c>ActAs ∪ ReadAs</c> parties scope visibility.
    /// </summary>
    /// <param name="contractId">The id of the contract whose events to read.</param>
    /// <param name="submitter">The parties whose visibility scopes the lookup.</param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<ContractLifecycle<T>> GetEventsByContractIdAsync<T>(
        ContractId<T> contractId,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>;

    /// <summary>
    /// Reads the creation and archival of one contract through
    /// <c>EventQueryService.GetEventsByContractId</c> filtered by the Daml interface
    /// <typeparamref name="TInterface"/>, decoding the participant-computed interface view into
    /// <typeparamref name="TView"/>. For a contract known only by its interface id, such as a Token
    /// Standard <c>ContractId&lt;IAllocation&gt;</c>, whose implementing template the caller cannot name.
    /// The <paramref name="submitter"/>'s combined <c>ActAs ∪ ReadAs</c> parties scope visibility.
    /// </summary>
    /// <remarks>
    /// The interface counterpart of <see cref="GetEventsByContractIdAsync{T}"/>, with the same disclosure and
    /// authorisation semantics. Like <see cref="QueryActiveAsync{TInterface, TView}"/>, the request asks the
    /// participant for an <c>InterfaceFilter</c> by package-name reference with the view included, and the
    /// creation carries the view, not the implementing template's create arguments. An archived contract
    /// answers with both events, so whether and at which offset it was archived is
    /// <see cref="InterfaceContractLifecycle{TInterface, TView}.Archived"/>.
    /// </remarks>
    /// <typeparam name="TInterface">The generated Daml interface marker (e.g. <c>IAllocation</c>).</typeparam>
    /// <typeparam name="TView">The interface's view record (e.g. <c>AllocationView</c>).</typeparam>
    /// <param name="contractId">The interface-typed id of the contract whose events to read.</param>
    /// <param name="submitter">The parties whose visibility scopes the lookup.</param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call (an id the parties cannot see or that never existed is answered <c>CONTRACT_EVENTS_NOT_FOUND</c>), or
    /// answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The creation carries no usable interface view for <typeparamref name="TInterface"/>: the contract does not
    /// implement it, or the participant did not compute the view.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<InterfaceContractLifecycle<TInterface, TView>> GetEventsByContractIdAsync<TInterface, TView>(
        ContractId<TInterface> contractId,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView>;

    /// <summary>
    /// Reads the explicit-disclosure data of one contract through
    /// <c>EventQueryService.GetEventsByContractId</c> with a wildcard filter that requests the created event
    /// blob. No payload is decoded, so <typeparamref name="T"/> may be a template or an interface and the
    /// id of a contract reached through an interface works like any other. The
    /// <paramref name="submitter"/>'s combined <c>ActAs ∪ ReadAs</c> parties scope visibility.
    /// </summary>
    /// <param name="contractId">The id of the contract to disclose.</param>
    /// <param name="submitter">The parties whose visibility scopes the lookup.</param>
    /// <param name="timeout">
    /// Per-attempt deadline overriding the client's default. When <see langword="null"/>, the gRPC client falls
    /// back to <c>LedgerClientOptions.Timeout</c> and the JSON Ledger API client to
    /// <c>RestLedgerClientOptions.Timeout</c>, 30 seconds by default on both.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The contract id, template id and created event blob to attach to a submission, or
    /// <see langword="null"/> when the participant answers <c>CONTRACT_EVENTS_NOT_FOUND</c>: the contract is not
    /// visible to the <paramref name="submitter"/>, does not exist, or has been archived. The disclosure's synchronizer id is left unset: the read reports only the
    /// synchronizer that sequenced the creation, which differs from the contract's current assignment after a
    /// reassignment, so the participant's synchronizer router selects the synchronizer. When the current
    /// assignment matters, pin it with <see cref="RuntimeCommands.CommandsSubmission.WithSynchronizerId"/> or
    /// use the disclosure from an active-contract read, which reports the current synchronizer.
    /// </returns>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. Any other not-found rejection, such as
    /// <c>UNSUPPORTED_CONTRACT_ID</c> for a contract id the participant cannot read, is a rejection too, not a
    /// <see langword="null"/>. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<RuntimeCommands.DisclosedContract?> GetDisclosureAsync<T>(
        ContractId<T> contractId,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        where T : IDamlType;

    /// <summary>
    /// Reads one page of the active-contract snapshot for <typeparamref name="T"/> through
    /// <c>StateService.GetActiveContractsPage</c>. The first call omits <paramref name="pageToken"/>;
    /// each following call passes the previous page's <see cref="AcsPage{T}.NextPageToken"/> together with
    /// its <see cref="AcsPage{T}.ActiveAtOffset"/> as <paramref name="activeAtOffset"/>.
    /// </summary>
    /// <remarks>
    /// The snapshot includes incomplete reassignments, even though Canton 3.7 excludes them by
    /// default: a contract unassigned from its source synchronizer and not yet assigned to its target
    /// arrives as a <see cref="AcsSnapshotEntry{T}.Created"/> entry on the source synchronizer followed
    /// by an <see cref="AcsSnapshotEntry{T}.Unclassified"/> entry with
    /// <see cref="UnclassifiedKind.UnassignedEvent"/>. There is no option to leave them out.
    /// </remarks>
    /// <param name="submitter">The parties whose visibility scopes the snapshot.</param>
    /// <param name="activeAtOffset">
    /// The offset to compute the snapshot at; the current ledger end when omitted.
    /// </param>
    /// <param name="maxPageSize">The most entries a page may hold; the participant's default when omitted.</param>
    /// <param name="pageToken">The token of the page to read; the first page when omitted.</param>
    /// <param name="includeDisclosure">
    /// When set, each created entry carries the disclosure needed to use the contract in an explicit-disclosure submission.
    /// </param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<AcsPage<T>> GetActiveContractsPageAsync<T>(
        RuntimeCommands.SubmitterInfo submitter,
        LedgerOffset? activeAtOffset = null,
        int? maxPageSize = null,
        LedgerPageToken? pageToken = null,
        bool includeDisclosure = false,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>;

    /// <summary>
    /// Reads the offsets the participant has pruned up to through
    /// <c>StateService.GetLatestPrunedOffsets</c>.
    /// </summary>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<PrunedOffsets> GetLatestPrunedOffsetsAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Translates a record time on a synchronizer to the participant's ledger offset through
    /// <c>StateService.ConvertRecordTimeToOffset</c>.
    /// </summary>
    /// <param name="recordTime">The record time to convert.</param>
    /// <param name="synchronizerId">
    /// The synchronizer the record time belongs to: one the participant has received at least one update from.
    /// </param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="InvalidOperationException"><paramref name="synchronizerId"/> is <c>default</c>.</exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// The error id <c>RECORD_TIME_NOT_OBSERVED_YET</c> means <paramref name="recordTime"/> is after the latest
    /// record time the participant has observed for the synchronizer, a condition that clears once the participant
    /// catches up, so the same call may then succeed. The error id <c>RECORD_TIME_NOT_FOUND</c> means
    /// <paramref name="recordTime"/> is earlier than the earliest record time the participant knows for the
    /// synchronizer, because it connected later or has pruned that history.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<LedgerOffset> ConvertRecordTimeToOffsetAsync(
        DateTimeOffset recordTime,
        SynchronizerId synchronizerId,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads one page of transactions through <c>UpdateService.GetUpdatesPage</c>, projected the same
    /// way as <see cref="GetUpdateByIdAsync"/>. The <paramref name="submitter"/>'s combined
    /// <c>ActAs ∪ ReadAs</c> parties scope visibility.
    /// </summary>
    /// <param name="submitter">The parties whose visibility scopes the page.</param>
    /// <param name="beginExclusive">The exclusive lower offset bound; ledger begin when omitted.</param>
    /// <param name="endInclusive">The inclusive upper offset bound; the ledger end when omitted.</param>
    /// <param name="maxPageSize">The most updates a page may hold; the participant's default when omitted.</param>
    /// <param name="descendingOrder">Whether to return the newest updates first.</param>
    /// <param name="pageToken">The token of the page to read; the first page when omitted.</param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">
    /// A returned update is a reassignment or topology transaction rather than a ledger transaction, or its
    /// payload is malformed and cannot be projected.
    /// </exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<UpdatesPage> GetUpdatesPageAsync(
        RuntimeCommands.SubmitterInfo submitter,
        LedgerOffset? beginExclusive = null,
        LedgerOffset? endInclusive = null,
        int? maxPageSize = null,
        bool descendingOrder = false,
        LedgerPageToken? pageToken = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams the completions of <paramref name="parties"/> through
    /// <c>CommandCompletionService.GetCompletions</c>, which reads across every user's submissions
    /// where <see cref="CompletionStreamAsync"/> reads the configured user's. The fault contract is
    /// that of <see cref="CompletionStreamAsync"/>. Over REST it reads <c>POST /v2/commands/command-completions</c>
    /// through the same window loop as <see cref="CompletionStreamAsync"/>.
    /// </summary>
    /// <param name="parties">
    /// The parties whose completions to stream. Only a user with the <c>CanReadAsAnyParty</c> right may pass none.
    /// </param>
    /// <param name="beginExclusiveOffset">The exclusive offset to start from; ledger begin when omitted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="ArgumentNullException"><paramref name="parties"/> is <see langword="null"/>, thrown synchronously at the call.</exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was cancelled; thrown rather than reported as a
    /// <see cref="CompletionStreamEvent.StreamError"/>. The JSON transport throws it at the call when the token is already
    /// cancelled, the gRPC transport on enumeration.
    /// </exception>
    IAsyncEnumerable<CompletionStreamEvent> GetCompletionsAsync(
        IEnumerable<Party> parties,
        LedgerOffset? beginExclusiveOffset = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Looks up what the participant recorded for a prepared transaction, by the hash of the prepared
    /// transaction, through <c>CommandCompletionService.GetCompletionByHash</c>: the accepted completion, if
    /// any, and the recent rejected completions.
    /// </summary>
    /// <remarks>
    /// The hash is <see cref="PreparedSubmission.Hash"/>, so only a submission that came from the interactive
    /// submission flow can be found this way. The caller's user scopes visibility, and only completions past
    /// the participant's pruning offset are visible. The participant keeps the hash only for completions it
    /// recorded on Canton 3.5 or later.
    /// </remarks>
    /// <param name="transactionHash">The hash of the prepared transaction, as <see cref="PreparedSubmission.Hash"/> carries it.</param>
    /// <param name="timeout">
    /// Per-call deadline overriding the client's configured request timeout.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="ArgumentException"><paramref name="transactionHash"/> is empty, thrown synchronously at the call.</exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// The error id <c>COMPLETION_NOT_FOUND</c> means the participant has neither an accepted nor a rejected
    /// completion for the hash that the caller can see, which includes a completion recorded before Canton 3.5
    /// and one that has been pruned.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<CompletionByHashResult> GetCompletionByHashAsync(
        ReadOnlyMemory<byte> transactionHash,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks the participant to interpret and hash <paramref name="submission"/> without executing it,
    /// the first step of the external-signing flow: check <see cref="PreparedSubmission.PreparedTransaction"/>
    /// against the intended submission, sign <see cref="PreparedSubmission.Hash"/>, then execute with
    /// <see cref="ExecuteSubmissionAsync"/>, <see cref="ExecuteSubmissionAndWaitAsync"/> or
    /// <see cref="ExecuteSubmissionAndWaitForTransactionAsync"/>.
    /// </summary>
    /// <remarks>
    /// The workflow id on <paramref name="submission"/> is not carried — the prepare step has no field
    /// for it. The caller's token needs only read rights for the acting parties.
    /// <para>
    /// The client recomputes <see cref="PreparedSubmission.Hash"/> from
    /// <see cref="PreparedSubmission.PreparedTransaction"/> under the Canton external-signing hashing
    /// algorithm of the scheme the participant reports, and refuses a hash that differs: a participant
    /// that is buggy or compromised could otherwise return a hash of content other than the transaction
    /// it returns, and the signature would authorize that other content. It recomputes schemes
    /// <see cref="HashingSchemeVersion.V2"/> and <see cref="HashingSchemeVersion.V3"/>; any other
    /// scheme fails closed. It also checks that the hash is 32 bytes long and that the scheme is the
    /// one requested.
    /// </para>
    /// <para>
    /// A matching hash proves only that <see cref="PreparedSubmission.Hash"/> is the hash of the
    /// returned <see cref="PreparedSubmission.PreparedTransaction"/>, not that the transaction is the one
    /// <paramref name="submission"/> asked for: a participant that is not trusted could return a different
    /// transaction together with its correct hash. Before signing, decode
    /// <see cref="PreparedSubmission.PreparedTransaction"/> (a serialized
    /// <c>com.daml.ledger.api.v2.interactive.PreparedTransaction</c>, which the <c>Canton.Ledger.Grpc</c>
    /// package parses with <c>PreparedTransaction.Parser.ParseFrom</c>) and check its commands, acting
    /// parties and input contracts against what you intended to submit.
    /// </para>
    /// </remarks>
    /// <param name="submission">The commands to prepare, exactly as they would be submitted.</param>
    /// <param name="hashingSchemeVersion">
    /// The scheme to hash the transaction with, or <see langword="null"/> to leave the choice to the
    /// participant, which defaults to <see cref="HashingSchemeVersion.V2"/>. A transaction that touches
    /// a contract key cannot be hashed under <see cref="HashingSchemeVersion.V2"/> and needs
    /// <see cref="HashingSchemeVersion.V3"/> or later; <see cref="HashingSchemeVersion.V4"/> needs a
    /// synchronizer running protocol version 36 or later. When set, the participant must answer with
    /// the same scheme, or the call fails.
    /// </param>
    /// <param name="timeout">Per-call deadline overriding the client's configured request timeout.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <exception cref="ArgumentNullException"><paramref name="submission"/> is <see langword="null"/>, thrown synchronously at the call.</exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode — including a hash that is not 32 bytes
    /// long, a scheme other than <paramref name="hashingSchemeVersion"/>, a scheme the client cannot
    /// recompute, or a hash that is not the hash of the returned transaction, which carries a
    /// <see cref="PreparedHashMismatchException"/> as its <see cref="Exception.InnerException"/>. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<PreparedSubmission> PrepareSubmissionAsync(
        RuntimeCommands.CommandsSubmission submission,
        HashingSchemeVersion? hashingSchemeVersion = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes a signed prepared submission and returns once the participant has accepted it, without
    /// waiting for it to commit; follow the completion stream for the outcome. The call is not retried
    /// by the opt-in retry pipeline, because replaying an executed submission is not idempotent.
    /// </summary>
    /// <param name="submission">The prepared submission and its signatures.</param>
    /// <param name="timeout">Per-call deadline overriding the client's configured request timeout.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <exception cref="ArgumentNullException"><paramref name="submission"/> is <see langword="null"/>, thrown synchronously at the call.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="submission"/> cannot be encoded for the transport — on gRPC a prepared transaction that is not a
    /// serialized <c>PreparedTransaction</c> message, on JSON a signature or hashing scheme without a wire name — thrown
    /// synchronously at the call.
    /// </exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed. When the participant could not be reached, did not answer within the deadline, or answered
    /// with a failure that names no structured error, <see cref="LedgerOperationException.CommitState"/> is
    /// <see cref="CommitState.Unknown"/>: the participant may have accepted the submission before the failure
    /// surfaced, so resolve the command id the submission was prepared with using <see cref="RecoveryExtensions.RecoverAsync"/> before resubmitting. A structured participant rejection is
    /// <see cref="CommitState.NotCommitted"/>, except a <see cref="LedgerOperationException.Category"/> of
    /// <c>DeadlineExceededRequestStateUnknown</c> or <c>Unknown</c>, which stays <see cref="CommitState.Unknown"/>,
    /// and two error ids that take precedence over the category: <c>DUPLICATE_COMMAND</c> is
    /// <see cref="CommitState.Committed"/> (the ledger already accepted a command with that command id, so do not
    /// resubmit it; <see cref="CommitState.Unknown"/> when its <c>accepted</c> metadata is <c>"false"</c>), and
    /// <c>SUBMISSION_ALREADY_IN_FLIGHT</c> is <see cref="CommitState.Unknown"/>.
    /// An acknowledgement the client cannot read is <see cref="CommitState.Unknown"/> too.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task ExecuteSubmissionAsync(
        SignedSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes a signed prepared submission and waits for it to commit. The call is not retried by
    /// the opt-in retry pipeline, because replaying an executed submission is not idempotent.
    /// </summary>
    /// <param name="submission">The prepared submission and its signatures.</param>
    /// <param name="timeout">Per-call deadline overriding the client's configured request timeout.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The update id and completion offset of the committed transaction.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="submission"/> is <see langword="null"/>, thrown synchronously at the call.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="submission"/> cannot be encoded for the transport — on gRPC a prepared transaction that is not a
    /// serialized <c>PreparedTransaction</c> message, on JSON a signature or hashing scheme without a wire name — thrown
    /// synchronously at the call.
    /// </exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed. When the participant could not be reached, did not answer within the deadline, or answered
    /// with a failure that names no structured error, <see cref="LedgerOperationException.CommitState"/> is
    /// <see cref="CommitState.Unknown"/>: the transaction may have committed, so resolve the command id the submission was prepared with using
    /// <see cref="RecoveryExtensions.RecoverAsync"/> before resubmitting.
    /// A structured participant rejection is <see cref="CommitState.NotCommitted"/>, except a
    /// <see cref="LedgerOperationException.Category"/> of <c>DeadlineExceededRequestStateUnknown</c> or
    /// <c>Unknown</c>, which stays <see cref="CommitState.Unknown"/>, and two error ids that take precedence
    /// over the category: <c>DUPLICATE_COMMAND</c> is <see cref="CommitState.Committed"/> (the ledger already
    /// accepted a command with that command id, so do not resubmit it; <see cref="CommitState.Unknown"/> when
    /// its <c>accepted</c> metadata is <c>"false"</c>), and <c>SUBMISSION_ALREADY_IN_FLIGHT</c> is
    /// <see cref="CommitState.Unknown"/>. A 2xx answer whose body the client cannot
    /// decode raises <see cref="TransportStatus.UndecodableBody"/> with <see cref="CommitState.Committed"/>: the
    /// command took effect, so do not resubmit it.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<ExecutedSubmission> ExecuteSubmissionAndWaitAsync(
        SignedSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes a signed prepared submission, waits for it to commit and returns the transaction,
    /// projected the same way as <see cref="GetUpdateByIdAsync"/>. The call is not retried by the opt-in
    /// retry pipeline, because replaying an executed submission is not idempotent.
    /// </summary>
    /// <param name="submission">The prepared submission and its signatures.</param>
    /// <param name="submitter">The parties whose visibility scopes the returned transaction.</param>
    /// <param name="timeout">Per-call deadline overriding the client's configured request timeout.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <exception cref="ArgumentNullException"><paramref name="submission"/> is <see langword="null"/>, thrown synchronously at the call.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="submission"/> cannot be encoded for the transport — on gRPC a prepared transaction that is not a
    /// serialized <c>PreparedTransaction</c> message, on JSON a signature or hashing scheme without a wire name — thrown
    /// synchronously at the call.
    /// </exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed. When the participant could not be reached, did not answer within the deadline, or answered
    /// with a failure that names no structured error, <see cref="LedgerOperationException.CommitState"/> is
    /// <see cref="CommitState.Unknown"/>: the transaction may have committed, so resolve the command id the submission was prepared with using
    /// <see cref="RecoveryExtensions.RecoverAsync"/> before resubmitting.
    /// A structured participant rejection is <see cref="CommitState.NotCommitted"/>, except a
    /// <see cref="LedgerOperationException.Category"/> of <c>DeadlineExceededRequestStateUnknown</c> or
    /// <c>Unknown</c>, which stays <see cref="CommitState.Unknown"/>, and two error ids that take precedence
    /// over the category: <c>DUPLICATE_COMMAND</c> is <see cref="CommitState.Committed"/> (the ledger already
    /// accepted a command with that command id, so do not resubmit it; <see cref="CommitState.Unknown"/> when
    /// its <c>accepted</c> metadata is <c>"false"</c>), and <c>SUBMISSION_ALREADY_IN_FLIGHT</c> is
    /// <see cref="CommitState.Unknown"/>. A 2xx answer whose body the client cannot
    /// decode raises <see cref="TransportStatus.UndecodableBody"/> with <see cref="CommitState.Committed"/>: the
    /// command took effect, so do not resubmit it.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<TransactionResult> ExecuteSubmissionAndWaitForTransactionAsync(
        SignedSubmission submission,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves the preferred package for each of <paramref name="requirements"/>: the highest version
    /// that every participant hosting the requirement's parties has vetted.
    /// </summary>
    /// <param name="requirements">The package names to resolve, each with the parties that must have vetted it.</param>
    /// <param name="synchronizerId">
    /// The synchronizer whose topology state the vetting is resolved against, or <see langword="null"/>
    /// to resolve against every synchronizer the participant is connected to.
    /// </param>
    /// <param name="vettingValidAt">
    /// The time to compute vetting validity at, or <see langword="null"/> for the participant's current time.
    /// </param>
    /// <param name="timeout">Per-call deadline overriding the client's configured request timeout.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <exception cref="ArgumentNullException"><paramref name="requirements"/> is <see langword="null"/>, thrown synchronously at the call.</exception>
    /// <exception cref="LedgerOperationException">
    /// The call failed: the participant could not be reached or did not answer within the deadline, rejected the
    /// call, or answered with a body the client could not decode. A read changes nothing, so
    /// <see cref="LedgerOperationException.CommitState"/> is always <see cref="CommitState.NotCommitted"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<PreferredPackages> GetPreferredPackagesAsync(
        IEnumerable<PackageVettingRequirement> requirements,
        SynchronizerId? synchronizerId = null,
        DateTimeOffset? vettingValidAt = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);
}
