// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Testing.Helpers;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Contracts;
using Daml.Runtime.Outcomes;
using Daml.Runtime.Data;
using Daml.Runtime.Serialization;
using Microsoft.Extensions.Options;
using Xunit;
using WireGetUpdateResponse = Canton.Ledger.Rest.Client.Raw.GetUpdateResponse;
using WireTransaction = Canton.Ledger.Rest.Client.Raw.Transaction;
using WireUpdate = Canton.Ledger.Rest.Client.Raw.Update;
using RuntimeIdentifier = Daml.Runtime.Data.Identifier;

namespace Canton.Ledger.Rest.Client.Tests;

public sealed class RestMalformedResponseSweepTests : MalformedResponseSweepTests, IDisposable
{
    private const string ContractCreatedEventTemplate =
        """
        {"offset": "42", "contractId": "00abc", "nodeId": 0,
         "packageName": "pkg-name",
         "templateId": {"packageId": "pkg", "moduleName": "Module", "entityName": "SweepTemplate"},
         "createArgument": {"owner": "party::alice"}, "witnessParties": ["party::alice"]}
        """;

    [ModuleInitializer]
    internal static void RegisterHandWrittenTemplates() =>
        GeneratedTypeReaders.ForRecord<ThrowingReaderTemplate>();

    private static readonly byte[] PreparedTransaction = [0x0A, 0x03];

    private readonly List<StubHttpClientFactory> _factories = [];

    public void Dispose()
    {
        foreach (var factory in _factories)
        {
            factory.Dispose();
        }
    }

    protected override IReadOnlyDictionary<(string EntryPoint, MalformedField Field), string> KnownDefects { get; } =
        new Dictionary<(string EntryPoint, MalformedField Field), string>();

    protected override string? NotExpressibleOnTheWire(string entryPoint, MalformedField field) =>
        (entryPoint, field) is ("ListKnownPackagesAsync(1)", MalformedField.PackageIdBlank)
            ? "the participant serves no route for this member over the JSON Ledger API, so the client raises NotSupportedException before any request"
            : field is not MalformedField.BodyUnreadable ? null : entryPoint switch
        {
            "DeleteUserAsync(3)" or "UpdateUserIdentityProviderIdAsync(4)" or "DeleteIdentityProviderConfigAsync(2)"
                or "UploadDarAsync(3)" or "UploadDarAsync(4)" =>
                "the participant answers this write with an empty body, which the client never reads",
            "ValidateDarAsync(2)" or "ValidateDarAsync(3)" =>
                "the participant answers a validation with an empty body, which the client never reads",
            "SubmitAsync(3)" or "SubmitReassignmentAsync(3)" or "ExecuteSubmissionAsync(3)" =>
                "the participant answers an accepted-only submission with an empty body, which the client never reads",
            "SetTimeAsync(3)" or "GetTimeAsync(1)" =>
                "the participant serves no time route over the JSON Ledger API, so the client raises NotSupportedException before any request",
            "GetCommandStatusAsync(4)" or "ListKnownPackagesAsync(1)" or "PruneAsync(4)" or "UpdatePartyIdentityProviderIdAsync(4)" =>
                "the participant serves no route for this member over the JSON Ledger API, so the client raises NotSupportedException before any request",
            _ => null,
        };

