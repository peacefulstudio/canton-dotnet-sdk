// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Kernel.Results;
using Canton.Ledger.Kernel.Trees;
using Canton.Ledger.Kernel.Wire;
using Daml.Runtime;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using RuntimeIdentifier = Daml.Runtime.Data.Identifier;
using WireCreatedEvent = Canton.Ledger.Rest.Client.Raw.CreatedEvent;
using WireExercisedEvent = Canton.Ledger.Rest.Client.Raw.ExercisedEvent;
using WireIdentifier = Canton.Ledger.Rest.Client.Raw.Identifier;
using WireTransaction = Canton.Ledger.Rest.Client.Raw.Transaction;

namespace Canton.Ledger.Rest.Client;

/// <summary>
/// Projects a decoded wire <see cref="WireTransaction"/> into the transport-neutral
/// <see cref="TransactionResult"/>, and projects a <see cref="TransactionResult"/> outcome further
/// into a created contract id or a typed choice result. The outcome folds live in
/// <see cref="TransactionResultFolds"/>, which the gRPC transport's
/// <c>GrpcTransactionResultProjector</c> calls with its own marker matcher and the same choice
/// name, so both transports fold an outcome the same way — including reporting a choice return
/// that decodes to <c>null</c> as <c>None</c> — and differ only in wire vocabulary.
/// </summary>
internal static class RestTransactionResultProjector
{
    public static TransactionResult Project(WireTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        var createdContracts = new List<CreatedContract>();
        var archivedContractIds = new List<string>();
        var exercisedEvents = new List<ExercisedEvent>();

        foreach (var evt in transaction.Events ?? [])
        {
            if (evt?.CreatedEvent is { } created)
            {
                createdContracts.Add(ToCreatedContract(created));
            }
            else if (evt?.ArchivedEvent is { } archived)
            {
                RestWireConversions.RequireNonBlankIdentifiers(archived);
                archivedContractIds.Add(MalformedResponse.RequireContractId(archived.ContractId, "an archived event"));
            }
            else if (evt?.ExercisedEvent is { } exercised)
            {
                exercisedEvents.Add(ToExercisedEvent(exercised));
            }
        }

        return new TransactionResult(
            transaction.UpdateId,
            LedgerOffset.At(RestWireConversions.ParseOffset(transaction.Offset)),
            EquatableArray.Create(createdContracts),
            EquatableArray.Create(archivedContractIds),
            ToCommandId(transaction.CommandId))
        {
            ExercisedEvents = EquatableArray.Create(exercisedEvents),
            PaidTrafficCost = RestWireConversions.ToPaidTrafficCost(transaction.PaidTrafficCost),
        };
    }

    public static TransactionResult ProjectAcsDelta(WireTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        var events = transaction.Events ?? [];
        var createdInAcsDelta = events
            .Where(evt => evt?.CreatedEvent is { AcsDelta: true })
            .Select(evt => evt.CreatedEvent.ContractId)
            .ToHashSet(StringComparer.Ordinal);
        var exercisedInAcsDelta = events
            .Where(evt => evt?.ExercisedEvent is { AcsDelta: true })
            .Select(evt => evt.ExercisedEvent.ContractId)
            .ToHashSet(StringComparer.Ordinal);

        return AcsDeltaView.Of(Project(transaction), createdInAcsDelta, exercisedInAcsDelta);
    }

    public static ExerciseOutcome<ContractId<TTemplate>> ProjectToContractId<TTemplate>(
        ExerciseOutcome<TransactionResult> outcome)
        where TTemplate : ITemplate =>
        TransactionResultFolds.Project(
            outcome,
            result => TransactionResultFolds.ToCreatedContractId<TTemplate>(
                result, RestMarkerMatcher<TTemplate>.MatchesContract));

    public static ExerciseOutcome<TResult> ProjectChoiceResult<TResult>(
        ExerciseOutcome<TransactionResult> outcome, ExerciseCommand command) =>
        TransactionResultFolds.Project(
            outcome,
            result => TransactionResultFolds.ToChoiceResult<TResult>(result, command));

