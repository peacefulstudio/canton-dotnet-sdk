// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Com.Daml.Ledger.Api.V2;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using AwesomeAssertions;
using Xunit;
using ProtoArchivedEvent = Com.Daml.Ledger.Api.V2.ArchivedEvent;
using ProtoCreatedEvent = Com.Daml.Ledger.Api.V2.CreatedEvent;
using ProtoExercisedEvent = Com.Daml.Ledger.Api.V2.ExercisedEvent;
using ProtoIdentifier = Com.Daml.Ledger.Api.V2.Identifier;
using ProtoRecord = Com.Daml.Ledger.Api.V2.Record;
using ProtoValue = Com.Daml.Ledger.Api.V2.Value;
using RuntimeCommands = Daml.Runtime.Commands;
using RuntimeIdentifier = Daml.Runtime.Data.Identifier;

namespace Canton.Ledger.Grpc.Client.Tests;

public class GrpcTransactionResultProjectorTests
{
    [Fact]
    public void Project_throws_when_response_Transaction_is_null()
    {
        var responseWithNoTransaction = new SubmitAndWaitForTransactionResponse();

        var act = () => GrpcTransactionResultProjector.Project(responseWithNoTransaction);

        act.Should().ThrowExactly<MalformedResponseException>()
            .WithMessage("Malformed response from ledger: Server returned a successful response but no Transaction was present.");
    }

    public static TheoryData<Event, string> EventsMissingRequiredFields => new()
    {
        {
            new Event { Created = new ProtoCreatedEvent { ContractId = "00noTemplateId", CreateArguments = new ProtoRecord() } },
            "Malformed response from ledger*template_id*"
        },
        {
            new Event
            {
                Created = new ProtoCreatedEvent
                {
                    ContractId = "00noCreateArguments",
                    PackageName = "token-impl",
                    TemplateId = new ProtoIdentifier { PackageId = "impl-pkg", ModuleName = "Token.Holding", EntityName = "Holding" },
                },
            },
            "Malformed response from ledger*create_arguments*"
        },
        {
            CreatedEventWithInterfaceViewMissingInterfaceId(),
            "Malformed response from ledger*interface_id*"
        },
        {
            new Event { Exercised = new ProtoExercisedEvent { ContractId = "00noTemplateIdExercised", Choice = "Accept" } },
            "Malformed response from ledger*template_id*"
        },
    };

    private static Event CreatedEventWithInterfaceViewMissingInterfaceId()
    {
        var created = new ProtoCreatedEvent
        {
            ContractId = "00noViewInterfaceId",
            PackageName = "token-impl",
            TemplateId = new ProtoIdentifier { PackageId = "impl-pkg", ModuleName = "Token.Holding", EntityName = "Holding" },
            CreateArguments = new ProtoRecord(),
        };
        created.InterfaceViews.Add(new InterfaceView());
        return new Event { Created = created };
    }

    [Theory]
    [MemberData(nameof(EventsMissingRequiredFields))]
    public void Project_throws_descriptive_malformed_response_error_when_event_misses_required_field(
        Event malformedEvent, string expectedMessage)
    {
        var transaction = new Transaction { UpdateId = "u-malformed", Offset = 1L };
        transaction.Events.Add(malformedEvent);

        var act = () => GrpcTransactionResultProjector.Project(
            new SubmitAndWaitForTransactionResponse { Transaction = transaction });

        act.Should().Throw<InvalidOperationException>().WithMessage(expectedMessage);
    }

    [Fact]
    public void Project_pins_the_cross_transport_malformed_response_wording()
    {
        var transaction = new Transaction { UpdateId = "u-malformed", Offset = 1L };
        transaction.Events.Add(new Event
        {
            Created = new ProtoCreatedEvent { ContractId = "00noTemplateId", CreateArguments = new ProtoRecord() },
        });

        var act = () => GrpcTransactionResultProjector.Project(
            new SubmitAndWaitForTransactionResponse { Transaction = transaction });

        act.Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Be(
                "Malformed response from ledger: CreatedEvent for contract '00noTemplateId' has no template_id, "
                + "though the Ledger API marks the field as required.");
    }

