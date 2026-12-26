// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Testing.Helpers;
using Daml.Runtime.Contracts;
using Daml.Runtime.Outcomes;
using Com.Daml.Ledger.Api.V2;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using XunitRecord = Xunit.Record;
using Xunit;
using Admin = Com.Daml.Ledger.Api.V2.Admin;
using Interactive = Com.Daml.Ledger.Api.V2.Interactive;
using ProtoCreatedEvent = Com.Daml.Ledger.Api.V2.CreatedEvent;
using ProtoExercisedEvent = Com.Daml.Ledger.Api.V2.ExercisedEvent;
using ProtoIdentifier = Com.Daml.Ledger.Api.V2.Identifier;
using ProtoRecord = Com.Daml.Ledger.Api.V2.Record;
using ProtoRecordField = Com.Daml.Ledger.Api.V2.RecordField;
using ProtoValue = Com.Daml.Ledger.Api.V2.Value;

namespace Canton.Ledger.Grpc.Client.Tests;

public sealed class GrpcMalformedResponseSweepTests : MalformedResponseSweepTests
{
    private static readonly ProtoIdentifier FooBarTemplate = new()
    {
        PackageId = "test-pkg",
        ModuleName = "Sample.Foo",
        EntityName = "FooBar",
    };

    protected override IReadOnlyDictionary<(string EntryPoint, MalformedField Field), string> KnownDefects { get; } =
        new Dictionary<(string EntryPoint, MalformedField Field), string>();

    protected override string? NotExpressibleOnTheWire(string entryPoint, MalformedField field) => field switch
    {
        MalformedField.OffsetNonNumeric => "gRPC carries an offset as an int64, which is always a number",
        MalformedField.BodyUnreadable => "a protobuf message that reached the client is always well-formed",
        MalformedField.ContractIdMissing => "an unset proto3 string is the empty string, covered by ContractIdEmpty",
        MalformedField.PageTokenWhitespace => "gRPC carries a page token as bytes, which the client base64-encodes, and base64 text is never whitespace",
        MalformedField.TopologySerialNegative => "gRPC carries a topology serial as a uint32, which cannot be negative",
        _ => null,
    };

    protected override Task InvokeAgainstMalformed(string entryPoint, MalformedField field)
    {
        var clients = GrpcClientHarness.CreateClients(CannedResponseCallInvoker.Answering(ResponseMalformedIn(entryPoint, field)));
        return GrpcClientHarness.Invoke(clients, entryPoint);
    }

    protected override Task<ExerciseOutcome<TransactionResult>> TrySubmitTransactionMalformedIn(MalformedField field) =>
        TrySubmit(new SubmitAndWaitForTransactionResponse { Transaction = TransactionMalformedIn(field) });

    protected override Task<ExerciseOutcome<TransactionResult>> TrySubmitWithoutTransaction() =>
        TrySubmit(new SubmitAndWaitForTransactionResponse());

    protected override Exception EscapingPointRead(Exception decodeFailure)
    {
        var response = new GetUpdateResponse { Transaction = TransactionMalformedIn(MalformedField.ContractIdEmpty) };

        return XunitRecord.Exception(() => LedgerClient.ProjectPointRead<int>(
            response, "offset 42", _ => throw decodeFailure))!;
    }

    private static Task<ExerciseOutcome<TransactionResult>> TrySubmit(SubmitAndWaitForTransactionResponse response)
    {
        var clients = GrpcClientHarness.CreateClients(CannedResponseCallInvoker.Answering(response));
        return clients.Ledger.TrySubmitAndWaitForTransactionAsync(
            EntryPointInvocations.Submission(), cancellationToken: TestContext.Current.CancellationToken);
    }