    private static CommandId? ToCommandId(string? commandId) =>
        string.IsNullOrEmpty(commandId) ? null : MalformedResponse.Decoding(commandId, ToNamedCommandId);

    private static CommandId ToNamedCommandId(string commandId) => (CommandId)commandId;

    private static CreatedContract ToCreatedContract(WireCreatedEvent created)
    {
        RestWireConversions.RequireNonBlankIdentifiers(created);
        var templateId = created.TemplateId
            ?? throw MalformedResponse.MissingRequiredField(
                $"CreatedEvent for contract '{created.ContractId}' has no templateId");
        var nodeId = created.NodeId
            ?? throw MalformedResponse.MissingRequiredField(
                $"CreatedEvent for contract '{created.ContractId}' has no nodeId");
        var runtimeTemplateId = ToRuntimeIdentifier(templateId);
        MalformedResponse.RequireNonNegative(nodeId, "the node id of a created event");
        var payload = RestPayloadDecoder.CreatePayloadOf(created, runtimeTemplateId);

        return new CreatedContract(
            TreeShape.EventIdOf(nodeId),
            MalformedResponse.RequireContractId(created.ContractId, "a created event"),
            runtimeTemplateId,
            payload.Arguments,
            RestWireConversions.ToPartyList(created.WitnessParties),
            RestWireConversions.ToPartyList(created.Signatories),
            RestWireConversions.ToPartyList(created.Observers),
            ContractKey: RestPayloadDecoder.ContractKeyOf(created, runtimeTemplateId),
            CreatedAt: created.CreatedAt)
        {
            InterfaceIds = ToInterfaceIds(created),
            UndecodedPayload = payload.Undecoded,
            PackageName = created.PackageName,
            NodeId = nodeId,
        };
    }

    private static EquatableArray<RuntimeIdentifier> ToInterfaceIds(WireCreatedEvent created)
    {
        if (created.InterfaceViews is not { Count: > 0 } views)
        {
            return [];
        }

        var interfaceIds = new List<RuntimeIdentifier>(views.Count);
        foreach (var view in views)
        {
            var interfaceId = view?.InterfaceId
                ?? throw MalformedResponse.MissingRequiredField(
                    $"an interface view on CreatedEvent for contract '{created.ContractId}' has no interfaceId");
            interfaceIds.Add(ToRuntimeIdentifier(interfaceId));
        }
        return EquatableArray.Create(interfaceIds);
    }

    private static ExercisedEvent ToExercisedEvent(WireExercisedEvent exercised)
    {
        RestWireConversions.RequireNonBlankIdentifiers(exercised);
        var templateId = exercised.TemplateId
            ?? throw MalformedResponse.MissingRequiredField(
                $"ExercisedEvent for contract '{exercised.ContractId}' has no templateId");
        var runtimeTemplateId = ToRuntimeIdentifier(templateId);
        var payloads = RestPayloadDecoder.ExercisePayloadsOf(exercised, runtimeTemplateId);
        var interfaceId = exercised.InterfaceId is null ? null : ToRuntimeIdentifier(exercised.InterfaceId);

        return new ExercisedEvent(
            MalformedResponse.RequireContractId(exercised.ContractId, "an exercised event"),
            runtimeTemplateId,
            interfaceId,
            new ChoiceName(exercised.Choice),
            payloads.Argument,
            payloads.Result,
            exercised.Consuming ?? false,
            RestWireConversions.ToPartyList(exercised.ActingParties),
            RestWireConversions.ToPartyList(exercised.WitnessParties))
        {
            PackageName = exercised.PackageName,
            NodeId = MalformedResponse.RequireNonNegative(exercised.NodeId, "the node id of an exercised event"),
            LastDescendantNodeId = MalformedResponse.RequireNonNegative(
                exercised.LastDescendantNodeId, "the last descendant node id of an exercised event"),
        };
    }

    private static RuntimeIdentifier ToRuntimeIdentifier(WireIdentifier identifier) =>
        RestWireConversions.ToRuntimeIdentifier(identifier);
}