    [Fact]
    public void Project_populates_InterfaceIds_from_interface_views()
    {
        var created = new ProtoCreatedEvent
        {
            ContractId = "00holding",
            PackageName = "token-impl",
            TemplateId = new ProtoIdentifier { PackageId = "impl-pkg", ModuleName = "Token.Holding", EntityName = "Holding" },
            CreateArguments = new ProtoRecord(),
        };
        created.InterfaceViews.Add(new InterfaceView
        {
            InterfaceId = new ProtoIdentifier { PackageId = "iface-pkg", ModuleName = "Token.Api", EntityName = "IHolding" },
        });

        var result = GrpcTransactionResultProjector.Project(ResponseWith(created));

        var contract = result.CreatedContracts.Should().ContainSingle().Subject;
        contract.InterfaceIds.Should().ContainSingle();
        contract.InterfaceIds[0].ModuleName.Should().Be("Token.Api");
        contract.InterfaceIds[0].EntityName.Should().Be("IHolding");
    }

    [Fact]
    public void Project_yields_empty_InterfaceIds_when_no_interface_views()
    {
        var created = new ProtoCreatedEvent
        {
            ContractId = "00plain",
            PackageName = "token-impl",
            TemplateId = new ProtoIdentifier { PackageId = "impl-pkg", ModuleName = "Token.Holding", EntityName = "Holding" },
            CreateArguments = new ProtoRecord(),
        };

        var result = GrpcTransactionResultProjector.Project(ResponseWith(created));

        result.CreatedContracts.Should().ContainSingle()
            .Which.InterfaceIds.Should().BeEmpty();
    }

    [Fact]
    public void ProjectToContractId_returns_None_for_interface_marker_when_the_view_is_of_another_package_id_because_interfaces_are_not_upgradeable()
    {
        var created = new ProtoCreatedEvent
        {
            ContractId = "00holding",
            PackageName = "token-impl",
            TemplateId = new ProtoIdentifier { PackageId = "impl-pkg-2", ModuleName = "Token.Holding", EntityName = "Holding" },
            CreateArguments = new ProtoRecord(),
        };
        created.InterfaceViews.Add(new InterfaceView
        {
            InterfaceId = new ProtoIdentifier { PackageId = "other-iface-pkg", ModuleName = "Token.Api", EntityName = "IHolding" },
        });
        var transactionResult = GrpcTransactionResultProjector.Project(ResponseWith(created));

        var outcome = GrpcTransactionResultProjector.ProjectToContractId<IHolding>(
            new ExerciseOutcome<TransactionResult>.One(transactionResult));

        outcome.Should().BeOfType<ExerciseOutcome<ContractId<IHolding>>.None>();
    }

    [Fact]
    public void ProjectToContractId_returns_None_for_interface_marker_when_no_matching_view()
    {
        var created = new ProtoCreatedEvent
        {
            ContractId = "00plain",
            PackageName = "token-impl",
            TemplateId = new ProtoIdentifier { PackageId = "impl-pkg", ModuleName = "Token.Holding", EntityName = "Holding" },
            CreateArguments = new ProtoRecord(),
        };
        var transactionResult = GrpcTransactionResultProjector.Project(ResponseWith(created));

        var outcome = GrpcTransactionResultProjector.ProjectToContractId<IHolding>(
            new ExerciseOutcome<TransactionResult>.One(transactionResult));

        outcome.Should().BeOfType<ExerciseOutcome<ContractId<IHolding>>.None>();
    }

    [Fact]
    public void ProjectToContractId_throws_when_marker_is_neither_ITemplate_nor_IDamlInterface()
    {
        var created = new ProtoCreatedEvent
        {
            ContractId = "00bare",
            PackageName = "token-impl",
            TemplateId = new ProtoIdentifier { PackageId = "impl-pkg", ModuleName = "Token.Holding", EntityName = "Holding" },
            CreateArguments = new ProtoRecord(),
        };
        var transactionResult = GrpcTransactionResultProjector.Project(ResponseWith(created));

        var act = () => GrpcTransactionResultProjector.ProjectToContractId<BareDamlType>(
            new ExerciseOutcome<TransactionResult>.One(transactionResult));

        act.Should().Throw<TypeInitializationException>()
            .WithInnerException<InvalidOperationException>()
            .WithMessage("*is neither IDamlInterface nor ITemplate*");
    }

    private static SubmitAndWaitForTransactionResponse ResponseWith(ProtoCreatedEvent created)
    {
        var transaction = new Transaction { UpdateId = "u-iface", Offset = 1L };
        transaction.Events.Add(new Event { Created = created });
        return new SubmitAndWaitForTransactionResponse { Transaction = transaction };
    }

