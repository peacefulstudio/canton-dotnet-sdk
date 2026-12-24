// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Streams;
using Canton.Ledger.Kernel.Telemetry;
using Canton.Ledger.Kernel.Wire;
using Com.Daml.Ledger.Api.V2;
using Daml.Ledger.Abstractions;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Daml.Runtime.Streams;
using Grpc.Core;
using Microsoft.Extensions.Logging;
using RuntimeCommands = Daml.Runtime.Commands;

namespace Canton.Ledger.Grpc.Client;

internal sealed partial class SubmissionClient
{
    private readonly LedgerCallInvoker _invoker;
    private readonly CommandService.CommandServiceClient _commandService;
    private readonly CommandSubmissionService.CommandSubmissionServiceClient _commandSubmissionService;
    private readonly LedgerClientOptions _options;
    private readonly ILogger _logger;
    private readonly Func<long, RuntimeCommands.SubmitterInfo, IReadOnlyList<DamlTypeDescriptor>, CancellationToken, Task<Transaction>> _readTransactionAtOffset;
    private readonly GrpcCommandBuilder _commandBuilder;

    internal SubmissionClient(
        LedgerCallInvoker invoker,
        CommandService.CommandServiceClient commandService,
        CommandSubmissionService.CommandSubmissionServiceClient commandSubmissionService,
        GrpcCommandBuilder commandBuilder,
        LedgerClientOptions options,
        ILogger logger,
        Func<long, RuntimeCommands.SubmitterInfo, IReadOnlyList<DamlTypeDescriptor>, CancellationToken, Task<Transaction>> readTransactionAtOffset)
    {
        _invoker = invoker;
        _commandService = commandService;
        _commandSubmissionService = commandSubmissionService;
        _commandBuilder = commandBuilder;
        _options = options;
        _logger = logger.RedactingExceptionsUnless(options.EmitPartyAndContractSpanTags);
        _readTransactionAtOffset = readTransactionAtOffset;
    }