    protected override Task InvokeAgainstMalformed(string entryPoint, MalformedField field)
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, BodyMalformedIn(entryPoint, field));
        var factory = new StubHttpClientFactory(transport);
        _factories.Add(factory);
        var ledger = new RestLedgerClient(
            factory, Options.Create(new RestLedgerClientOptions { HttpAddress = "http://localhost:7575" }));
        var admin = new RestAdminClient(factory);

        return EntryPointInvocations.Invoke<SweepTemplate>(
            ledger, admin, entryPoint, PreparedTransaction, TestContext.Current.CancellationToken);
    }

    protected override Task<ExerciseOutcome<TransactionResult>> TrySubmitTransactionMalformedIn(MalformedField field) =>
        TrySubmit($$"""{"transaction": {{TransactionMalformedIn(field)}}}""");

    protected override Task<ExerciseOutcome<TransactionResult>> TrySubmitWithoutTransaction() => TrySubmit("{}");

    protected override Exception EscapingPointRead(Exception decodeFailure)
    {
        var response = new WireGetUpdateResponse
        {
            Update = new WireUpdate { Transaction = new WireTransaction { UpdateId = "u-1", Offset = "42" } },
        };

        return Record.Exception(() => RestLedgerClient.ProjectPointRead<int>(
            response, "offset 42", _ => throw decodeFailure))!;
    }

    [Theory]
    [InlineData("GetUpdatesPageAsync(8)", MalformedField.PageTokenWhitespace, "value")]
    [InlineData("GetActiveContractsPageAsync(7)", MalformedField.PageTokenWhitespace, "value")]
    [InlineData("GetPreferredPackagesAsync(5)", MalformedField.SynchronizerIdWhitespace, "id")]
    public async Task A_whitespace_value_the_constructor_refuses_is_carried_as_a_MalformedResponseException_over_the_refusal(
        string entryPoint, MalformedField field, string refusedParameter)
    {
        var act = () => InvokeAgainstMalformed(entryPoint, field);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;

        var malformed = thrown.InnerException.Should().BeOfType<MalformedResponseException>().Subject;
        malformed.InnerException.Should().BeOfType<ArgumentException>()
            .Which.ParamName.Should().Be(refusedParameter);
    }

    [Fact]
    public async Task A_create_argument_reader_that_raises_something_other_than_a_decode_failure_is_reported_as_CommittedUndecodable()
    {
        var outcome = await TrySubmit(
            $$$"""
            {"transaction": {"updateId": "u-1", "commandId": "cmd-1", "offset": "42", "events": [
              {"CreatedEvent": {
                "offset": "42", "contractId": "00aa", "nodeId": 0, "acsDelta": true,
                "packageName": "pkg-name",
                "templateId": {"packageId": "pkg", "moduleName": "Module", "entityName": "ThrowingReaderTemplate"},
                "createArgument": {"owner": "party::alice"},
                "witnessParties": ["party::alice"], "signatories": ["party::alice"], "observers": []}}]}}
            """);

        var undecodable = outcome.Should().BeOfType<ExerciseOutcome<TransactionResult>.CommittedUndecodable>().Subject;
        undecodable.UpdateId.Should().Be("u-1");
        undecodable.SourceException.Should().BeOfType<KeyNotFoundException>();
    }

    private Task<ExerciseOutcome<TransactionResult>> TrySubmit(string responseBody)
    {
        var factory = new StubHttpClientFactory(new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, responseBody));
        _factories.Add(factory);
        var ledger = new RestLedgerClient(
            factory, Options.Create(new RestLedgerClientOptions { HttpAddress = "http://localhost:7575" }));

        return ledger.TrySubmitAndWaitForTransactionAsync(
            EntryPointInvocations.Submission(), cancellationToken: TestContext.Current.CancellationToken);
    }

    private static string BodyMalformedIn(string entryPoint, MalformedField field) => (entryPoint, field) switch
    {
        (_, MalformedField.BodyUnreadable) => "{ not json",

        ("GetPartiesAsync(2)", MalformedField.PartyEmpty) =>
            """{"partyDetails":[{"party":"","isLocal":true}]}""",
        ("ListKnownPartiesAsync(1)", MalformedField.PartyEmpty) =>
            """{"partyDetails":[{"party":"","isLocal":true}],"nextPageToken":""}""",
        ("ListUsersAsync(1)", MalformedField.PrimaryPartyWhitespace) =>
            """{"users":[{"id":"u","primaryParty":" "}],"nextPageToken":""}""",
        ("ListUsersAsync(1)", MalformedField.UserIdBlank) =>
            """{"users":[{"id":" "}],"nextPageToken":""}""",
        ("ListPackagesAsync(1)", MalformedField.PackageIdBlank) => """{"packageIds":[" "]}""",
        ("UpdateVettedPackagesAsync(6)", MalformedField.TopologySerialNegative) =>
            """{"pastVettedPackages": {"packages": [], "participantId": "pa", "synchronizerId": "s::1", "topologySerial": -1}}""",
        ("ListVettedPackagesAsync(2)", MalformedField.PackageIdBlank) =>
            """{"vettedPackages":[{"packages":[{"packageId":" ","packageName":"n","packageVersion":"1"}],"participantId":"x","synchronizerId":"s::1"}],"nextPageToken":""}""",
        ("UpdateVettedPackagesAsync(6)", MalformedField.PackageIdBlank) =>
            """{"pastVettedPackages": {"packages": [{"packageId":" ","packageName":"n","packageVersion":"1"}], "participantId": "pa", "synchronizerId": "s::1", "topologySerial": 1}}""",
        ("ListVettedPackagesAsync(2)", MalformedField.SynchronizerIdEmpty) =>
            """{"vettedPackages":[{"packages":[{"packageId":"p","packageName":"n","packageVersion":"1"}],"participantId":"x","synchronizerId":""}],"nextPageToken":""}""",

        ("ListUserRightsAsync(2)", MalformedField.UnknownOneofArm) =>
            """{"rights":[{"kind":{"CanActAsEveryParty":{"value":{}}}}]}""",

        ("GetLedgerEndAsync(2)", MalformedField.OffsetNegative) => """{"offset": "-1"}""",
        ("GetLedgerEndAsync(2)", MalformedField.OffsetNonNumeric) => """{"offset": "not-an-offset"}""",
        ("GetLatestPrunedOffsetsAsync(2)", MalformedField.OffsetNegative) =>
            """{"participantPrunedUpToInclusive": "-1"}""",
        ("GetLatestPrunedOffsetsAsync(2)", MalformedField.OffsetNonNumeric) =>
            """{"participantPrunedUpToInclusive": "not-an-offset"}""",
        ("ConvertRecordTimeToOffsetAsync(4)", MalformedField.OffsetNegative) => """{"offset": "-1"}""",
        ("ConvertRecordTimeToOffsetAsync(4)", MalformedField.OffsetNonNumeric) => """{"offset": "not-an-offset"}""",
        ("GetActiveContractsPageAsync(7)", MalformedField.OffsetNegative) =>
            """{"activeContracts": [], "activeAtOffset": "-1"}""",
        ("SubmitAndWaitAsync(4)" or "ExecuteSubmissionAndWaitAsync(3)", MalformedField.OffsetNegative) =>
            """{"updateId": "u-1", "completionOffset": "-1"}""",

        ("GetUpdateByOffsetAsync(4)" or "GetUpdateByIdAsync(4)" or "GetUpdateByHashAsync(4)" or "GetUpdateTreeByOffsetAsync(4)", _) =>
            UpdateResponseOf(TransactionMalformedIn(field)),
        ("GetCompletionByHashAsync(3)", MalformedField.ResultMissing) => "{}",
        ("GetCompletionByHashAsync(3)", MalformedField.OffsetNegative) =>
            """{"acceptedCompletion": {"commandId": "cmd-1", "updateId": "u-1", "offset": "-1"}}""",
        ("ExecuteSubmissionAndWaitForTransactionAsync(4)", MalformedField.ResultMissing) => "{}",
        ("ExecuteSubmissionAndWaitForTransactionAsync(4)", _) =>
            $$"""{"transaction": {{TransactionMalformedIn(field)}}}""",

        ("GetContractAsync(4)", MalformedField.ResultMissing) => "{}",
        ("GetContractAsync(4)", _) => $$"""{"createdEvent": {{CreatedEventMalformedIn(field)}}}""",
        ("GetEventsByContractIdAsync(4)", MalformedField.ArchivedContractIdEmpty) =>
            ArchivedEvent(contractId: string.Empty, offset: "50"),
        ("GetEventsByContractIdAsync(4)", MalformedField.ArchivedOffsetNegative) =>
            ArchivedEvent(contractId: "00abc", offset: "-1"),
        ("GetEventsByContractIdAsync(4)", MalformedField.ArchivedTemplatePackageIdBlank or MalformedField.ArchivedImplementedInterfacePackageIdBlank) =>
            $$$"""{"archived": {"archivedEvent": {{{ArchivedEventMalformedIn(field)}}}, "synchronizerId": "sync::a"}}""",
        ("GetDisclosureAsync(4)", MalformedField.TemplatePackageIdBlank or MalformedField.InterfaceViewPackageIdBlank) =>
            $$$"""{"created": {"createdEvent": {{{CreatedEventMalformedIn(field, createdEventBlob: "CgsM")}}}, "synchronizerId": "sync::a"}}""",
        ("GetEventsByContractIdAsync(4)", _) =>
            $$$"""{"created": {"createdEvent": {{{CreatedEventMalformedIn(field)}}}, "synchronizerId": "sync::a"}}""",

        ("PrepareSubmissionAsync(4)", MalformedField.ResultMissing) =>
            """{"preparedTransactionHash": "AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA=", "hashingSchemeVersion": "HASHING_SCHEME_VERSION_V2"}""",
        ("PrepareSubmissionAsync(4)", MalformedField.EnumValueUnknown) =>
            """{"preparedTransaction": "CgM=", "preparedTransactionHash": "AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA=", "hashingSchemeVersion": "HASHING_SCHEME_VERSION_V99"}""",
        ("PrepareSubmissionAsync(4)" or "EstimateTrafficCostAsync(3)", MalformedField.TimestampOutOfRange) =>
            PreparedWithCostEstimation("""{"estimationTimestamp": "99999-01-01T00:00:00Z"}"""),
        ("EstimateTrafficCostAsync(3)", MalformedField.CostOutOfRange) =>
            PreparedWithCostEstimation("""{"totalTrafficCostEstimation": "9223372036854775808"}"""),

        ("GetPreferredPackagesAsync(5)", MalformedField.SynchronizerIdMissing) => """{"packageReferences": []}""",
        ("GetPreferredPackagesAsync(5)", MalformedField.SynchronizerIdWhitespace) =>
            """{"packageReferences": [], "synchronizerId": "  "}""",
        ("GetUpdatesPageAsync(8)", MalformedField.PageTokenWhitespace) =>
            """{"updates": [], "lowestPageOffsetExclusive": "20", "highestPageOffsetInclusive": "21", "nextPageToken": " "}""",
        ("GetActiveContractsPageAsync(7)", MalformedField.PageTokenWhitespace) =>
            """{"activeContracts": [], "activeAtOffset": "5", "nextPageToken": " "}""",

        _ => throw new NotSupportedException($"No REST body is built for {entryPoint} with {field}."),
    };

    private static string TransactionMalformedIn(MalformedField field)
    {
        var commandId = field == MalformedField.CommandIdWhitespace ? "   " : "cmd-1";
        var offset = field == MalformedField.OffsetNonNumeric ? "not-an-offset"
            : field == MalformedField.OffsetNegative ? "-1"
            : "42";
        var events = field switch
        {
            MalformedField.ActingPartyEmpty => ExercisedEvent(choice: "Accept", actingParty: "", nodeId: 0, lastDescendantNodeId: 0),
            MalformedField.ChoiceBlank => ExercisedEvent(choice: " ", actingParty: "party::alice", nodeId: 0, lastDescendantNodeId: 0),
            MalformedField.ExercisedNodeIdNegative =>
                ExercisedEvent(choice: "Accept", actingParty: "party::alice", nodeId: -1, lastDescendantNodeId: 0),
            MalformedField.LastDescendantNodeIdNegative =>
                ExercisedEvent(choice: "Accept", actingParty: "party::alice", nodeId: 0, lastDescendantNodeId: -1),
            MalformedField.TemplatePackageIdBlank => CreatedEventInTransaction(templatePackageId: " ", nodeId: 0),
            MalformedField.NodeIdNegative => CreatedEventInTransaction(templatePackageId: "pkg", nodeId: -1),
            MalformedField.InterfaceViewPackageIdBlank =>
                CreatedEventInTransaction(templatePackageId: "pkg", nodeId: 0, interfaceViews: BlankInterfaceViewsField),
            MalformedField.ArchivedTemplatePackageIdBlank or MalformedField.ArchivedImplementedInterfacePackageIdBlank =>
                $$"""[{"ArchivedEvent": {{ArchivedEventMalformedIn(field)}}}]""",
            MalformedField.ExercisedTemplatePackageIdBlank =>
                ExercisedEvent(choice: "Accept", actingParty: "party::alice", nodeId: 0, lastDescendantNodeId: 0, templatePackageId: " "),
            MalformedField.ExercisedInterfacePackageIdBlank =>
                ExercisedEvent(
                    choice: "Accept", actingParty: "party::alice", nodeId: 0, lastDescendantNodeId: 0,
                    interfaces: $"\"interfaceId\": {BlankSweepInterfaceJson},"),
            MalformedField.ExercisedImplementedInterfacePackageIdBlank =>
                ExercisedEvent(
                    choice: "Accept", actingParty: "party::alice", nodeId: 0, lastDescendantNodeId: 0,
                    interfaces: $"\"implementedInterfaces\": [{BlankSweepInterfaceJson}],"),
            _ => "[]",
        };

        return $$"""
            {"updateId": "u-1", "commandId": "{{commandId}}", "offset": "{{offset}}", "events": {{events}}}
            """;
    }

    private const string BlankSweepInterfaceJson =
        """{"packageId": " ", "moduleName": "Module", "entityName": "SweepInterface"}""";

    private const string BlankInterfaceViewsField =
        """ "interfaceViews": [{"interfaceId": {"packageId": " ", "moduleName": "Module", "entityName": "SweepInterface"}, "viewStatus": {"code": 0, "message": ""}, "viewValue": {}}],""";

    private static string ArchivedEventMalformedIn(MalformedField field) =>
        $$$"""
        {"offset": "50", "nodeId": 1, "contractId": "00abc",
            "packageName": "pkg-name",
            "templateId": {"packageId": "{{{(field == MalformedField.ArchivedTemplatePackageIdBlank ? " " : "pkg")}}}", "moduleName": "Module", "entityName": "SweepTemplate"},
            {{{(field == MalformedField.ArchivedImplementedInterfacePackageIdBlank ? $"\"implementedInterfaces\": [{BlankSweepInterfaceJson}]," : string.Empty)}}}
            "witnessParties": ["party::alice"]}
        """;

    private static string ExercisedEvent(
        string choice, string actingParty, int nodeId, int lastDescendantNodeId, string templatePackageId = "pkg", string interfaces = "") =>
        $$$"""
          [{"ExercisedEvent": {
            "nodeId": {{{nodeId}}}, "contractId": "00aa",
            "packageName": "pkg-name",
            "templateId": {"packageId": "{{{templatePackageId}}}", "moduleName": "Module", "entityName": "SweepTemplate"},
            {{{interfaces}}}
            "choice": "{{{choice}}}", "choiceArgument": {}, "exerciseResult": {},
            "actingParties": ["{{{actingParty}}}"], "lastDescendantNodeId": {{{lastDescendantNodeId}}}}}]
          """;

    private static string CreatedEventInTransaction(string templatePackageId, int nodeId, string interfaceViews = "") =>
        $$$"""
          [{"CreatedEvent": {
            "offset": "42", "contractId": "00aa", "nodeId": {{{nodeId}}}, "acsDelta": true,
            "packageName": "pkg-name",
            "templateId": {"packageId": "{{{templatePackageId}}}", "moduleName": "Module", "entityName": "SweepTemplate"},
            {{{interfaceViews}}}
            "createArgument": {"owner": "party::alice"},
            "witnessParties": ["party::alice"], "signatories": ["party::alice"], "observers": []}}]
          """;

    private static string CreatedEventMalformedIn(MalformedField field, string? createdEventBlob = null)
    {
        var contractId = field switch
        {
            MalformedField.ContractIdEmpty => """ "contractId": "", """,
            MalformedField.ContractIdWhitespace => """ "contractId": "  ", """,
            MalformedField.ContractIdMissing => string.Empty,
            _ => """ "contractId": "00abc", """,
        };
        var templatePackageId = field == MalformedField.TemplatePackageIdBlank ? " " : "pkg";
        var templateId = field == MalformedField.TemplateIdMissing
            ? string.Empty
            : $$""" "packageName": "pkg-name", "templateId": {"packageId": "{{templatePackageId}}", "moduleName": "Module", "entityName": "SweepTemplate"}, """;
        var createArgument = field switch
        {
            MalformedField.CreateArgumentFieldMissing => """{"other": "party::alice"}""",
            MalformedField.CreateArgumentWrongShape => """{"owner": 5}""",
            _ => """{"owner": "party::alice"}""",
        };
        var offset = field == MalformedField.OffsetNegative ? "-1" : "42";
        var interfaceViews = field == MalformedField.InterfaceViewPackageIdBlank ? BlankInterfaceViewsField : string.Empty;
        var blob = createdEventBlob is null ? string.Empty : $"\"createdEventBlob\": \"{createdEventBlob}\",";

        return $$"""
            {"offset": "{{offset}}",{{contractId}}"nodeId": 0,{{templateId}}{{interfaceViews}}{{blob}}
             "createArgument": {{createArgument}}, "witnessParties": ["party::alice"]}
            """;
    }

    private static string UpdateResponseOf(string transaction) =>
        $$$$"""
        {"update": {"Transaction": {"value": {{{{transaction}}}}
        }}}
        """;

    private static string ArchivedEvent(string contractId, string offset) =>
        $$$"""
        {"archived": {"archivedEvent": {"offset": "{{{offset}}}", "contractId": "{{{contractId}}}",
            "packageName": "pkg-name",
            "templateId": {"packageId": "pkg", "moduleName": "Module", "entityName": "SweepTemplate"},
            "witnessParties": ["party::alice"]}, "synchronizerId": "sync::a"}}
        """;

    private static string PreparedWithCostEstimation(string costEstimation) =>
        $$"""
        {"preparedTransaction": "CgM=", "preparedTransactionHash": "AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA=",
         "hashingSchemeVersion": "HASHING_SCHEME_VERSION_V2", "costEstimation": {{costEstimation}}}
        """;

    private sealed record SweepTemplate : ITemplate, IDamlRecord<SweepTemplate>
    {
        public static RuntimeIdentifier TemplateId { get; } = new("pkg", "Module", "SweepTemplate");
        public static string PackageId => "pkg";
        public static string PackageName => "pkg-name";
        public static Version PackageVersion { get; } = new(0, 1, 0);
        public static DamlTypeDescriptor DamlTypeId { get; } = new(TemplateId, DamlTypeKind.Template, PackageName);
        public DamlRecord ToRecord() => new(TemplateId, []);

        public static DamlRecord __ReadDamlLfJson(JsonElement json, DamlLfJsonDecodeContext context) =>
            TestRecordReader.Read(json, context, ("owner", DamlLfJsonDecoders.ReadParty));

        public static SweepTemplate FromRecord(DamlRecord record) => new();
    }

    private sealed record ThrowingReaderTemplate : ITemplate, IDamlRecord<ThrowingReaderTemplate>
    {
        public static RuntimeIdentifier TemplateId { get; } = new("pkg", "Module", "ThrowingReaderTemplate");
        public static string PackageId => "pkg";
        public static string PackageName => "pkg-name";
        public static Version PackageVersion { get; } = new(0, 1, 0);
        public static DamlTypeDescriptor DamlTypeId { get; } = new(TemplateId, DamlTypeKind.Template, PackageName);
        public DamlRecord ToRecord() => new(TemplateId, []);

        public static DamlRecord __ReadDamlLfJson(JsonElement json, DamlLfJsonDecodeContext context) =>
            throw new KeyNotFoundException("the reader looked up a key that is not there");

        public static ThrowingReaderTemplate FromRecord(DamlRecord record) => new();
    }
}