    [Fact]
    public void Project_leaves_the_projected_key_hash_null_when_the_wire_carries_no_contract_key_hash()
    {
        var created = new ProtoCreatedEvent
        {
            ContractId = "00keyedWithoutHash",
            PackageName = "token-impl",
            TemplateId = new ProtoIdentifier { PackageId = "impl-pkg", ModuleName = "Token.Holding", EntityName = "Holding" },
            CreateArguments = new ProtoRecord(),
            ContractKey = new ProtoValue { Text = "the-key" },
        };

        var result = GrpcTransactionResultProjector.Project(ResponseWith(created));

        var contract = result.CreatedContracts.Should().ContainSingle().Subject;
        contract.ContractKey.Should().NotBeNull();
        contract.ContractKey!.KeyHash.Should().BeNull();
    }

    [Fact]
    public void Project_still_accepts_a_transaction_the_wire_carried_no_command_id_on()
    {
        var transaction = new Transaction { UpdateId = "update-1", Offset = 42L };

        var act = () => GrpcTransactionResultProjector.Project(
            new SubmitAndWaitForTransactionResponse { Transaction = transaction });

        act.Should().NotThrow(
                "Transaction.command_id is optional on the wire and is absent for everyone except the "
                + "submitting party, so the transaction path must keep tolerating its absence")
            .Which.CommandId.Should().BeNull();
    }

    internal sealed record IHolding : IDamlInterface
    {
        public static RuntimeIdentifier InterfaceId { get; } = new("iface-pkg", "Token.Api", "IHolding");
        public static string PackageId => "iface-pkg";
        public static string PackageName => "token-api";
        public static Version PackageVersion { get; } = new(0, 1, 0);
        public static DamlTypeDescriptor DamlTypeId { get; } = new(InterfaceId, DamlTypeKind.Interface, PackageName);

        public DamlRecord ToRecord() => DamlRecord.Create();
    }

    internal sealed record BareDamlType : IDamlType
    {
        public static DamlTypeDescriptor DamlTypeId =>
            throw new NotSupportedException(
                "BareDamlType is a degenerate test double: it implements IDamlType but is neither a template nor an interface.");
    }

    [Fact]
    public void Project_throws_a_malformed_response_for_an_exercised_event_without_a_choice_argument()
    {
        var exercised = ExercisedWithUnitPayloads();
        exercised.ChoiceArgument = null;

        var act = () => GrpcTransactionResultProjector.Project(TransactionWith(exercised));

        act.Should().Throw<MalformedResponseException>().Which.Message.Should().Be(
            "Malformed response from ledger: ExercisedEvent for contract '00holding' has no choice_argument, though the Ledger API marks the field as required.");
    }

    [Fact]
    public void Project_throws_a_malformed_response_for_an_exercised_event_without_an_exercise_result()
    {
        var exercised = ExercisedWithUnitPayloads();
        exercised.ExerciseResult = null;

        var act = () => GrpcTransactionResultProjector.Project(TransactionWith(exercised));

        act.Should().Throw<MalformedResponseException>().Which.Message.Should().Be(
            "Malformed response from ledger: ExercisedEvent for contract '00holding' has no exercise_result, though the Ledger API marks the field as required.");
    }