    internal Task<ExerciseOutcome<TResult>> TryExerciseAsync<TResult>(
        RuntimeCommands.ExerciseCommand command,
        RuntimeCommands.SubmitterInfo submitter,
        string? workflowId = null,
        RuntimeCommands.CommandId? commandId = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        _invoker.ExecuteOutcomeTracedAsync<SubmissionClient, ExerciseOutcome<TResult>>(
            LedgerCallKind.EffectAppliedWrite,
            LedgerCallInvoker.Source,
            new ServerCall(CommandService.Descriptor, "SubmitAndWaitForTransaction"),
            async (activity, token) =>
            {
                var submission = NewExerciseSubmission(activity, command, submitter, workflowId, commandId);

                var transactionFormat = GrpcSubscribeRequestBuilder.BuildTransactionFormat(submitter);

                var commands = _commandBuilder.BuildCommands(submission);
                var outcome = await TrySubmitCoreAsync(
                    commands, transactionFormat, submitter, [], GrpcTransactionResultProjector.Project,
                    timeout, token).ConfigureAwait(false);

                LogChoiceExerciseOutcome(outcome, command);

                return GrpcTransactionResultProjector.ProjectChoiceResult<TResult>(outcome, command)
                    .WithOperation(LedgerOperation.Of(command));
            },
            RecordOutcome,
            cancellationToken);

    internal Task<SubmitAndWaitResult> SubmitAndWaitAsync(
        RuntimeCommands.CommandsSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        _invoker.ExecuteTracedAsync<SubmissionClient, SubmitAndWaitResult>(
            LedgerCallKind.EffectAppliedWrite,
            LedgerCallInvoker.Source,
            CommandService.Descriptor,
            "SubmitAndWait",
            async (_, token) =>
            {
                var commands = _commandBuilder.BuildCommands(submission);
                ResponseReceipt.RecordCommandId(commands.CommandId);
                var response = await SubmitAndWaitCoreAsync(commands, timeout, token).ConfigureAwait(false);
                return new SubmitAndWaitResult(
                    (RuntimeCommands.CommandId)commands.CommandId,
                    response.UpdateId,
                    LedgerWireConversions.ToLedgerOffset(response.CompletionOffset));
            },
            cancellationToken,
            configureActivity: activity => activity.SetCommandTags(submission, _options.EmitPartyAndContractSpanTags));

    internal Task<RuntimeCommands.CommandId> SubmitAsync(
        RuntimeCommands.CommandsSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        _invoker.ExecuteTracedAsync<SubmissionClient, RuntimeCommands.CommandId>(
            LedgerCallKind.AcceptedOnlyWrite,
            LedgerCallInvoker.Source,
            CommandSubmissionService.Descriptor,
            "Submit",
            async (_, token) =>
            {
                var commands = _commandBuilder.BuildCommands(submission);
                ResponseReceipt.RecordCommandId(commands.CommandId);
                LogFireSubmit(_logger, commands.CommandId, submission.Commands.Count);

                var request = new SubmitRequest { Commands = commands };
                await _invoker.InvokeAsync(
                    (headers, deadline, callToken) =>
                        _commandSubmissionService.SubmitAsync(request, headers, deadline, callToken),
                    token,
                    timeout).ConfigureAwait(false);

                return (RuntimeCommands.CommandId)commands.CommandId;
            },
            cancellationToken,
            configureActivity: activity => activity.SetCommandTags(submission, _options.EmitPartyAndContractSpanTags));

    internal Task<RuntimeCommands.CommandId> SubmitReassignmentAsync(
        ReassignmentSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        _invoker.ExecuteTracedAsync<SubmissionClient, RuntimeCommands.CommandId>(
            LedgerCallKind.AcceptedOnlyWrite,
            LedgerCallInvoker.Source,
            CommandSubmissionService.Descriptor,
            "SubmitReassignment",
            async (_, token) =>
            {
                var commands = _commandBuilder.BuildReassignmentCommands(submission);
                ResponseReceipt.RecordCommandId(commands.CommandId);
                LogFireReassignment(_logger, commands.CommandId, submission.Command.GetType().Name);

                var request = new SubmitReassignmentRequest { ReassignmentCommands = commands };
                await _invoker.InvokeAsync(
                    (headers, deadline, callToken) =>
                        _commandSubmissionService.SubmitReassignmentAsync(request, headers, deadline, callToken),
                    token,
                    timeout).ConfigureAwait(false);

                return (RuntimeCommands.CommandId)commands.CommandId;
            },
            cancellationToken);

    internal Task<ExerciseOutcome<ContractStreamEvent<T>>> TrySubmitAndWaitForReassignmentAsync<T>(
        ReassignmentSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T> =>
        _invoker.ExecuteOutcomeTracedAsync<SubmissionClient, ExerciseOutcome<ContractStreamEvent<T>>>(
            LedgerCallKind.EffectAppliedWrite,
            LedgerCallInvoker.Source,
            new ServerCall(CommandService.Descriptor, "SubmitAndWaitForReassignment"),
            async (_, token) =>
            {
                var commands = _commandBuilder.BuildReassignmentCommands(submission);
                var outcome = await AwaitReassignmentAsync<T>(submission, commands, timeout, token).ConfigureAwait(false);
                return outcome.WithCommandId(commands.CommandId);
            },
            RecordOutcome,
            cancellationToken);

    private async Task<ExerciseOutcome<ContractStreamEvent<T>>> AwaitReassignmentAsync<T>(
        ReassignmentSubmission submission,
        ReassignmentCommands commands,
        TimeSpan? timeout,
        CancellationToken token)
        where T : ITemplate, IDamlRecord<T>
    {
        LogAwaitReassignment(_logger, commands.CommandId, submission.Command.GetType().Name);

        var submitter = new RuntimeCommands.SubmitterInfo(
            new HashSet<Daml.Runtime.Data.Party> { submission.Submitter }, new HashSet<Daml.Runtime.Data.Party>());
        var eventFormat = GrpcSubscribeRequestBuilder.BuildReassignmentEventFormat(
            submitter, GrpcMarkerMatcher<T>.StreamFilterIdentifier(), GrpcMarkerMatcher<T>.IsInterface);

        var request = new SubmitAndWaitForReassignmentRequest
        {
            ReassignmentCommands = commands,
            EventFormat = eventFormat,
        };

        try
        {
            var response = await _invoker.InvokeAsync(
                (headers, deadline, callToken) =>
                    _commandService.SubmitAndWaitForReassignmentAsync(request, headers, deadline, callToken),
                token,
                timeout).ConfigureAwait(false);

            ContractStreamEvent<T> projected;
            try
            {
                projected = ProjectReassignmentResult<T>(response);
            }
            catch (Exception decodeFailure) when (StreamEventClassifier.IsNotCancellation(decodeFailure))
            {
                LogReassignmentResponseUndecodable(_logger, decodeFailure);
                return RpcCallEnding.CommittedUndecodable(
                        $"Could not decode the reassignment in the ledger response: {decodeFailure.Message}",
                        decodeFailure,
                        response.Reassignment?.UpdateId)
                    .ToOutcome<ContractStreamEvent<T>>();
            }

            return new ExerciseOutcome<ContractStreamEvent<T>>.One(projected);
        }
        catch (RpcException ex) when (CallerCancellation.Signals(ex, token))
        {
            throw CallerCancellation.AsOperationCanceled(ex, token);
        }
        catch (TokenAcquisitionException tokenFailure)
        {
            return new LedgerCallEnding.NeverSent(tokenFailure).ToOutcome<ContractStreamEvent<T>>();
        }
        catch (RpcException ex) when (RpcCallEnding.OversizedMessage(ex, _options) is { } tooLarge)
        {
            LogSubmitFailed(ex);
            return tooLarge.ToOutcome<ContractStreamEvent<T>>();
        }
        catch (RpcException ex)
        {
            LogSubmitFailed(ex);
            return RpcCallEnding.SubmissionRejected(ex, afterRetry: ResponseReceipt.CurrentCallRetried).ToOutcome<ContractStreamEvent<T>>();
        }
    }

    private static ContractStreamEvent<T> ProjectReassignmentResult<T>(SubmitAndWaitForReassignmentResponse response)
        where T : ITemplate, IDamlRecord<T>
    {
        var projected = GrpcContractStreamProjector.ProjectReassignmentEvents<T>(response.Reassignment).ToList();
        return projected.FirstOrDefault(e => e is ContractStreamEvent<T>.Assigned or ContractStreamEvent<T>.Unassigned)
            ?? projected.FirstOrDefault()
            ?? new ContractStreamEvent<T>.Unclassified(
                LedgerOffset.At(response.Reassignment.Offset), UnclassifiedKind.EmptyReassignment);
    }

    internal Task<ExerciseOutcome<TransactionResult>> TrySubmitAndWaitForTransactionAsync(
        RuntimeCommands.CommandsSubmission submission,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        _invoker.ExecuteOutcomeTracedAsync<SubmissionClient, ExerciseOutcome<TransactionResult>>(
            LedgerCallKind.EffectAppliedWrite,
            LedgerCallInvoker.Source,
            new ServerCall(CommandService.Descriptor, "SubmitAndWaitForTransaction"),
            (_, token) =>
            {
                LogSubmittingCommands(_logger, submission.Commands.Count);

                var commands = _commandBuilder.BuildCommands(submission);
                var submitter = SubmitterFrom(submission);
                return TrySubmitCoreAsync(
                    commands,
                    submitter is { } actingSubmitter
                        ? GrpcSubscribeRequestBuilder.BuildTransactionFormat(actingSubmitter, submission.InterfaceViewRequests)
                        : null,
                    submitter,
                    submission.InterfaceViewRequests,
                    transaction => GrpcTransactionResultProjector.ProjectAcsDelta(transaction)
                        .WithRequestedInterfaces(submission.InterfaceViewRequests),
                    timeout,
                    token);
            },
            RecordOutcome,
            cancellationToken,
            configureActivity: activity => activity.SetCommandTags(submission, _options.EmitPartyAndContractSpanTags));

    internal Task<ExerciseOutcome<TransactionTree>> TrySubmitAndWaitForTransactionTreeAsync(
        RuntimeCommands.CommandsSubmission submission,
        RuntimeCommands.SubmitterInfo submitter,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        _invoker.ExecuteOutcomeTracedAsync<SubmissionClient, ExerciseOutcome<TransactionTree>>(
            LedgerCallKind.EffectAppliedWrite,
            LedgerCallInvoker.Source,
            new ServerCall(CommandService.Descriptor, "SubmitAndWaitForTransaction"),
            (_, token) =>
            {
                LogSubmittingCommands(_logger, submission.Commands.Count);

                var commands = _commandBuilder.BuildCommands(submission.WithSubmitter(submitter));
                return TrySubmitCoreAsync(
                    commands,
                    GrpcSubscribeRequestBuilder.BuildTransactionFormat(submitter),
                    submitter,
                    [],
                    GrpcTransactionTreeProjector.Project,
                    timeout,
                    token);
            },
            RecordOutcome,
            cancellationToken,
            configureActivity: activity =>
            {
                activity.SetCommandTags(submission, _options.EmitPartyAndContractSpanTags);
                activity.SetSubmitterTags(submitter, _options);
            });

    internal Task<ExerciseOutcome<ContractId<TTemplate>>> TryCreateAsync<TTemplate>(
        TTemplate payload,
        RuntimeCommands.SubmitterInfo submitter,
        string? workflowId = null,
        RuntimeCommands.CommandId? commandId = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        where TTemplate : ITemplate =>
        _invoker.ExecuteOutcomeTracedAsync<SubmissionClient, ExerciseOutcome<ContractId<TTemplate>>>(
            LedgerCallKind.EffectAppliedWrite,
            LedgerCallInvoker.Source,
            serverCall: null,
            async (_, token) =>
            {
                var createCommand = RuntimeCommands.CreateCommand.For(payload);
                var submission = NewSubmission(
                    createCommand, submitter, workflowId ?? $"create-{typeof(TTemplate).Name.ToLowerInvariant()}", commandId);

                LogCreatingContract(_logger, typeof(TTemplate).Name);

                var outcome = await TrySubmitAndWaitForTransactionAsync(submission, timeout, token).ConfigureAwait(false);
                return GrpcTransactionResultProjector.ProjectToContractId<TTemplate>(outcome)
                    .WithOperation(LedgerOperation.Creating(TTemplate.TemplateId));
            },
            LedgerCallInvoker.RecordNothing,
            cancellationToken,
            configureActivity: activity =>
            {
                activity.SetDamlType<TTemplate>();
                activity.SetSubmitterTags(submitter, _options);
            },
            activityKind: ActivityKind.Internal);

    private async Task<ExerciseOutcome<TProjection>> TrySubmitCoreAsync<TProjection>(
        Commands commands,
        TransactionFormat? transactionFormat,
        RuntimeCommands.SubmitterInfo? submitter,
        IReadOnlyList<DamlTypeDescriptor> interfaceViews,
        Func<Transaction, TProjection> project,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        var outcome = await SendSubmissionAsync(
            commands, transactionFormat, submitter, interfaceViews, project, timeout, cancellationToken).ConfigureAwait(false);
        return outcome.WithCommandId(commands.CommandId);
    }

    private async Task<ExerciseOutcome<TProjection>> SendSubmissionAsync<TProjection>(
        Commands commands,
        TransactionFormat? transactionFormat,
        RuntimeCommands.SubmitterInfo? submitter,
        IReadOnlyList<DamlTypeDescriptor> interfaceViews,
        Func<Transaction, TProjection> project,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        var request = new SubmitAndWaitForTransactionRequest { Commands = commands };
        if (transactionFormat is not null)
        {
            request.TransactionFormat = transactionFormat;
        }

        try
        {
            var response = await _invoker.InvokeAsync(
                (headers, deadline, token) =>
                    _commandService.SubmitAndWaitForTransactionAsync(request, headers, deadline, token),
                cancellationToken,
                timeout).ConfigureAwait(false);

            Transaction transaction;
            TProjection projected;
            try
            {
                transaction = response.Transaction
                    ?? throw MalformedResponse.WithDetail(
                        "Server returned a successful response but no Transaction was present.");
                projected = project(transaction);
            }
            catch (Exception decodeFailure) when (StreamEventClassifier.IsNotCancellation(decodeFailure))
            {
                LogTransactionResponseUndecodable(_logger, decodeFailure);
                return RpcCallEnding.CommittedUndecodable(
                        $"The command committed, but its transaction could not be decoded: {decodeFailure.Message}",
                        decodeFailure,
                        response.Transaction?.UpdateId)
                    .ToOutcome<TProjection>();
            }

            if (_logger.IsEnabled(LogLevel.Information))
            {
                var (createdCount, archivedCount) = CountCreatedAndArchived(transaction);
                LogTransactionCompleted(_logger, transaction.UpdateId, createdCount, archivedCount);
            }
            return new ExerciseOutcome<TProjection>.One(projected);
        }
        catch (RpcException ex) when (CallerCancellation.Signals(ex, cancellationToken))
        {
            throw CallerCancellation.AsOperationCanceled(ex, cancellationToken);
        }
        catch (TokenAcquisitionException tokenFailure)
        {
            return new LedgerCallEnding.NeverSent(tokenFailure).ToOutcome<TProjection>();
        }
        catch (RpcException ex) when (RpcCallEnding.OversizedMessage(ex, _options) is { } tooLarge)
        {
            LogSubmitFailed(ex);
            return tooLarge.ToOutcome<TProjection>();
        }
        catch (RpcException ex)
        {
            LogSubmitFailed(ex);
            var ending = RpcCallEnding.SubmissionRejected(ex, afterRetry: ResponseReceipt.CurrentCallRetried);
            var outcome = ending.ToOutcome<TProjection>();
            var verdict = ending.ToRetriedDuplicateVerdict();
            return verdict is RetriedDuplicateVerdict.NotARetriedDuplicate
                ? outcome
                : await ResolveRetriedDuplicateAsync(
                    commands.CommandId,
                    submitter,
                    interfaceViews,
                    verdict,
                    outcome,
                    project,
                    cancellationToken).ConfigureAwait(false);
        }
    }

    private static (int CreatedCount, int ArchivedCount) CountCreatedAndArchived(Transaction transaction)
    {
        var createdCount = 0;
        var archivedCount = 0;
        foreach (var evt in transaction.Events)
        {
            if (evt.EventCase == Event.EventOneofCase.Created)
            {
                createdCount++;
            }
            else if (ArchivesItsContract(evt))
            {
                archivedCount++;
            }
        }
        return (createdCount, archivedCount);
    }

    private static bool ArchivesItsContract(Event evt) => evt.EventCase switch
    {
        Event.EventOneofCase.Archived => true,
        Event.EventOneofCase.Exercised => evt.Exercised.Consuming,
        _ => false,
    };

    private void LogChoiceExerciseOutcome(
        ExerciseOutcome<TransactionResult> outcome, RuntimeCommands.ExerciseCommand command)
    {
        if (outcome is ExerciseOutcome<TransactionResult>.One)
        {
            LogChoiceExercised(_logger, command.Choice);
            if (_options.EmitPartyAndContractSpanTags)
            {
                LogChoiceExercisedOn(_logger, command.Choice, command.ContractId);
            }

            return;
        }

        LogChoiceExerciseFailed(_logger, command.Choice);
    }

    private void LogSubmitFailed(RpcException failure)
    {
        LogSubmitFailed(_logger, failure.StatusCode);
        if (_options.EmitPartyAndContractSpanTags)
        {
            LogSubmitFailureDetail(_logger, failure.StatusCode, failure.Status.Detail);
        }
    }

    private void RecordOutcome<T>(Activity? activity, ExerciseOutcome<T> outcome)
    {
        switch (outcome)
        {
            case ExerciseOutcome<T>.DamlError damlError:
                activity.RecordDamlError(damlError.ErrorId);
                activity.SetDamlErrorTags(
                    damlError.ErrorId, damlError.Category, damlError.Metadata, _options.EmitPartyAndContractSpanTags);
                break;
            case ExerciseOutcome<T>.InfraError infraError:
                activity.RecordInfraError(infraError.Status, _options.StatusDescriptionOf(infraError.Status, infraError.Message));
                break;
            case ExerciseOutcome<T>.CommittedUndecodable undecodable:
                activity.RecordCommittedUndecodable(_options.StatusDescriptionOfCommittedUndecodable(undecodable.Message));
                break;
            case ExerciseOutcome<T>.One:
            case ExerciseOutcome<T>.None:
            case ExerciseOutcome<T>.Many:
                break;
        }
    }

    private async Task<ExerciseOutcome<TProjection>> ResolveRetriedDuplicateAsync<TProjection>(
        string commandId,
        RuntimeCommands.SubmitterInfo? submitter,
        IReadOnlyList<DamlTypeDescriptor> interfaceViews,
        RetriedDuplicateVerdict verdict,
        ExerciseOutcome<TProjection> duplicateError,
        Func<Transaction, TProjection> project,
        CancellationToken cancellationToken)
    {
        if (submitter is not { } dedupReader
            || verdict is not RetriedDuplicateVerdict.CommittedAt { CompletionOffset: var completionOffset })
        {
            LogRetriedDuplicateUnresolved(_logger, commandId);
            return duplicateError;
        }

        try
        {
            var transaction = await _readTransactionAtOffset(completionOffset, dedupReader, interfaceViews, cancellationToken).ConfigureAwait(false);
            if (transaction.CommandId != commandId)
            {
                LogRetriedDuplicateOfAnotherCommand(_logger, commandId, completionOffset);
                return duplicateError;
            }

            var projected = project(transaction);
            LogRetriedDuplicateResolved(_logger, commandId, completionOffset);
            return new ExerciseOutcome<TProjection>.One(projected);
        }
        catch (RpcException pointReadFailure)
        {
            LogRetriedDuplicatePointReadFailed(_logger, commandId, completionOffset, pointReadFailure.StatusCode);
            return duplicateError;
        }
        catch (Exception unprojectableUpdate) when (StreamEventClassifier.IsNotCancellation(unprojectableUpdate))
        {
            LogRetriedDuplicateNotProjectable(_logger, commandId, completionOffset);
            if (_options.EmitPartyAndContractSpanTags)
            {
                LogRetriedDuplicateNotProjectableDetail(_logger, commandId, completionOffset, unprojectableUpdate.Message, unprojectableUpdate);
            }

            return duplicateError;
        }
    }

    private async Task<SubmitAndWaitResponse> SubmitAndWaitCoreAsync(
        Commands commands,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        var request = new SubmitAndWaitRequest { Commands = commands };

        return await _invoker.InvokeAsync(
            (headers, deadline, token) => _commandService.SubmitAndWaitAsync(request, headers, deadline, token),
            cancellationToken,
            timeout).ConfigureAwait(false);
    }

    private static RuntimeCommands.SubmitterInfo? SubmitterFrom(RuntimeCommands.CommandsSubmission submission) =>
        submission.ActAs is { Count: > 0 } actAs
            ? new RuntimeCommands.SubmitterInfo(actAs.ToHashSet(), submission.ReadAs?.ToHashSet())
            : null;

    private static RuntimeCommands.CommandsSubmission NewSubmission(
        RuntimeCommands.ICommand command,
        RuntimeCommands.SubmitterInfo submitter,
        string workflowId,
        RuntimeCommands.CommandId? commandId) =>
        RuntimeCommands.CommandsSubmission.Single(command)
            .WithSubmitter(submitter)
            .WithCommandId(commandId ?? MintedCommandId())
            .WithWorkflowId(new RuntimeCommands.WorkflowId(workflowId));

    private static RuntimeCommands.CommandId MintedCommandId() => RuntimeCommands.IdMinting.MintCommandId();

    private RuntimeCommands.CommandsSubmission NewExerciseSubmission(
        Activity? activity,
        RuntimeCommands.ExerciseCommand command,
        RuntimeCommands.SubmitterInfo submitter,
        string? workflowId,
        RuntimeCommands.CommandId? commandId)
    {
        var submission = NewSubmission(
            command, submitter, workflowId ?? $"exercise-{command.Choice.Value.ToLowerInvariant()}", commandId);
        activity.SetCommandTags(submission, _options.EmitPartyAndContractSpanTags);
        activity.SetSubmitterTags(submitter, _options);
        if (_options.EmitPartyAndContractSpanTags)
        {
            LogExercisingChoice(_logger, command.Choice, command.ContractId);
        }
        else
        {
            LogExercisingChoice(_logger, command.Choice);
        }

        return submission;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Creating contract {TemplateType}")]
    private static partial void LogCreatingContract(ILogger logger, string templateType);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Exercising choice {Choice}")]
    private static partial void LogExercisingChoice(ILogger logger, RuntimeCommands.ChoiceName choice);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Exercising choice {Choice} on {ContractId}")]
    private static partial void LogExercisingChoice(ILogger logger, RuntimeCommands.ChoiceName choice, ContractId contractId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Choice exercised: {Choice}")]
    private static partial void LogChoiceExercised(ILogger logger, RuntimeCommands.ChoiceName choice);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Choice exercised: {Choice} on {ContractId}")]
    private static partial void LogChoiceExercisedOn(ILogger logger, RuntimeCommands.ChoiceName choice, ContractId contractId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to exercise choice {Choice}")]
    private static partial void LogChoiceExerciseFailed(ILogger logger, RuntimeCommands.ChoiceName choice);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Fire submit of {CommandCount} commands (command_id {CommandId})")]
    private static partial void LogFireSubmit(ILogger logger, string commandId, int commandCount);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Submitting {CommandCount} commands")]
    private static partial void LogSubmittingCommands(ILogger logger, int commandCount);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Fire reassignment submit of {ReassignmentCommandType} (command_id {CommandId})")]
    private static partial void LogFireReassignment(ILogger logger, string commandId, string reassignmentCommandType);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Submitting reassignment {ReassignmentCommandType} and awaiting completion (command_id {CommandId})")]
    private static partial void LogAwaitReassignment(ILogger logger, string commandId, string reassignmentCommandType);

    [LoggerMessage(Level = LogLevel.Error, Message = "SubmitAndWaitForReassignment succeeded but the reassignment in the response could not be decoded — surfaced as an InfraError outcome")]
    private static partial void LogReassignmentResponseUndecodable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Transaction completed: {UpdateId}, Created: {CreatedCount}, Archived: {ArchivedCount}")]
    private static partial void LogTransactionCompleted(ILogger logger, string updateId, int createdCount, int archivedCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Submit failed: {StatusCode}")]
    private static partial void LogSubmitFailed(ILogger logger, StatusCode statusCode);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Submit failure detail: {StatusCode} — {Detail}")]
    private static partial void LogSubmitFailureDetail(ILogger logger, StatusCode statusCode, string? detail);

    [LoggerMessage(Level = LogLevel.Error, Message = "SubmitAndWaitForTransaction succeeded but the transaction in the response could not be decoded — surfaced as an InfraError outcome")]
    private static partial void LogTransactionResponseUndecodable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retried submission {CommandId} was rejected as DUPLICATE_COMMAND because the first attempt already committed; resolved the committed transaction at completion offset {CompletionOffset} and surfaced it as success")]
    private static partial void LogRetriedDuplicateResolved(ILogger logger, string commandId, long completionOffset);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Retried submission {CommandId} was rejected as DUPLICATE_COMMAND — the original submission succeeded — but the rejection carried no usable completion_offset to resolve the committed transaction; surfacing the DUPLICATE_COMMAND error")]
    private static partial void LogRetriedDuplicateUnresolved(ILogger logger, string commandId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Retried submission {CommandId} was rejected as DUPLICATE_COMMAND — the original submission succeeded — but the transaction at completion offset {CompletionOffset} was not recorded for this command id; surfacing the DUPLICATE_COMMAND error")]
    private static partial void LogRetriedDuplicateOfAnotherCommand(ILogger logger, string commandId, long completionOffset);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Retried submission {CommandId} was rejected as DUPLICATE_COMMAND — the original submission succeeded — but the point read at completion offset {CompletionOffset} failed with {StatusCode}; surfacing the DUPLICATE_COMMAND error")]
    private static partial void LogRetriedDuplicatePointReadFailed(ILogger logger, string commandId, long completionOffset, StatusCode statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Retried submission {CommandId} was rejected as DUPLICATE_COMMAND — the original submission succeeded — but the update at completion offset {CompletionOffset} could not be projected as a transaction; surfacing the DUPLICATE_COMMAND error")]
    private static partial void LogRetriedDuplicateNotProjectable(ILogger logger, string commandId, long completionOffset);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Retried submission {CommandId} could not be projected at completion offset {CompletionOffset} ({Detail})")]
    private static partial void LogRetriedDuplicateNotProjectableDetail(ILogger logger, string commandId, long completionOffset, string detail, Exception exception);
}
