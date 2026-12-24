// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Testing.Helpers;
using Com.Daml.Ledger.Api.V2;
using Daml.Runtime.Streams;
using Google.Rpc;
using Microsoft.Extensions.Logging;
using Xunit;
using ProtoArchivedEvent = Com.Daml.Ledger.Api.V2.ArchivedEvent;
using ProtoCreatedEvent = Com.Daml.Ledger.Api.V2.CreatedEvent;
using ProtoExercisedEvent = Com.Daml.Ledger.Api.V2.ExercisedEvent;
using ProtoIdentifier = Com.Daml.Ledger.Api.V2.Identifier;
using ProtoRecord = Com.Daml.Ledger.Api.V2.Record;
using ProtoValue = Com.Daml.Ledger.Api.V2.Value;
using InterfaceEvent = Daml.Runtime.Streams.InterfaceStreamEvent<
    Canton.Ledger.Testing.Helpers.InterfaceMarker, Canton.Ledger.Testing.Helpers.InterfaceMarkerView>;

namespace Canton.Ledger.Grpc.Client.Tests;

public sealed class GrpcContractStreamProjectorParityTests : ContractStreamProjectorParityTests
{
    private const long UnsetOffset = 0L;

    private const long MalformedOffset = -1L;

    protected override Task<IReadOnlyList<ContractStreamEvent<TemplateMarker>>> ProjectActiveContractEntryAsync(
        ActiveContractScenario scenario)
    {
        var response = BuildResponse(scenario);
        IReadOnlyList<ContractStreamEvent<TemplateMarker>> projected =
            GrpcContractStreamProjector.ProjectActiveContractEntry<TemplateMarker>(response, logger: null, SnapshotOffsetOf(scenario)).ToList();
        return Task.FromResult(projected);
    }

    protected override Task<IReadOnlyList<ContractStreamEvent<TemplateMarker>>> ProjectActiveContractEntryAsync(
        ActiveContractScenario scenario, ILogger logger)
    {
        var response = BuildResponse(scenario);
        IReadOnlyList<ContractStreamEvent<TemplateMarker>> projected =
            GrpcContractStreamProjector.ProjectActiveContractEntry<TemplateMarker>(response, logger, SnapshotOffsetOf(scenario)).ToList();
        return Task.FromResult(projected);
    }

    protected override Task<IReadOnlyList<InterfaceStreamEvent<InterfaceMarker, InterfaceMarkerView>>> ProjectActiveContractEntryAsInterfaceAsync(
        ActiveContractScenario scenario)
    {
        var response = BuildResponse(scenario);
        IReadOnlyList<InterfaceStreamEvent<InterfaceMarker, InterfaceMarkerView>> projected =
            GrpcInterfaceStreamProjector.ProjectActiveContractEntry<InterfaceMarker, InterfaceMarkerView>(response, logger: null, SnapshotOffsetOf(scenario)).ToList();
        return Task.FromResult(projected);
    }

    protected override Task<IReadOnlyList<ContractStreamEvent<TemplateMarker>>> ProjectTransactionEventsAsync(
        TransactionEventScenario scenario)
    {
        IReadOnlyList<ContractStreamEvent<TemplateMarker>> projected = GrpcContractStreamProjector
            .ProjectTransactionEvents<TemplateMarker>(BuildTransaction(scenario)).ToList();
        return Task.FromResult(projected);
    }

    protected override Task<IReadOnlyList<ContractStreamEvent<TemplateMarker>>> ProjectReassignmentEventsAsync(
        ReassignmentEventScenario scenario)
    {
        IReadOnlyList<ContractStreamEvent<TemplateMarker>> projected = GrpcContractStreamProjector
            .ProjectReassignmentEvents<TemplateMarker>(BuildReassignment(scenario)).ToList();
        return Task.FromResult(projected);
    }

    protected override Task<IReadOnlyList<InterfaceEvent>> ProjectTransactionEventsAsInterfaceAsync(
        TransactionEventScenario scenario, ILogger logger)
    {
        IReadOnlyList<InterfaceEvent> projected = GrpcInterfaceStreamProjector
            .ProjectTransactionEvents<InterfaceMarker, InterfaceMarkerView>(BuildTransaction(scenario), logger).ToList();
        return Task.FromResult(projected);
    }