    [Fact]
    public void Project_throws_a_malformed_response_when_an_exercised_event_has_no_choice()
    {
        var exercised = ExercisedWithUnitPayloads();
        exercised.Choice = "";

        var act = () => GrpcTransactionResultProjector.Project(TransactionWith(exercised));

        act.Should().Throw<MalformedResponseException>().Which.Message.Should().Be(
            "Malformed response from ledger: ExercisedEvent for contract '00holding' has no choice, though the Ledger API marks the field as required.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Project_throws_a_malformed_response_for_a_created_event_with_a_blank_contract_id(string contractId)
    {
        var transaction = new Transaction { UpdateId = "u-blank-created", Offset = 1L };
        transaction.Events.Add(new Event
        {
            Created = new ProtoCreatedEvent
            {
                ContractId = contractId,
                TemplateId = new ProtoIdentifier { PackageId = "impl-pkg", ModuleName = "Token.Holding", EntityName = "Holding" },
                CreateArguments = new ProtoRecord(),
            },
        });

        var act = () => GrpcTransactionResultProjector.Project(
            new SubmitAndWaitForTransactionResponse { Transaction = transaction });

        act.Should().Throw<MalformedResponseException>().Which.Message.Should().Be(
            "Malformed response from ledger: a created event has no contract_id, though the Ledger API marks the field as required.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Project_throws_a_malformed_response_for_an_exercised_event_with_a_blank_contract_id(string contractId)
    {
        var exercised = ExercisedWithUnitPayloads();
        exercised.ContractId = contractId;

        var act = () => GrpcTransactionResultProjector.Project(TransactionWith(exercised));

        act.Should().Throw<MalformedResponseException>().Which.Message.Should().Be(
            "Malformed response from ledger: an exercised event has no contract_id, though the Ledger API marks the field as required.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Project_throws_a_malformed_response_for_an_archived_event_with_a_blank_contract_id(string contractId)
    {
        var transaction = new Transaction { UpdateId = "u-blank-archived", Offset = 1L };
        transaction.Events.Add(new Event { Archived = new ProtoArchivedEvent { ContractId = "00kept" } });
        transaction.Events.Add(new Event { Archived = new ProtoArchivedEvent { ContractId = contractId } });

        var act = () => GrpcTransactionResultProjector.Project(transaction);

        act.Should().Throw<MalformedResponseException>().Which.Message.Should().Be(
            "Malformed response from ledger: an archived event has no contract_id, though the Ledger API marks the field as required.");
    }

    [Fact]
    public void Project_collects_the_contract_ids_of_archived_events()
    {
        var transaction = new Transaction { UpdateId = "u-archived", Offset = 1L };
        transaction.Events.Add(new Event { Archived = new ProtoArchivedEvent { ContractId = "00first" } });
        transaction.Events.Add(new Event { Archived = new ProtoArchivedEvent { ContractId = "00second" } });

        var result = GrpcTransactionResultProjector.Project(transaction);

        result.ArchivedContractIds.Should().Equal("00first", "00second");
    }

    [Fact]
    public void Project_carries_the_node_id_and_last_descendant_node_id_of_an_exercised_event()
    {
        var exercised = ExercisedWithUnitPayloads();
        exercised.NodeId = 3;
        exercised.LastDescendantNodeId = 7;

        var result = GrpcTransactionResultProjector.Project(TransactionWith(exercised));

        var projected = result.ExercisedEvents.Should().ContainSingle().Subject;
        projected.NodeId.Should().Be(3);
        projected.LastDescendantNodeId.Should().Be(7);
    }

    [Fact]
    public void Project_carries_the_node_id_of_a_created_event()
    {
        var created = new ProtoCreatedEvent
        {
            NodeId = 4,
            ContractId = "00created",
            PackageName = "token-impl",
            TemplateId = new ProtoIdentifier { PackageId = "impl-pkg", ModuleName = "Token.Holding", EntityName = "Holding" },
            CreateArguments = new ProtoRecord(),
        };

        var result = GrpcTransactionResultProjector.Project(ResponseWith(created));

        result.CreatedContracts.Should().ContainSingle().Which.NodeId.Should().Be(4);
    }

    [Fact]
    public void ExerciseResult_on_a_projected_transaction_whose_Numeric_return_overflows_decimal_throws_a_committed_LedgerOperationException()
    {
        var exercised = new ProtoExercisedEvent
        {
            ContractId = "00factory",
            PackageName = "richtypes-h07285b495f9e",
            TemplateId = new ProtoIdentifier
            {
                PackageId = "3acb9f11503a1c56db40eb057c7f630247329f66bde28d381d31955a1b334a2c",
                ModuleName = "SubmitShapes",
                EntityName = "EphemeralFactory",
            },
            Choice = "Churn",
            ChoiceArgument = new ProtoValue { Unit = new Google.Protobuf.WellKnownTypes.Empty() },
            ExerciseResult = new ProtoValue { Numeric = "12345678901234567890.1234567891" },
        };
        var result = GrpcTransactionResultProjector.Project(TransactionWith(exercised));

        var act = () => result.ExerciseResult<decimal>("Churn");

        var thrown = act.Should().Throw<Daml.Ledger.Abstractions.LedgerOperationException>().Which;
        thrown.CommitState.Should().Be(Daml.Ledger.Abstractions.CommitState.Committed);
        thrown.UpdateId.Should().Be("u-exercised");
        thrown.InnerException.Should().BeOfType<OverflowException>();
    }

    private static ProtoExercisedEvent ExercisedWithUnitPayloads() => new()
    {
        ContractId = "00holding",
        PackageName = "token-impl",
        TemplateId = new ProtoIdentifier { PackageId = "impl-pkg", ModuleName = "Token.Holding", EntityName = "Holding" },
        Choice = "Archive",
        ChoiceArgument = new Com.Daml.Ledger.Api.V2.Value { Unit = new Google.Protobuf.WellKnownTypes.Empty() },
        ExerciseResult = new Com.Daml.Ledger.Api.V2.Value { Unit = new Google.Protobuf.WellKnownTypes.Empty() },
    };

    private static Transaction TransactionWith(ProtoExercisedEvent exercised)
    {
        var transaction = new Transaction { UpdateId = "u-exercised", Offset = 1L };
        transaction.Events.Add(new Event { Exercised = exercised });
        return transaction;
    }
}
