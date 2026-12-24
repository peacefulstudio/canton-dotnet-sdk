// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Kernel.Results;
using Canton.Ledger.Kernel.Trees;
using Canton.Ledger.Kernel.Wire;
using Com.Daml.Ledger.Api.V2;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using ChoiceName = Daml.Runtime.Commands.ChoiceName;
using RuntimeExerciseCommand = Daml.Runtime.Commands.ExerciseCommand;
using ProtoCreatedEvent = Com.Daml.Ledger.Api.V2.CreatedEvent;
using ProtoExercisedEvent = Com.Daml.Ledger.Api.V2.ExercisedEvent;
using RuntimeExercisedEvent = Daml.Runtime.Contracts.ExercisedEvent;
using RuntimeIdentifier = Daml.Runtime.Data.Identifier;

namespace Canton.Ledger.Grpc.Client;

internal static class GrpcTransactionResultProjector
{
    public static TransactionResult Project(SubmitAndWaitForTransactionResponse response)
    {
        var transaction = response.Transaction
            ?? throw MalformedResponse.WithDetail(
                "Server returned a successful response but no Transaction was present.");
        return Project(transaction);
    }

    public static TransactionResult Project(Transaction transaction)
    {
        var createdContracts = new List<CreatedContract>();
        var archivedContractIds = new List<string>();
        var exercisedEvents = new List<RuntimeExercisedEvent>();

        foreach (var evt in transaction.Events)
        {
            switch (evt.EventCase)
            {
                case Event.EventOneofCase.Created:
                    createdContracts.Add(ToCreatedContract(evt.Created));
                    break;
                case Event.EventOneofCase.Archived:
                    LedgerWireConversions.RequireNonBlankIdentifiers(evt.Archived);
                    archivedContractIds.Add(MalformedResponse.RequireContractId(evt.Archived.ContractId, "an archived event"));
                    break;
                case Event.EventOneofCase.Exercised:
                    exercisedEvents.Add(ToRuntimeExercisedEvent(evt.Exercised));
                    break;
            }
        }

        return new TransactionResult(
            transaction.UpdateId,
            LedgerWireConversions.ToLedgerOffset(transaction.Offset),
            EquatableArray.Create(createdContracts),
            EquatableArray.Create(archivedContractIds),
            LedgerWireConversions.ToCommandId(transaction.CommandId))
        {
            ExercisedEvents = EquatableArray.Create(exercisedEvents),
            PaidTrafficCost = transaction.HasPaidTrafficCost ? transaction.PaidTrafficCost : null,
        };
    }

    public static TransactionResult ProjectAcsDelta(Transaction transaction)
    {
        var createdInAcsDelta = transaction.Events
            .Where(evt => evt.EventCase == Event.EventOneofCase.Created && evt.Created.AcsDelta)
            .Select(evt => evt.Created.ContractId)
            .ToHashSet(StringComparer.Ordinal);
        var exercisedInAcsDelta = transaction.Events
            .Where(evt => evt.EventCase == Event.EventOneofCase.Exercised && evt.Exercised.AcsDelta)
            .Select(evt => evt.Exercised.ContractId)
            .ToHashSet(StringComparer.Ordinal);

        return AcsDeltaView.Of(Project(transaction), createdInAcsDelta, exercisedInAcsDelta);
    }

    private static CreatedContract ToCreatedContract(ProtoCreatedEvent created)
    {
        LedgerWireConversions.RequireNonBlankIdentifiers(created);
        var templateId = created.TemplateId
            ?? throw MalformedResponse.MissingRequiredField(
                $"CreatedEvent for contract '{created.ContractId}' has no template_id");
        var createArguments = created.CreateArguments
            ?? throw MalformedResponse.MissingRequiredField(
                $"CreatedEvent for contract '{created.ContractId}' has no create_arguments");
        var runtimeTemplateId = LedgerWireConversions.ToRuntimeIdentifier(templateId);
        var nodeId = MalformedResponse.RequireNonNegative(created.NodeId, "the node id of a created event");
        return new CreatedContract(
            TreeShape.EventIdOf(nodeId),
            MalformedResponse.RequireContractId(created.ContractId, "a created event"),
            runtimeTemplateId,
            GrpcValueDecoder.ToDamlRecord(createArguments),
            LedgerWireConversions.ToPartyList(created.WitnessParties),
            LedgerWireConversions.ToPartyList(created.Signatories),
            LedgerWireConversions.ToPartyList(created.Observers),
            ContractKey: LedgerWireConversions.ContractKeyOf(created, runtimeTemplateId),
            CreatedAt: GrpcValueDecoder.ToCreatedAt(created))
        {
            InterfaceIds = ToInterfaceIds(created),
            PackageName = created.PackageName,
            NodeId = nodeId,
        };
    }