    private static IMessage ResponseMalformedIn(string entryPoint, MalformedField field) => (entryPoint, field) switch
    {
        ("GetPartiesAsync(2)", MalformedField.PartyEmpty) =>
            new Admin.GetPartiesResponse { PartyDetails = { new Admin.PartyDetails { Party = string.Empty, IsLocal = true } } },
        ("ListKnownPartiesAsync(1)", MalformedField.PartyEmpty) =>
            new Admin.ListKnownPartiesResponse { PartyDetails = { new Admin.PartyDetails { Party = string.Empty, IsLocal = true } } },
        ("ListUsersAsync(1)", MalformedField.PrimaryPartyWhitespace) =>
            new Admin.ListUsersResponse { Users = { new Admin.User { Id = "u", PrimaryParty = " " } } },
        ("ListUsersAsync(1)", MalformedField.UserIdBlank) =>
            new Admin.ListUsersResponse { Users = { new Admin.User { Id = " " } } },
        ("ListPackagesAsync(1)", MalformedField.PackageIdBlank) =>
            new ListPackagesResponse { PackageIds = { " " } },
        ("ListKnownPackagesAsync(1)", MalformedField.PackageIdBlank) =>
            new Admin.ListKnownPackagesResponse
            {
                PackageDetails = { new Admin.PackageDetails { PackageId = " ", KnownSince = new Timestamp() } },
            },
        ("ListVettedPackagesAsync(2)", MalformedField.PackageIdBlank) =>
            new ListVettedPackagesResponse
            {
                VettedPackages =
                {
                    new VettedPackages { Packages = { new VettedPackage { PackageId = " " } }, SynchronizerId = "s::1" },
                },
            },
        ("UpdateVettedPackagesAsync(6)", MalformedField.PackageIdBlank) =>
            new Admin.UpdateVettedPackagesResponse
            {
                PastVettedPackages = new VettedPackages
                {
                    Packages = { new VettedPackage { PackageId = " " } },
                    SynchronizerId = "s::1",
                },
            },
        ("ListVettedPackagesAsync(2)", MalformedField.SynchronizerIdEmpty) =>
            new ListVettedPackagesResponse
            {
                VettedPackages = { new VettedPackages { Packages = { new VettedPackage { PackageId = "p" } } } },
            },

        ("ListUserRightsAsync(2)", MalformedField.UnknownOneofArm) =>
            Admin.ListUserRightsResponse.Parser.ParseFrom([0x0A, 0x03, 0x9A, 0x06, 0x00]),

        ("GetLedgerEndAsync(2)", MalformedField.OffsetNegative) => new GetLedgerEndResponse { Offset = -1 },
        ("GetLatestPrunedOffsetsAsync(2)", MalformedField.OffsetNegative) =>
            new GetLatestPrunedOffsetsResponse { ParticipantPrunedUpToInclusive = -1 },
        ("ConvertRecordTimeToOffsetAsync(4)", MalformedField.OffsetNegative) =>
            new ConvertRecordTimeToOffsetResponse { Offset = -1 },
        ("GetActiveContractsPageAsync(7)", MalformedField.OffsetNegative) =>
            new GetActiveContractsPageResponse { ActiveAtOffset = -1 },
        ("SubmitAndWaitAsync(4)", MalformedField.OffsetNegative) =>
            new SubmitAndWaitResponse { UpdateId = "u-1", CompletionOffset = -1 },
        ("ExecuteSubmissionAndWaitAsync(3)", MalformedField.OffsetNegative) =>
            new Interactive.ExecuteSubmissionAndWaitResponse { UpdateId = "u-1", CompletionOffset = -1 },

        ("GetUpdateByOffsetAsync(4)" or "GetUpdateByIdAsync(4)" or "GetUpdateByHashAsync(4)" or "GetUpdateTreeByOffsetAsync(4)", _) =>
            new GetUpdateResponse { Transaction = TransactionMalformedIn(field) },
        ("GetCompletionByHashAsync(3)", MalformedField.ResultMissing) => new GetCompletionByHashResponse(),
        ("GetCompletionByHashAsync(3)", MalformedField.OffsetNegative) =>
            new GetCompletionByHashResponse { AcceptedCompletion = new Completion { CommandId = "cmd-1", UpdateId = "u-1", Offset = -1 } },
        ("ExecuteSubmissionAndWaitForTransactionAsync(4)", MalformedField.ResultMissing) =>
            new Interactive.ExecuteSubmissionAndWaitForTransactionResponse(),
        ("ExecuteSubmissionAndWaitForTransactionAsync(4)", _) =>
            new Interactive.ExecuteSubmissionAndWaitForTransactionResponse { Transaction = TransactionMalformedIn(field) },

        ("GetContractAsync(4)", MalformedField.ResultMissing) => new GetContractResponse(),
        ("GetContractAsync(4)", _) => new GetContractResponse { CreatedEvent = CreatedEventMalformedIn(field) },
        ("GetEventsByContractIdAsync(4)", MalformedField.ArchivedContractIdEmpty) =>
            ArchivedWith(contractId: string.Empty, offset: 5),
        ("GetEventsByContractIdAsync(4)", MalformedField.ArchivedOffsetNegative) =>
            ArchivedWith(contractId: "00abc", offset: -1),
        ("GetEventsByContractIdAsync(4)", MalformedField.ArchivedTemplatePackageIdBlank or MalformedField.ArchivedImplementedInterfacePackageIdBlank) =>
            new GetEventsByContractIdResponse
            {
                Archived = new Archived { ArchivedEvent = ArchivedEventMalformedIn(field), SynchronizerId = "sync::a" },
            },
        ("GetDisclosureAsync(4)", MalformedField.TemplatePackageIdBlank or MalformedField.InterfaceViewPackageIdBlank) =>
            new GetEventsByContractIdResponse
            {
                Created = new Created { CreatedEvent = DisclosableCreatedEventMalformedIn(field), SynchronizerId = "sync::a" },
            },
        ("GetEventsByContractIdAsync(4)", _) => new GetEventsByContractIdResponse
        {
            Created = new Created { CreatedEvent = CreatedEventMalformedIn(field), SynchronizerId = "sync::a" },
        },

        ("PrepareSubmissionAsync(4)", MalformedField.ResultMissing) => new Interactive.PrepareSubmissionResponse(),
        ("PrepareSubmissionAsync(4)", MalformedField.EnumValueUnknown) => new Interactive.PrepareSubmissionResponse
        {
            PreparedTransaction = new Interactive.PreparedTransaction(),
            HashingSchemeVersion = (Interactive.HashingSchemeVersion)99,
        },
        ("PrepareSubmissionAsync(4)" or "EstimateTrafficCostAsync(3)", MalformedField.TimestampOutOfRange) =>
            PreparedWith(new Interactive.CostEstimation { EstimationTimestamp = new Timestamp { Seconds = long.MaxValue } }),
        ("EstimateTrafficCostAsync(3)", MalformedField.CostOutOfRange) =>
            PreparedWith(new Interactive.CostEstimation { TotalTrafficCostEstimation = ulong.MaxValue }),

        ("GetPreferredPackagesAsync(5)", MalformedField.SynchronizerIdMissing) =>
            new Interactive.GetPreferredPackagesResponse(),
        ("GetPreferredPackagesAsync(5)", MalformedField.SynchronizerIdWhitespace) =>
            new Interactive.GetPreferredPackagesResponse { SynchronizerId = "  " },

        _ => throw new NotSupportedException($"No gRPC response is built for {entryPoint} with {field}."),
    };