    protected override Task<IReadOnlyList<InterfaceEvent>> ProjectReassignmentEventsAsInterfaceAsync(
        ReassignmentEventScenario scenario, ILogger logger)
    {
        IReadOnlyList<InterfaceEvent> projected = GrpcInterfaceStreamProjector
            .ProjectReassignmentEvents<InterfaceMarker, InterfaceMarkerView>(BuildReassignment(scenario), logger).ToList();
        return Task.FromResult(projected);
    }

    protected override Task<IReadOnlyList<ContractStreamEvent<InterfaceKindTemplateMarker>>> ProjectTransactionEventsAsInterfaceKindTemplateAsync(
        TransactionEventScenario scenario)
    {
        IReadOnlyList<ContractStreamEvent<InterfaceKindTemplateMarker>> projected = GrpcContractStreamProjector
            .ProjectTransactionEvents<InterfaceKindTemplateMarker>(BuildTransaction(scenario)).ToList();
        return Task.FromResult(projected);
    }

    protected override Task<IReadOnlyList<ContractStreamEvent<TemplateMarker>>> ProjectMalformedCheckpointAsync(
        ILogger logger)
    {
        var response = new GetUpdatesResponse { OffsetCheckpoint = new OffsetCheckpoint { Offset = MalformedOffset } };
        IReadOnlyList<ContractStreamEvent<TemplateMarker>> projected =
            GrpcContractStreamProjector.ProjectUpdate<TemplateMarker>(response, logger).ToList();
        return Task.FromResult(projected);
    }

    [Fact]
    public async Task ProjectTransactionEvents_surfaces_an_event_whose_template_package_id_is_empty_as_Unclassified_DecodeFailure_and_carries_on()
    {
        var projected = await ProjectTransactionEventsAsync(new TransactionEventScenario
        {
            Event = TransactionEventShape.Created,
            TemplatePackageId = string.Empty,
            FollowedByMatchingCreated = true,
        });

        projected.Should().HaveCount(2);
        projected[0].Should().BeOfType<ContractStreamEvent<TemplateMarker>.Unclassified>()
            .Which.Kind.Should().Be(UnclassifiedKind.DecodeFailure);
        projected[1].Should().BeOfType<ContractStreamEvent<TemplateMarker>.Created>();
    }

    private static Daml.Runtime.LedgerOffset? SnapshotOffsetOf(ActiveContractScenario scenario) =>
        scenario.SnapshotOffset is { } offset ? Daml.Runtime.LedgerOffset.At(offset) : null;

    private static Transaction BuildTransaction(TransactionEventScenario scenario)
    {
        var transaction = new Transaction
        {
            Offset = scenario.MalformedUpdateOffset ? MalformedOffset : TransactionEventScenario.TransactionOffset,
            SynchronizerId = scenario.Synchronizer ?? string.Empty,
        };
        transaction.Events.Add(BuildTransactionEvent(scenario));
        if (scenario.FollowedByMatchingCreated)
        {
            transaction.Events.Add(new Event
            {
                Created = MatchingCreatedEvent(
                    ActiveContractScenario.MatchingEntityName,
                    TransactionEventScenario.TrailingEventOffset,
                    interfaceView: scenario.InterfaceView),
            });
        }
        return transaction;
    }