    public static ExerciseOutcome<ContractId<TMarker>> ProjectToContractId<TMarker>(
        ExerciseOutcome<TransactionResult> outcome)
        where TMarker : IDamlType =>
        TransactionResultFolds.Project(
            outcome,
            result => TransactionResultFolds.ToCreatedContractId<TMarker>(result, GrpcMarkerMatcher<TMarker>.Matches));

    public static ExerciseOutcome<TResult> ProjectChoiceResult<TResult>(
        ExerciseOutcome<TransactionResult> outcome, RuntimeExerciseCommand command) =>
        TransactionResultFolds.Project(
            outcome,
            result => TransactionResultFolds.ToChoiceResult<TResult>(result, command));

    private static EquatableArray<RuntimeIdentifier> ToInterfaceIds(ProtoCreatedEvent created)
    {
        if (created.InterfaceViews.Count == 0)
        {
            return [];
        }

        var interfaceIds = new List<RuntimeIdentifier>(created.InterfaceViews.Count);
        foreach (var view in created.InterfaceViews)
        {
            var interfaceId = view.InterfaceId
                ?? throw MalformedResponse.MissingRequiredField(
                    $"an interface view on CreatedEvent for contract '{created.ContractId}' has no interface_id");
            interfaceIds.Add(LedgerWireConversions.ToRuntimeIdentifier(interfaceId));
        }
        return EquatableArray.Create(interfaceIds);
    }

    internal static Value RequireChoiceArgument(ProtoExercisedEvent exercised) =>
        exercised.ChoiceArgument
        ?? throw MalformedResponse.MissingRequiredField(
            $"ExercisedEvent for contract '{exercised.ContractId}' has no choice_argument");

    internal static Value RequireExerciseResult(ProtoExercisedEvent exercised) =>
        exercised.ExerciseResult
        ?? throw MalformedResponse.MissingRequiredField(
            $"ExercisedEvent for contract '{exercised.ContractId}' has no exercise_result");

    internal static ChoiceName RequireChoiceName(ProtoExercisedEvent exercised) =>
        string.IsNullOrWhiteSpace(exercised.Choice)
            ? throw MalformedResponse.MissingRequiredField(
                $"ExercisedEvent for contract '{exercised.ContractId}' has no choice")
            : new ChoiceName(exercised.Choice);

    private static RuntimeExercisedEvent ToRuntimeExercisedEvent(ProtoExercisedEvent exercised)
    {
        LedgerWireConversions.RequireNonBlankIdentifiers(exercised);
        var templateId = exercised.TemplateId
            ?? throw MalformedResponse.MissingRequiredField(
                $"ExercisedEvent for contract '{exercised.ContractId}' has no template_id");
        var choiceName = RequireChoiceName(exercised);
        var argument = GrpcValueDecoder.ToDamlValue(RequireChoiceArgument(exercised));
        var result = GrpcValueDecoder.ToDamlValue(RequireExerciseResult(exercised));
        var interfaceId = exercised.InterfaceId is null
            ? null
            : LedgerWireConversions.ToRuntimeIdentifier(exercised.InterfaceId);
        return new RuntimeExercisedEvent(
            MalformedResponse.RequireContractId(exercised.ContractId, "an exercised event"),
            LedgerWireConversions.ToRuntimeIdentifier(templateId),
            interfaceId,
            choiceName,
            argument,
            result,
            exercised.Consuming,
            LedgerWireConversions.ToPartyList(exercised.ActingParties),
            LedgerWireConversions.ToPartyList(exercised.WitnessParties))
        {
            PackageName = exercised.PackageName,
            NodeId = MalformedResponse.RequireNonNegative(exercised.NodeId, "the node id of an exercised event"),
            LastDescendantNodeId = MalformedResponse.RequireNonNegative(
                exercised.LastDescendantNodeId, "the last descendant node id of an exercised event"),
        };
    }
}