    private static Transaction TransactionMalformedIn(MalformedField field)
    {
        var transaction = new Transaction
        {
            UpdateId = "u-1",
            CommandId = field == MalformedField.CommandIdWhitespace ? "   " : "cmd-1",
            Offset = field == MalformedField.OffsetNegative ? -1L : 42L,
        };

        if (field is MalformedField.TemplatePackageIdBlank or MalformedField.NodeIdNegative
            or MalformedField.InterfaceViewPackageIdBlank)
        {
            transaction.Events.Add(new Event { Created = CreatedEventInTransaction(field) });
        }

        if (field is MalformedField.ArchivedTemplatePackageIdBlank or MalformedField.ArchivedImplementedInterfacePackageIdBlank)
        {
            transaction.Events.Add(new Event { Archived = ArchivedEventMalformedIn(field) });
        }

        if (field is MalformedField.ActingPartyEmpty or MalformedField.ChoiceBlank
            or MalformedField.ExercisedNodeIdNegative or MalformedField.LastDescendantNodeIdNegative
            or MalformedField.ExercisedTemplatePackageIdBlank or MalformedField.ExercisedInterfacePackageIdBlank
            or MalformedField.ExercisedImplementedInterfacePackageIdBlank)
        {
            var exercised = new ProtoExercisedEvent
            {
                NodeId = field == MalformedField.ExercisedNodeIdNegative ? -1 : 0,
                ContractId = "00aa",
                PackageName = "test-package",
                TemplateId = field == MalformedField.ExercisedTemplatePackageIdBlank ? BlankPackageIdOf(FooBarTemplate) : FooBarTemplate,
                InterfaceId = field == MalformedField.ExercisedInterfacePackageIdBlank ? BlankPackageIdOf(SweepInterface) : null,
                Choice = field == MalformedField.ChoiceBlank ? string.Empty : "Accept",
                ChoiceArgument = new ProtoValue { Unit = new Empty() },
                ExerciseResult = new ProtoValue { Unit = new Empty() },
                LastDescendantNodeId = field == MalformedField.LastDescendantNodeIdNegative ? -1 : 0,
            };
            exercised.ActingParties.Add(field == MalformedField.ActingPartyEmpty ? string.Empty : "alice::ns1");
            if (field == MalformedField.ExercisedImplementedInterfacePackageIdBlank)
            {
                exercised.ImplementedInterfaces.Add(BlankPackageIdOf(SweepInterface));
            }
            transaction.Events.Add(new Event { Exercised = exercised });
        }

        return transaction;
    }