    private static Event BuildTransactionEvent(TransactionEventScenario scenario)
    {
        var templateId = scenario.OmitTemplateId
            ? null
            : TemplateIdFor(scenario.EntityName, scenario.TemplatePackageId, scenario.BlankComponent);
        var eventOffset = scenario.OmitEventOffset ? UnsetOffset : TransactionEventScenario.EventOffset;
        return scenario.Event switch
        {
            TransactionEventShape.Created => new Event
            {
                Created = MatchingCreatedEvent(
                    scenario.EntityName,
                    eventOffset,
                    scenario.OmitTemplateId,
                    scenario.InterfaceView,
                    scenario.OmitCreateArguments,
                    scenario.OmitContractId,
                    scenario.TemplatePackageId,
                    scenario.BlankComponent),
            },
            TransactionEventShape.Archived => new Event
            {
                Archived = WithImplementedInterfaces(
                    new ProtoArchivedEvent
                    {
                        ContractId = ContractIdOf(scenario.OmitContractId),
                        TemplateId = templateId,
                        PackageName = ActiveContractScenario.PackageName,
                        Offset = eventOffset,
                    },
                    scenario.ImplementsSubscribedInterface,
                    scenario.BlankComponent),
            },
            TransactionEventShape.Exercised => new Event
            {
                Exercised = WithImplementedInterfaces(
                    new ProtoExercisedEvent
                    {
                        ContractId = ContractIdOf(scenario.OmitContractId),
                        TemplateId = templateId,
                        PackageName = ActiveContractScenario.PackageName,
                        Choice = TransactionEventScenario.ChoiceName,
                        ChoiceArgument = new ProtoValue { Text = TransactionEventScenario.ChoiceArgumentValue },
                        ExerciseResult = new ProtoValue { Text = TransactionEventScenario.ExerciseResultValue },
                        Consuming = true,
                        Offset = eventOffset,
                        InterfaceId = scenario.BlankComponent == BlankIdentifierComponent.ExercisedInterfacePackageId
                            ? InterfaceIdOf(BlankIdentifierComponentRendering.Blank)
                            : null,
                    },
                    scenario.ImplementsSubscribedInterface,
                    scenario.BlankComponent),
            },
            TransactionEventShape.Empty => new Event(),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
    }

    private static ProtoArchivedEvent WithImplementedInterfaces(
        ProtoArchivedEvent archived, bool implementsSubscribedInterface, BlankIdentifierComponent blank)
    {
        archived.WitnessParties.AddRange(WitnessParties);
        if (implementsSubscribedInterface)
        {
            archived.ImplementedInterfaces.Add(ImplementedInterfaceIdOf(blank));
        }
        return archived;
    }

    private static ProtoExercisedEvent WithImplementedInterfaces(
        ProtoExercisedEvent exercised, bool implementsSubscribedInterface, BlankIdentifierComponent blank)
    {
        exercised.WitnessParties.AddRange(WitnessParties);
        if (implementsSubscribedInterface)
        {
            exercised.ImplementedInterfaces.Add(ImplementedInterfaceIdOf(blank));
        }
        return exercised;
    }

    private static ProtoIdentifier ImplementedInterfaceIdOf(BlankIdentifierComponent blank) =>
        InterfaceIdOf(blank.Render(BlankIdentifierComponent.ImplementedInterfacePackageId, ActiveContractScenario.InterfacePackageId));

    private static string[] WitnessParties =>
        [ActiveContractScenario.FirstWitnessParty, ActiveContractScenario.SecondWitnessParty];

    private static Reassignment BuildReassignment(ReassignmentEventScenario scenario)
    {
        var reassignment = new Reassignment
        {
            Offset = scenario.MalformedUpdateOffset ? MalformedOffset : ReassignmentEventScenario.ReassignmentOffset,
        };
        reassignment.Events.Add(BuildReassignmentEvent(scenario));
        if (scenario.FollowedByMatchingUnassigned)
        {
            reassignment.Events.Add(new ReassignmentEvent
            {
                Unassigned = BuildUnassignedEvent(
                    new ReassignmentEventScenario { Event = ReassignmentEventShape.Unassigned },
                    ReassignmentEventScenario.TrailingEventOffset),
            });
        }
        return reassignment;
    }

    private static ReassignmentEvent BuildReassignmentEvent(ReassignmentEventScenario scenario)
    {
        var eventOffset = scenario.OmitEventOffset ? UnsetOffset : ReassignmentEventScenario.EventOffset;
        return scenario.Event switch
        {
            ReassignmentEventShape.Assigned => new ReassignmentEvent
            {
                Assigned = new AssignedEvent
                {
                    Source = scenario.Source ?? string.Empty,
                    Target = scenario.Target ?? string.Empty,
                    ReassignmentId = ReassignmentEventScenario.ReassignmentId,
                    ReassignmentCounter = scenario.ReassignmentCounterOnWire,
                    CreatedEvent = scenario.OmitCreatedEvent
                        ? null
                        : MatchingCreatedEvent(
                            scenario.EntityName,
                            eventOffset,
                            scenario.OmitTemplateId,
                            scenario.InterfaceView,
                            scenario.OmitCreateArguments,
                            scenario.OmitContractId,
                            blank: scenario.BlankComponent),
                },
            },
            ReassignmentEventShape.Unassigned => new ReassignmentEvent
            {
                Unassigned = BuildUnassignedEvent(scenario, eventOffset),
            },
            ReassignmentEventShape.Empty => new ReassignmentEvent(),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
    }

    private static UnassignedEvent BuildUnassignedEvent(ReassignmentEventScenario scenario, long offset)
    {
        var unassigned = new UnassignedEvent
        {
            ContractId = ContractIdOf(scenario.OmitContractId),
            TemplateId = scenario.OmitTemplateId
                ? null
                : TemplateIdFor(scenario.EntityName, ActiveContractScenario.DefaultTemplatePackageId, scenario.BlankComponent),
            PackageName = ActiveContractScenario.PackageName,
            Source = scenario.Source ?? string.Empty,
            Target = scenario.Target ?? string.Empty,
            Offset = offset,
            ReassignmentId = ReassignmentEventScenario.ReassignmentId,
            ReassignmentCounter = scenario.ReassignmentCounterOnWire,
        };
        unassigned.WitnessParties.AddRange(WitnessParties);
        return unassigned;
    }

    private static ProtoCreatedEvent MatchingCreatedEvent(
        string entityName,
        long offset,
        bool omitTemplateId = false,
        InterfaceViewRendering interfaceView = InterfaceViewRendering.None,
        bool omitCreateArguments = false,
        bool omitContractId = false,
        string templatePackageId = ActiveContractScenario.DefaultTemplatePackageId,
        BlankIdentifierComponent blank = BlankIdentifierComponent.None)
    {
        var created = new ProtoCreatedEvent
        {
            ContractId = ContractIdOf(omitContractId),
            TemplateId = omitTemplateId ? null : TemplateIdFor(entityName, templatePackageId, blank),
            PackageName = ActiveContractScenario.PackageName,
            CreateArguments = omitCreateArguments ? null : PayloadRecord(ActiveContractScenario.CreateArgumentValue),
            ContractKey = new ProtoValue { Party = ActiveContractScenario.ContractKeyParty },
            ContractKeyHash = Google.Protobuf.ByteString.FromBase64(ActiveContractScenario.ContractKeyHashBase64),
            Offset = offset,
        };
        created.WitnessParties.AddRange(WitnessParties);
        if (BuildInterfaceView(interfaceView, blank) is { } view)
        {
            created.InterfaceViews.Add(view);
        }
        return created;
    }

    private static string ContractIdOf(bool omit) => omit ? string.Empty : ActiveContractScenario.ContractId;

    private static ProtoIdentifier TemplateIdFor(
        string entityName,
        string packageId = ActiveContractScenario.DefaultTemplatePackageId,
        BlankIdentifierComponent blank = BlankIdentifierComponent.None) => new()
    {
        PackageId = blank.Render(BlankIdentifierComponent.TemplatePackageId, packageId),
        ModuleName = blank.Render(BlankIdentifierComponent.TemplateModuleName, ActiveContractScenario.ModuleName),
        EntityName = blank.Render(BlankIdentifierComponent.TemplateEntityName, entityName),
    };

    private static long CreatedWireOffset(ActiveContractScenario scenario) =>
        scenario.MalformedCreatedEventOffset ? MalformedOffset
        : scenario.OmitCreatedEventOffset ? UnsetOffset
        : ActiveContractScenario.CreatedOffset;

    private static long UnassignedWireOffset(ActiveContractScenario scenario) =>
        scenario.MalformedUnassignedEventOffset ? MalformedOffset
        : scenario.OmitUnassignedEventOffset ? UnsetOffset
        : ActiveContractScenario.UnassignedOffset;

    private GetActiveContractsResponse BuildResponse(ActiveContractScenario scenario)
    {
        var created = scenario.OmitCreatedEvent ? null : BuildCreatedEvent(scenario);
        return scenario.Entry switch
        {
            ActiveContractEntry.Active => new GetActiveContractsResponse
            {
                ActiveContract = new ActiveContract
                {
                    CreatedEvent = created,
                    SynchronizerId = scenario.Synchronizer ?? string.Empty,
                },
            },
            ActiveContractEntry.IncompleteUnassigned => new GetActiveContractsResponse
            {
                IncompleteUnassigned = new IncompleteUnassigned
                {
                    CreatedEvent = created,
                    UnassignedEvent = new UnassignedEvent
                    {
                        ContractId = scenario.OmitUnassignedContractId ? string.Empty : ActiveContractScenario.ContractId,
                        Source = scenario.Synchronizer ?? string.Empty,
                        Target = ActiveContractScenario.CounterpartSynchronizerId,
                        Offset = UnassignedWireOffset(scenario),
                        ReassignmentId = ActiveContractScenario.ReassignmentId,
                        ReassignmentCounter = scenario.UnassignedReassignmentCounterOnWire,
                        TemplateId = scenario.BlankComponent == BlankIdentifierComponent.UnassignedTemplatePackageId
                            ? TemplateIdFor(scenario.EntityName, BlankIdentifierComponentRendering.Blank)
                            : null,
                    },
                },
            },
            ActiveContractEntry.IncompleteAssigned => new GetActiveContractsResponse
            {
                IncompleteAssigned = new IncompleteAssigned
                {
                    AssignedEvent = new AssignedEvent
                    {
                        CreatedEvent = created,
                        Source = ActiveContractScenario.CounterpartSynchronizerId,
                        Target = scenario.Synchronizer ?? string.Empty,
                    },
                },
            },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
    }

    private ProtoCreatedEvent BuildCreatedEvent(ActiveContractScenario scenario)
    {
        var created = new ProtoCreatedEvent
        {
            ContractId = ActiveContractScenario.ContractId,
            PackageName = ActiveContractScenario.PackageName,
            TemplateId = TemplateIdFor(scenario.EntityName, scenario.TemplatePackageId, scenario.BlankComponent),
            CreateArguments = PayloadRecord(ActiveContractScenario.CreateArgumentValue),
            Offset = CreatedWireOffset(scenario),
        };
        if (scenario.IncludeContractKey)
        {
            created.ContractKey = new ProtoValue { Party = ActiveContractScenario.ContractKeyParty };
            created.ContractKeyHash = Google.Protobuf.ByteString.FromBase64(ActiveContractScenario.ContractKeyHashBase64);
        }
        if (BuildInterfaceView(scenario.InterfaceView, scenario.BlankComponent) is { } interfaceView)
        {
            created.InterfaceViews.Add(interfaceView);
        }
        return created;
    }

    private static InterfaceView? BuildInterfaceView(
        InterfaceViewRendering rendering, BlankIdentifierComponent blank = BlankIdentifierComponent.None) => rendering switch
    {
        InterfaceViewRendering.None => null,
        InterfaceViewRendering.Computed => new InterfaceView
        {
            InterfaceId = ViewInterfaceIdOf(blank),
            ViewStatus = new Status { Code = ActiveContractScenario.ComputedViewStatusCode },
            ViewValue = PayloadRecord(ActiveContractScenario.InterfaceViewValue),
        },
        InterfaceViewRendering.ComputationFailed => new InterfaceView
        {
            InterfaceId = ViewInterfaceIdOf(blank),
            ViewStatus = new Status { Code = ActiveContractScenario.FailedViewStatusCode },
        },
        InterfaceViewRendering.ValueOmitted => new InterfaceView
        {
            InterfaceId = ViewInterfaceIdOf(blank),
            ViewStatus = new Status { Code = ActiveContractScenario.ComputedViewStatusCode },
        },
        _ => throw new ArgumentOutOfRangeException(nameof(rendering)),
    };

    private static ProtoIdentifier ViewInterfaceIdOf(BlankIdentifierComponent blank) =>
        InterfaceIdOf(blank.Render(BlankIdentifierComponent.InterfaceViewPackageId, ActiveContractScenario.InterfacePackageId));

    private static ProtoIdentifier InterfaceIdOf(string packageId) => new()
    {
        PackageId = packageId,
        ModuleName = ActiveContractScenario.InterfaceModuleName,
        EntityName = ActiveContractScenario.InterfaceEntityName,
    };

    private static ProtoRecord PayloadRecord(string value) => new()
    {
        Fields =
        {
            new RecordField
            {
                Label = ActiveContractScenario.OwnerFieldName,
                Value = new ProtoValue { Party = ActiveContractScenario.OwnerParty },
            },
            new RecordField
            {
                Label = ActiveContractScenario.PayloadFieldName,
                Value = new ProtoValue { Text = value },
            },
        },
    };
}