    private static ProtoCreatedEvent CreatedEventInTransaction(MalformedField field)
    {
        var created = CreatedEventMalformedIn(field);
        created.NodeId = field == MalformedField.NodeIdNegative ? -1 : 0;
        created.AcsDelta = true;
        created.WitnessParties.Add("alice::ns1");
        created.Signatories.Add("alice::ns1");
        return created;
    }

    private static readonly ProtoIdentifier SweepInterface = new()
    {
        PackageId = "iface-pkg",
        ModuleName = "Module",
        EntityName = "SweepInterface",
    };

    private static ProtoIdentifier BlankPackageIdOf(ProtoIdentifier identifier) => new()
    {
        PackageId = " ",
        ModuleName = identifier.ModuleName,
        EntityName = identifier.EntityName,
    };

    private static Com.Daml.Ledger.Api.V2.ArchivedEvent ArchivedEventMalformedIn(MalformedField field)
    {
        var archived = new Com.Daml.Ledger.Api.V2.ArchivedEvent
        {
            NodeId = 1,
            ContractId = "00abc",
            PackageName = "test-package",
            TemplateId = field == MalformedField.ArchivedTemplatePackageIdBlank ? BlankPackageIdOf(FooBarTemplate) : FooBarTemplate,
            Offset = 5,
        };
        if (field == MalformedField.ArchivedImplementedInterfacePackageIdBlank)
        {
            archived.ImplementedInterfaces.Add(BlankPackageIdOf(SweepInterface));
        }
        return archived;
    }

    private static ProtoCreatedEvent DisclosableCreatedEventMalformedIn(MalformedField field)
    {
        var created = CreatedEventMalformedIn(field);
        created.CreatedEventBlob = ByteString.CopyFrom(0x0A, 0x0B, 0x0C);
        return created;
    }

    private static ProtoCreatedEvent CreatedEventMalformedIn(MalformedField field)
    {
        var created = CreatedEventWithoutViewsMalformedIn(field);
        if (field == MalformedField.InterfaceViewPackageIdBlank)
        {
            created.InterfaceViews.Add(new InterfaceView
            {
                InterfaceId = BlankPackageIdOf(SweepInterface),
                ViewStatus = new Google.Rpc.Status(),
                ViewValue = new ProtoRecord(),
            });
        }
        return created;
    }

    private static ProtoCreatedEvent CreatedEventWithoutViewsMalformedIn(MalformedField field) => new()
    {
        ContractId = field switch
        {
            MalformedField.ContractIdEmpty => string.Empty,
            MalformedField.ContractIdWhitespace => "  ",
            _ => "00abc",
        },
        PackageName = "test-package",
        TemplateId = field switch
        {
            MalformedField.TemplateIdMissing => null,
            MalformedField.TemplatePackageIdBlank => new ProtoIdentifier
            {
                PackageId = " ",
                ModuleName = FooBarTemplate.ModuleName,
                EntityName = FooBarTemplate.EntityName,
            },
            _ => FooBarTemplate,
        },
        CreateArguments = field switch
        {
            MalformedField.CreateArgumentFieldMissing => RecordWith("other", new ProtoValue { Party = "alice::ns1" }),
            MalformedField.CreateArgumentWrongShape => RecordWith("owner", new ProtoValue { Text = "alice" }),
            _ => LedgerClientTestFixtures.OwnerArgumentsFor("alice::ns1"),
        },
        Offset = field == MalformedField.OffsetNegative ? -1 : 5,
    };

    private static GetEventsByContractIdResponse ArchivedWith(string contractId, long offset) => new()
    {
        Archived = new Archived
        {
            ArchivedEvent = new Com.Daml.Ledger.Api.V2.ArchivedEvent
            {
                ContractId = contractId,
                PackageName = "test-package",
                TemplateId = FooBarTemplate,
                Offset = offset,
            },
            SynchronizerId = "sync::a",
        },
    };

    private static ProtoRecord RecordWith(string label, ProtoValue value) =>
        new() { Fields = { new ProtoRecordField { Label = label, Value = value } } };

    private static Interactive.PrepareSubmissionResponse PreparedWith(Interactive.CostEstimation estimation) => new()
    {
        PreparedTransaction = new Interactive.PreparedTransaction(),
        HashingSchemeVersion = Interactive.HashingSchemeVersion.V2,
        CostEstimation = estimation,
    };
}
