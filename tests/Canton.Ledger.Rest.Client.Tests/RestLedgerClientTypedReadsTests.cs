// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Testing.Helpers;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Serialization;
using Daml.Runtime.Streams;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;
using RuntimeCommands = Daml.Runtime.Commands;
using RuntimeIdentifier = Daml.Runtime.Data.Identifier;

namespace Canton.Ledger.Rest.Client.Tests;

public sealed class RestLedgerClientTypedReadsTests : IDisposable
{
    private static readonly Party Alice = new("party::alice");
    private static readonly Party Bob = new("party::bob");
    private static readonly RuntimeCommands.SubmitterInfo Submitter =
        new(new HashSet<Party> { Alice }, new HashSet<Party> { Bob });

    private const string CreatedEventJson =
        """
        {"offset": "42", "contractId": "00abc", "nodeId": 0,
         "packageName": "pkg-name",
         "templateId": {"packageId": "pkg", "moduleName": "Module", "entityName": "TypedReadTemplate"},
         "createArgument": {"owner": "party::alice"}, "witnessParties": ["party::alice", "party::bob"]}
        """;

    private readonly List<StubHttpClientFactory> _factories = [];

    public void Dispose()
    {
        foreach (var factory in _factories)
        {
            factory.Dispose();
        }
    }

    private sealed record TypedReadTemplate : ITemplate, IDamlRecord<TypedReadTemplate>
    {
        public static RuntimeIdentifier TemplateId { get; } = new("pkg", "Module", "TypedReadTemplate");
        public static string PackageId => "pkg";
        public static string PackageName => "pkg-name";
        public static Version PackageVersion { get; } = new(0, 1, 0);
        public static DamlTypeDescriptor DamlTypeId { get; } = new(TemplateId, DamlTypeKind.Template, PackageName);
        public DamlRecord ToRecord() => new(TemplateId, [new DamlField("owner", Alice.ToDamlValue())]);

        public static DamlRecord __ReadDamlLfJson(JsonElement json, DamlLfJsonDecodeContext context) =>
            TestRecordReader.Read(json, context, ("owner", DamlLfJsonDecoders.ReadParty));

        public static TypedReadTemplate FromRecord(DamlRecord record) => new();
    }

    private sealed record CountRequiringTemplate : ITemplate, IDamlRecord<CountRequiringTemplate>
    {
        public static RuntimeIdentifier TemplateId { get; } = new("pkg", "Module", "TypedReadTemplate");
        public static string PackageId => "pkg";
        public static string PackageName => "pkg-name";
        public static Version PackageVersion { get; } = new(0, 1, 0);
        public static DamlTypeDescriptor DamlTypeId { get; } = new(TemplateId, DamlTypeKind.Template, PackageName);
        public DamlRecord ToRecord() => new(TemplateId, [new DamlField("owner", Alice.ToDamlValue())]);

        public static DamlRecord __ReadDamlLfJson(JsonElement json, DamlLfJsonDecodeContext context) =>
            TestRecordReader.Read(json, context, ("owner", DamlLfJsonDecoders.ReadParty));

        public static CountRequiringTemplate FromRecord(DamlRecord record)
        {
            record.GetTypeParameterField("count", 0, value => value, absentReadsAs: null);
            return new();
        }
    }

    private sealed record CountRequiringInterfaceMarker : ITemplate, IDamlRecord<CountRequiringInterfaceMarker>
    {
        public static RuntimeIdentifier TemplateId { get; } = new("iface-pkg", "Token.Api", "IHolding");
        public static string PackageId => "iface-pkg";
        public static string PackageName => "token-api";
        public static Version PackageVersion { get; } = new(0, 1, 0);
        public static DamlTypeDescriptor DamlTypeId { get; } = new(TemplateId, DamlTypeKind.Interface, PackageName);
        public DamlRecord ToRecord() => DamlRecord.Create();

        public static DamlRecord __ReadDamlLfJson(JsonElement json, DamlLfJsonDecodeContext context) =>
            TestRecordReader.Read(json, context, ("owner", DamlLfJsonDecoders.ReadParty));

        public static CountRequiringInterfaceMarker FromRecord(DamlRecord record)
        {
            record.GetTypeParameterField("count", 0, value => value, absentReadsAs: null);
            return new();
        }
    }

    private sealed record IHolding : IDamlInterface
    {
        public static RuntimeIdentifier InterfaceId { get; } = new("iface-pkg", "Token.Api", "IHolding");
        public static string PackageId => "iface-pkg";
        public static string PackageName => "token-api";
        public static Version PackageVersion { get; } = new(0, 1, 0);
        public static DamlTypeDescriptor DamlTypeId { get; } = new(InterfaceId, DamlTypeKind.Interface, PackageName);

        public DamlRecord ToRecord() => DamlRecord.Create();
    }

    private RestLedgerClient ClientWith(
        RecordingHttpHandler transport,
        ILogger<RestLedgerClient>? logger = null,
        bool emitPartyAndContractSpanTags = false)
    {
        var factory = new StubHttpClientFactory(transport);
        _factories.Add(factory);
        return new RestLedgerClient(
            factory,
            Options.Create(new RestLedgerClientOptions
            {
                HttpAddress = "http://localhost:7575",
                EmitPartyAndContractSpanTags = emitPartyAndContractSpanTags,
            }),
            logger);
    }

    [Fact]
    public async Task GetLatestPrunedOffsetsAsync_reads_both_offsets_from_the_participant()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, """{"participantPrunedUpToInclusive": "17", "allDivulgedContractsPrunedUpToInclusive": "9"}""");

        var pruned = await ClientWith(transport).GetLatestPrunedOffsetsAsync(cancellationToken: TestContext.Current.CancellationToken);

        pruned.ParticipantPrunedUpToInclusive.Should().Be(LedgerOffset.At(17));
        pruned.AllDivulgedContractsPrunedUpToInclusive.Should().Be(LedgerOffset.At(9));
        transport.LastRequest!.Method.Should().Be(HttpMethod.Get);
        transport.LastRequest.RequestUri!.PathAndQuery.Should().Be("/v2/state/latest-pruned-offsets");
    }

    [Fact]
    public async Task GetLatestPrunedOffsetsAsync_reads_absent_offsets_as_zero_on_an_unpruned_participant()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, "{}");

        var pruned = await ClientWith(transport).GetLatestPrunedOffsetsAsync(cancellationToken: TestContext.Current.CancellationToken);

        pruned.ParticipantPrunedUpToInclusive.Should().Be(LedgerOffset.At(0));
        pruned.AllDivulgedContractsPrunedUpToInclusive.Should().Be(LedgerOffset.At(0));
    }

    [Fact]
    public async Task GetLatestPrunedOffsetsAsync_reads_one_absent_offset_as_zero_and_keeps_the_other()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"participantPrunedUpToInclusive": "17"}""");

        var pruned = await ClientWith(transport).GetLatestPrunedOffsetsAsync(cancellationToken: TestContext.Current.CancellationToken);

        pruned.ParticipantPrunedUpToInclusive.Should().Be(LedgerOffset.At(17));
        pruned.AllDivulgedContractsPrunedUpToInclusive.Should().Be(LedgerOffset.At(0));
    }

    [Fact]
    public async Task ConvertRecordTimeToOffsetAsync_sends_the_record_time_and_synchronizer_as_query_parameters_and_reads_the_offset()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"offset": "123"}""");

        var offset = await ClientWith(transport).ConvertRecordTimeToOffsetAsync(
            new DateTimeOffset(2026, 11, 4, 10, 5, 7, 500, TimeSpan.FromHours(-3)),
            new SynchronizerId("global-domain::1220aa"),
            cancellationToken: TestContext.Current.CancellationToken);

        offset.Should().Be(LedgerOffset.At(123));
        transport.LastRequest!.Method.Should().Be(HttpMethod.Get);
        transport.LastRequest.RequestUri!.PathAndQuery.Should().Be(
            "/v2/state/convert-record-time-to-offset?record-time=2026-11-04T13%3A05%3A07.5Z&synchronizer-id=global-domain%3A%3A1220aa");
    }

    [Theory]
    [InlineData("RECORD_TIME_NOT_OBSERVED_YET", "12", DamlErrorCategory.InvalidGivenCurrentSystemStateSeekAfterEnd)]
    [InlineData("RECORD_TIME_NOT_FOUND", "11", DamlErrorCategory.InvalidGivenCurrentSystemStateResourceMissing)]
    public async Task ConvertRecordTimeToOffsetAsync_surfaces_a_participant_rejection_with_its_error_id_as_a_not_committed_failure(
        string errorId, string wireCategory, DamlErrorCategory expectedCategory)
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.BadRequest,
            $$"""
            {
              "code": "{{errorId}}",
              "cause": "record time rejected",
              "correlationId": null,
              "traceId": null,
              "context": {},
              "resources": [],
              "errorCategory": {{wireCategory}},
              "grpcCodeValue": null,
              "retryInfo": null,
              "definiteAnswer": null
            }
            """);

        var act = () => ClientWith(transport).ConvertRecordTimeToOffsetAsync(
            DateTimeOffset.UnixEpoch, new SynchronizerId("sync::a"), cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be(errorId);
        thrown.Category.Should().Be(expectedCategory);
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public void ConvertRecordTimeToOffsetAsync_rejects_a_default_synchronizer_id_at_the_call()
    {
        var client = ClientWith(new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"offset": "1"}"""));

        var act = () => { _ = client.ConvertRecordTimeToOffsetAsync(DateTimeOffset.UnixEpoch, default); };

        act.Should().Throw<InvalidOperationException>();
    }

    private const string TransactionByHashBody =
        """
        {"update": {"Transaction": {"value": {"updateId": "upd-9", "commandId": "cmd-9", "offset": "9", "events": []}}}}
        """;

    private static string NotFoundBody(string errorId) =>
        $$"""
        {
          "code": "{{errorId}}",
          "cause": "nothing for the hash",
          "correlationId": null,
          "traceId": null,
          "context": {},
          "resources": [],
          "errorCategory": 11,
          "grpcCodeValue": null,
          "retryInfo": null,
          "definiteAnswer": null
        }
        """;

    [Fact]
    public async Task GetUpdateByHashAsync_posts_the_hash_as_base64_with_the_update_format_and_projects_the_transaction()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, TransactionByHashBody);

        var result = await ClientWith(transport).GetUpdateByHashAsync(
            new byte[] { 0xde, 0xad, 0xbe, 0xef }, Submitter, cancellationToken: TestContext.Current.CancellationToken);

        result.UpdateId.Should().Be("upd-9");
        result.CompletionOffset.Should().Be(LedgerOffset.At(9));
        transport.LastRequest!.Method.Should().Be(HttpMethod.Post);
        transport.LastRequest.RequestUri!.PathAndQuery.Should().Be("/v2/updates/update-by-hash");
        using var body = JsonDocument.Parse(transport.LastRequestBody!);
        body.RootElement.GetProperty("transactionHash").GetString().Should().Be("3q2+7w==");
        body.RootElement.GetProperty("updateFormat").GetProperty("includeTransactions").GetProperty("transactionShape").GetString()
            .Should().Be("TRANSACTION_SHAPE_LEDGER_EFFECTS");
        body.RootElement.GetProperty("updateFormat").GetProperty("includeTransactions").GetProperty("eventFormat")
            .GetProperty("filtersByParty").EnumerateObject().Select(party => party.Name)
            .Should().BeEquivalentTo("party::alice", "party::bob");
    }

    [Fact]
    public async Task GetUpdateByHashAsync_surfaces_UPDATE_NOT_FOUND_as_a_not_committed_failure()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.NotFound, NotFoundBody("UPDATE_NOT_FOUND"));

        var act = () => ClientWith(transport).GetUpdateByHashAsync(
            new byte[] { 1 }, Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be("UPDATE_NOT_FOUND");
        thrown.Category.Should().Be(DamlErrorCategory.InvalidGivenCurrentSystemStateResourceMissing);
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public void GetUpdateByHashAsync_rejects_an_empty_hash_at_the_call()
    {
        var client = ClientWith(new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, TransactionByHashBody));

        var act = () => { _ = client.GetUpdateByHashAsync(ReadOnlyMemory<byte>.Empty, Submitter); };

        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("transactionHash");
    }

    [Fact]
    public async Task GetCompletionByHashAsync_posts_the_hash_as_base64_and_projects_an_accepted_completion()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK,
            """{"acceptedCompletion": {"commandId": "cmd-1", "updateId": "update-1", "offset": "21", "status": {"code": 0}}}""");

        var result = await ClientWith(transport).GetCompletionByHashAsync(
            new byte[] { 0xde, 0xad, 0xbe, 0xef }, cancellationToken: TestContext.Current.CancellationToken);

        transport.LastRequest!.Method.Should().Be(HttpMethod.Post);
        transport.LastRequest.RequestUri!.PathAndQuery.Should().Be("/v2/commands/completion-by-hash");
        using var body = JsonDocument.Parse(transport.LastRequestBody!);
        body.RootElement.EnumerateObject().Select(property => property.Name).Should().Equal("transactionHash");
        body.RootElement.GetProperty("transactionHash").GetString().Should().Be("3q2+7w==");
        result.Accepted!.UpdateId.Should().Be("update-1");
        result.Accepted.Completion.CommandId.Value.Should().Be("cmd-1");
        result.Accepted.Completion.Offset.Should().Be(LedgerOffset.At(21));
        result.LastRejected.Should().BeEmpty();
    }

    [Fact]
    public async Task GetCompletionByHashAsync_projects_the_rejected_completions_in_the_order_the_participant_sent_them()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK,
            """
            {"lastRejectedCompletions": [
              {"commandId": "cmd-2", "offset": "30", "status": {"code": 10, "message": "aborted"}},
              {"commandId": "cmd-1", "offset": "20", "status": {"code": 14, "message": "unavailable"}}
            ]}
            """);

        var result = await ClientWith(transport).GetCompletionByHashAsync(
            new byte[] { 1 }, cancellationToken: TestContext.Current.CancellationToken);

        result.Accepted.Should().BeNull();
        result.LastRejected.Select(rejected => (rejected.Completion.CommandId.Value, rejected.Completion.Offset, rejected.Status.Code))
            .Should().Equal(
                ("cmd-2", LedgerOffset.At(30), 10),
                ("cmd-1", LedgerOffset.At(20), 14));
    }

    [Fact]
    public async Task GetCompletionByHashAsync_projects_the_accepted_and_the_rejected_completions_together()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK,
            """
            {"acceptedCompletion": {"commandId": "cmd-3", "updateId": "update-3", "offset": "40", "status": {"code": 0}},
             "lastRejectedCompletions": [{"commandId": "cmd-2", "offset": "30", "status": {"code": 10, "message": "aborted"}}]}
            """);

        var result = await ClientWith(transport).GetCompletionByHashAsync(
            new byte[] { 1 }, cancellationToken: TestContext.Current.CancellationToken);

        result.Accepted!.UpdateId.Should().Be("update-3");
        result.LastRejected.Should().ContainSingle().Which.Completion.CommandId.Value.Should().Be("cmd-2");
    }

    [Fact]
    public async Task GetCompletionByHashAsync_surfaces_COMPLETION_NOT_FOUND_as_a_not_committed_failure()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.NotFound, NotFoundBody("COMPLETION_NOT_FOUND"));

        var act = () => ClientWith(transport).GetCompletionByHashAsync(
            new byte[] { 1 }, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be("COMPLETION_NOT_FOUND");
        thrown.Category.Should().Be(DamlErrorCategory.InvalidGivenCurrentSystemStateResourceMissing);
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public async Task GetCompletionByHashAsync_rejects_an_answer_with_neither_an_accepted_nor_a_rejected_completion_as_undecodable()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, "{}");

        var act = () => ClientWith(transport).GetCompletionByHashAsync(
            new byte[] { 1 }, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.Status.Should().BeOfType<TransportStatus.UndecodableBody>();
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public async Task GetCompletionByHashAsync_rejects_an_accepted_slot_that_carries_a_rejection_as_undecodable()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK,
            """{"acceptedCompletion": {"commandId": "cmd-1", "offset": "20", "status": {"code": 10, "message": "aborted"}}}""");

        var act = () => ClientWith(transport).GetCompletionByHashAsync(
            new byte[] { 1 }, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.Status.Should().BeOfType<TransportStatus.UndecodableBody>();
    }

    [Fact]
    public void GetCompletionByHashAsync_rejects_an_empty_hash_at_the_call()
    {
        var client = ClientWith(new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, "{}"));

        var act = () => { _ = client.GetCompletionByHashAsync(ReadOnlyMemory<byte>.Empty); };

        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("transactionHash");
    }

    [Fact]
    public async Task GetJwksAsync_requests_the_escaped_synchronizer_and_party_path_and_returns_each_key_object_as_json_text()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK,
            """{"keys": [{"kty": "OKP", "crv": "Ed25519", "x": "a"}, {"kty": "EC", "crv": "P-256", "x": "b", "y": "c"}]}""");

        var keys = await ClientWith(transport).GetJwksAsync(
            new SynchronizerId("global-domain::1220aa"), new Party("alice::1220bb"), cancellationToken: TestContext.Current.CancellationToken);

        transport.LastRequest!.Method.Should().Be(HttpMethod.Get);
        transport.LastRequest.RequestUri!.PathAndQuery.Should().Be(
            "/v2/jose/jwks/synchronizer/global-domain%3A%3A1220aa/party/alice%3A%3A1220bb");
        keys.Should().HaveCount(2);
        JsonNode.DeepEquals(JsonNode.Parse(keys[0]), JsonNode.Parse("""{"kty":"OKP","crv":"Ed25519","x":"a"}""")).Should().BeTrue();
        JsonNode.DeepEquals(JsonNode.Parse(keys[1]), JsonNode.Parse("""{"kty":"EC","crv":"P-256","x":"b","y":"c"}""")).Should().BeTrue();
    }

    [Fact]
    public async Task GetJwksAsync_for_an_empty_keys_array_returns_an_empty_list()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"keys": []}""");

        var keys = await ClientWith(transport).GetJwksAsync(
            new SynchronizerId("sync::a"), Alice, cancellationToken: TestContext.Current.CancellationToken);

        keys.Should().BeEmpty();
    }

    [Fact]
    public async Task GetJwksAsync_returns_a_key_served_as_a_string_of_JSON_object_text_unchanged()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"keys": ["{\"kty\":\"OKP\"}"]}""");

        var keys = await ClientWith(transport).GetJwksAsync(
            new SynchronizerId("sync::a"), Alice, cancellationToken: TestContext.Current.CancellationToken);

        keys.Should().Equal("""{"kty":"OKP"}""");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"keys": null}""")]
    [InlineData("""{"keys": ["not a key"]}""")]
    [InlineData("""{"keys": ["[1]"]}""")]
    public async Task GetJwksAsync_for_a_body_without_a_keys_array_of_objects_fails_as_a_malformed_response(string body)
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, body);

        var act = () => ClientWith(transport).GetJwksAsync(
            new SynchronizerId("sync::a"), Alice, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Theory]
    [InlineData("SYNCHRONIZER_NOT_FOUND")]
    [InlineData("PARTY_SIGNING_KEYS_NOT_FOUND")]
    public async Task GetJwksAsync_surfaces_a_not_found_rejection_with_its_error_id_as_a_not_committed_failure(string errorId)
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.NotFound,
            $$"""
            {
              "code": "{{errorId}}",
              "cause": "no keys",
              "correlationId": null,
              "traceId": null,
              "context": {},
              "resources": [],
              "errorCategory": 11,
              "grpcCodeValue": null,
              "retryInfo": null,
              "definiteAnswer": null
            }
            """);

        var act = () => ClientWith(transport).GetJwksAsync(
            new SynchronizerId("sync::a"), Alice, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be(errorId);
        thrown.Category.Should().Be(DamlErrorCategory.InvalidGivenCurrentSystemStateResourceMissing);
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public void GetJwksAsync_rejects_a_default_synchronizer_id_at_the_call()
    {
        var client = ClientWith(new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"keys": []}"""));

        var act = () => { _ = client.GetJwksAsync(default, Alice); };

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void GetJwksAsync_rejects_a_default_party_at_the_call()
    {
        var client = ClientWith(new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"keys": []}"""));

        var act = () => { _ = client.GetJwksAsync(new SynchronizerId("sync::a"), default); };

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task GetContractAsync_posts_the_contract_id_and_querying_parties_and_decodes_the_contract()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, $$$"""{"createdEvent": {{{CreatedEventJson}}}}""");

        var contract = await ClientWith(transport).GetContractAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        transport.LastRequest!.RequestUri!.PathAndQuery.Should().Be("/v2/contracts/contract-by-id");
        using var body = JsonDocument.Parse(transport.LastRequestBody!);
        body.RootElement.GetProperty("contractId").GetString().Should().Be("00abc");
        body.RootElement.GetProperty("queryingParties").EnumerateArray().Select(p => p.GetString())
            .Should().BeEquivalentTo("party::alice", "party::bob");
        contract.ContractId.Value.Should().Be("00abc");
        contract.WitnessParties.Select(p => p.Value).Should().Equal("party::alice", "party::bob");
    }

    [Fact]
    public async Task GetContractAsync_rejects_a_contract_of_another_template()
    {
        var foreign = CreatedEventJson.Replace("TypedReadTemplate", "Other");
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, $$$"""{"createdEvent": {{{foreign}}}}""");

        var act = () => ClientWith(transport).GetContractAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = await act.Should().ThrowAsync<InvalidOperationException>();
        thrown.Which.Should().NotBeOfType<LedgerOperationException>();
        thrown.Which.Message.Should().Be(
            "Contract '00abc' is a Module.Other, which cannot be read as TypedReadTemplate.");
    }

    [Fact]
    public async Task GetContractAsync_surfaces_a_server_rejection_as_a_ledger_operation_exception()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.NotFound, """{"code": "CONTRACT_NOT_FOUND", "cause": "no such contract"}""");

        var act = () => ClientWith(transport).GetContractAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<LedgerOperationException>();
    }

    [Fact]
    public async Task GetContractAsync_raises_an_undecodable_body_failure_that_did_not_commit_when_a_required_payload_field_is_absent()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, $$$"""{"createdEvent": {{{CreatedEventJson}}}}""");

        var act = () => ClientWith(transport).GetContractAsync(
            new ContractId<CountRequiringTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        await AssertUndecodable(act, "Required field 'count' not found in record.");
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_raises_an_undecodable_body_failure_that_did_not_commit_when_a_required_payload_field_is_absent()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, $$$"""{"created": {"createdEvent": {{{CreatedEventJson}}}, "synchronizerId": "sync::a"}}""");

        var act = () => ClientWith(transport).GetEventsByContractIdAsync(
            new ContractId<CountRequiringTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        await AssertUndecodable(act, "Required field 'count' not found in record.");
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_raises_an_undecodable_body_failure_that_did_not_commit_when_an_interface_view_lacks_a_required_field()
    {
        var createdWithView = CreatedEventJson.Replace(
            "\"witnessParties\"",
            """
            "interfaceViews": [{"interfaceId": {"packageId": "iface-pkg", "moduleName": "Token.Api", "entityName": "IHolding"},
                                "viewStatus": {"code": 0, "message": ""}, "viewValue": {"owner": "party::alice"}}],
            "witnessParties"
            """);
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, $$$"""{"created": {"createdEvent": {{{createdWithView}}}, "synchronizerId": "sync::a"}}""");

        var act = () => ClientWith(transport).GetEventsByContractIdAsync(
            new ContractId<CountRequiringInterfaceMarker>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        await AssertUndecodable(act, "Required field 'count' not found in record.");
    }

    [Fact]
    public async Task GetContractAsync_raises_an_undecodable_body_failure_that_did_not_commit_when_the_created_event_has_an_empty_contract_id()
    {
        var emptyIdCreated = CreatedEventJson.Replace("\"contractId\": \"00abc\"", "\"contractId\": \"\"");
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, $$$"""{"createdEvent": {{{emptyIdCreated}}}}""");

        var act = () => ClientWith(transport).GetContractAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        await AssertUndecodableContractId(act);
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_raises_an_undecodable_body_failure_that_did_not_commit_when_the_created_event_has_an_empty_contract_id()
    {
        var emptyIdCreated = CreatedEventJson.Replace("\"contractId\": \"00abc\"", "\"contractId\": \"\"");
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, $$$"""{"created": {"createdEvent": {{{emptyIdCreated}}}, "synchronizerId": "sync::a"}}""");

        var act = () => ClientWith(transport).GetEventsByContractIdAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        await AssertUndecodableContractId(act);
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_raises_an_undecodable_body_failure_that_did_not_commit_when_the_archived_event_has_an_empty_contract_id()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK,
            """
            {"archived": {"archivedEvent": {"offset": "50", "contractId": "",
                "packageName": "pkg-name",
                "templateId": {"packageId": "pkg", "moduleName": "Module", "entityName": "TypedReadTemplate"},
                "witnessParties": ["party::alice"]}, "synchronizerId": "sync::a"}}
            """);

        var act = () => ClientWith(transport).GetEventsByContractIdAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        await AssertUndecodableContractId(act);
    }

    private static async Task AssertUndecodableContractId<T>(Func<Task<T>> act)
    {
        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.Status.Should().Be(new TransportStatus.UndecodableBody());
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException.Should().BeOfType<MalformedResponseException>()
            .Which.Detail.Should().Be("the event has no contract_id, though the Ledger API marks the field as required.");
    }

    private static async Task AssertUndecodable<T>(Func<Task<T>> act, string detail)
    {
        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.Status.Should().Be(new TransportStatus.UndecodableBody());
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException.Should().BeOfType<MalformedResponseException>().Which.Detail.Should().Be(detail);
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_returns_creation_and_archival()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK,
            $$$"""
            {"created": {"createdEvent": {{{CreatedEventJson}}}, "synchronizerId": "sync::a"},
             "archived": {"archivedEvent": {"offset": "50", "contractId": "00abc",
                "packageName": "pkg-name",
                "templateId": {"packageId": "pkg", "moduleName": "Module", "entityName": "TypedReadTemplate"},
                "witnessParties": ["party::alice"]}, "synchronizerId": "sync::a"}}
            """);

        var lifecycle = await ClientWith(transport).GetEventsByContractIdAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        transport.LastRequest!.RequestUri!.PathAndQuery.Should().Be("/v2/events/events-by-contract-id");
        using var body = JsonDocument.Parse(transport.LastRequestBody!);
        body.RootElement.GetProperty("contractId").GetString().Should().Be("00abc");
        body.RootElement.GetProperty("eventFormat").GetProperty("filtersByParty").EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo("party::alice", "party::bob");
        lifecycle.Created!.Offset.Should().Be(LedgerOffset.At(42));
        lifecycle.Created.SynchronizerId.Value.Should().Be("sync::a");
        lifecycle.Archived!.Offset.Should().Be(LedgerOffset.At(50));
        lifecycle.Archived.WitnessParties.Select(p => p.Value).Should().Equal("party::alice");
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_leaves_archival_empty_for_a_live_contract()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, $$$"""{"created": {"createdEvent": {{{CreatedEventJson}}}, "synchronizerId": "sync::a"}}""");

        var lifecycle = await ClientWith(transport).GetEventsByContractIdAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        lifecycle.Created.Should().NotBeNull();
        lifecycle.Archived.Should().BeNull();
    }

    private const string DisclosedCreatedJson =
        """
        {"created": {"createdEvent": {"offset": "42", "contractId": "00abc", "nodeId": 0,
           "packageName": "pkg-name",
           "templateId": {"packageId": "pkg", "moduleName": "Module", "entityName": "TypedReadTemplate"},
           "createdEventBlob": "AQID", "witnessParties": ["party::alice"]}, "synchronizerId": "sync::a"}}
        """;

    private async Task<IEnumerable<string>> WarningsOfADisclosureWhoseBlobIsNotBase64(bool emitPartyAndContractSpanTags)
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, DisclosedCreatedJson.Replace("AQID", "not base64!", StringComparison.Ordinal));
        using var logs = new CapturingLoggerFactory();

        await ClientWith(transport, logs.CreateLogger<RestLedgerClient>(), emitPartyAndContractSpanTags).GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        return logs.Records.Where(r => r.Level == LogLevel.Warning).Select(r => r.Message).ToList();
    }

    [Fact]
    public async Task GetDisclosureAsync_warns_about_a_blob_that_is_not_base64_without_the_contract_id_by_default()
    {
        (await WarningsOfADisclosureWhoseBlobIsNotBase64(emitPartyAndContractSpanTags: false)).Should().Equal(
            "The created_event_blob of a contract in the active-contract snapshot is not base64 — its row carries no Disclosure");
    }

    [Fact]
    public async Task GetDisclosureAsync_warns_about_a_blob_that_is_not_base64_with_the_contract_id_when_opted_in()
    {
        (await WarningsOfADisclosureWhoseBlobIsNotBase64(emitPartyAndContractSpanTags: true)).Should().Equal(
            "The created_event_blob of contract 00abc in the active-contract snapshot is not base64 — its row carries no Disclosure");
    }

    private async Task<List<string>> WarningsOfAPageWhoseBlobIsNotBase64(bool emitPartyAndContractSpanTags)
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK,
            """
            {"activeAtOffset": "10", "activeContracts": [{"contractEntry": {"JsActiveContract": {"createdEvent": {"offset": "10", "contractId": "00holding", "packageName": "pkg-name", "templateId": {"packageId": "pkg", "moduleName": "Module", "entityName": "TypedReadTemplate"}, "createArgument": {"owner": "party::alice"}, "createdEventBlob": "not base64!", "witnessParties": ["party::alice"]}, "synchronizerId": "sync-1"}}}]}
            """);
        using var logs = new CapturingLoggerFactory();

        await ClientWith(transport, logs.CreateLogger<RestLedgerClient>(), emitPartyAndContractSpanTags).GetActiveContractsPageAsync<TypedReadTemplate>(
            Submitter, LedgerOffset.At(10), includeDisclosure: true, cancellationToken: TestContext.Current.CancellationToken);

        return logs.Records.Where(r => r.Level == LogLevel.Warning).Select(r => r.Message).ToList();
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_warns_about_a_blob_that_is_not_base64_without_the_contract_id_by_default()
    {
        (await WarningsOfAPageWhoseBlobIsNotBase64(emitPartyAndContractSpanTags: false)).Should().Equal(
            "The created_event_blob of a contract in the active-contract snapshot is not base64 — its row carries no Disclosure");
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_warns_about_a_blob_that_is_not_base64_with_the_contract_id_when_opted_in()
    {
        (await WarningsOfAPageWhoseBlobIsNotBase64(emitPartyAndContractSpanTags: true)).Should().Equal(
            "The created_event_blob of contract 00holding in the active-contract snapshot is not base64 — its row carries no Disclosure");
    }

    [Fact]
    public async Task GetDisclosureAsync_asks_for_the_created_event_blob_through_a_wildcard_filter_for_every_submitter_party()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, DisclosedCreatedJson);

        await ClientWith(transport).GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        transport.LastRequest!.RequestUri!.PathAndQuery.Should().Be("/v2/events/events-by-contract-id");
        using var body = JsonDocument.Parse(transport.LastRequestBody!);
        body.RootElement.GetProperty("contractId").GetString().Should().Be("00abc");
        var filtersByParty = body.RootElement.GetProperty("eventFormat").GetProperty("filtersByParty");
        filtersByParty.EnumerateObject().Select(party => party.Name).Should().BeEquivalentTo("party::alice", "party::bob");
        foreach (var party in filtersByParty.EnumerateObject())
        {
            party.Value.GetRawText().Should().Be(
                """{"cumulative":[{"identifierFilter":{"WildcardFilter":{"value":{"includeCreatedEventBlob":true}}}}]}""");
        }
    }

    [Fact]
    public async Task GetDisclosureAsync_returns_the_contract_id_template_id_and_blob_of_a_visible_template_leaving_the_synchronizer_unset()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, DisclosedCreatedJson);

        var disclosure = await ClientWith(transport).GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        disclosure.Should().NotBeNull();
        disclosure!.ContractId.Should().Be("00abc");
        disclosure.TemplateId.Should().Be(new RuntimeIdentifier("pkg", "Module", "TypedReadTemplate"));
        disclosure.CreatedEventBlob.ToArray().Should().Equal(1, 2, 3);
        disclosure.SynchronizerId.Should().BeNull();
    }

    [Fact]
    public async Task GetDisclosureAsync_serves_a_contract_reached_through_an_interface_type_parameter()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, DisclosedCreatedJson);

        var disclosure = await ClientWith(transport).GetDisclosureAsync(
            new ContractId<IHolding>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        disclosure!.ContractId.Should().Be("00abc");
        disclosure.TemplateId.EntityName.Should().Be("TypedReadTemplate");
        transport.LastRequestBody.Should().Contain("WildcardFilter").And.NotContain("InterfaceFilter");
    }

    [Fact]
    public async Task GetDisclosureAsync_returns_null_for_an_archived_contract()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK,
            """
            {"created": {"createdEvent": {"offset": "42", "contractId": "00abc", "nodeId": 0,
               "packageName": "pkg-name",
               "templateId": {"packageId": "pkg", "moduleName": "Module", "entityName": "TypedReadTemplate"},
               "createdEventBlob": "AQID", "witnessParties": ["party::alice"]}, "synchronizerId": "sync::a"},
             "archived": {"archivedEvent": {"offset": "50", "contractId": "00abc",
               "packageName": "pkg-name",
               "templateId": {"packageId": "pkg", "moduleName": "Module", "entityName": "TypedReadTemplate"},
               "witnessParties": ["party::alice"]}, "synchronizerId": "sync::a"}}
            """);

        var disclosure = await ClientWith(transport).GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        disclosure.Should().BeNull();
    }

    [Fact]
    public async Task GetDisclosureAsync_returns_null_when_the_participant_answers_without_events()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, "{}");

        var disclosure = await ClientWith(transport).GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        disclosure.Should().BeNull();
    }

    [Fact]
    public async Task GetDisclosureAsync_returns_null_when_the_participant_answers_404_with_error_id_CONTRACT_EVENTS_NOT_FOUND()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.NotFound, """{"code": "CONTRACT_EVENTS_NOT_FOUND", "cause": "no such contract", "grpcCodeValue": 5, "errorCategory": 11, "context": {}}""");

        var disclosure = await ClientWith(transport).GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        disclosure.Should().BeNull();
    }

    [Fact]
    public async Task GetDisclosureAsync_throws_when_the_participant_answers_404_with_error_id_UNSUPPORTED_CONTRACT_ID()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.NotFound, """{"code": "UNSUPPORTED_CONTRACT_ID", "cause": "unsupported contract id", "grpcCodeValue": 5, "errorCategory": 11, "context": {}}""");

        var act = () => ClientWith(transport).GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be("UNSUPPORTED_CONTRACT_ID");
        thrown.Category.Should().Be(DamlErrorCategory.InvalidGivenCurrentSystemStateResourceMissing);
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public async Task GetDisclosureAsync_throws_when_the_participant_answers_404_with_error_id_CONTRACT_NOT_FOUND()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.NotFound, """{"code": "CONTRACT_NOT_FOUND", "cause": "no such contract", "grpcCodeValue": 5, "errorCategory": 11, "context": {}}""");

        var act = () => ClientWith(transport).GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be("CONTRACT_NOT_FOUND");
    }

    [Fact]
    public async Task GetDisclosureAsync_throws_when_the_participant_answers_404_with_another_error_id()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.NotFound, """{"code": "PACKAGE_NAMES_NOT_FOUND", "cause": "no such package name", "grpcCodeValue": 5, "errorCategory": 11, "context": {}}""");

        var act = () => ClientWith(transport).GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be("PACKAGE_NAMES_NOT_FOUND");
    }

    [Fact]
    public async Task GetDisclosureAsync_throws_when_the_participant_answers_404_without_an_error_id()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.NotFound, """{"cause": "no such contract", "grpcCodeValue": 5, "errorCategory": 11, "context": {}}""");

        var act = () => ClientWith(transport).GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().BeNull();
    }

    [Fact]
    public async Task GetDisclosureAsync_surfaces_a_bare_404_without_a_structured_body()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.NotFound, "The requested resource could not be found.");

        var act = () => ClientWith(transport).GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<LedgerOperationException>();
    }

    [Fact]
    public async Task GetDisclosureAsync_lets_other_participant_rejections_surface()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.Forbidden, """{"code": "PERMISSION_DENIED", "cause": "denied"}""");

        var act = () => ClientWith(transport).GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<LedgerOperationException>();
    }

    [Fact]
    public async Task GetDisclosureAsync_per_call_timeout_ends_a_request_the_participant_never_answers()
    {
        var client = ClientWith(new RecordingHttpHandler().WithNoAnswerUntilCancelled());

        var act = () => client.GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<LedgerOperationException>()).WithMessage("*50*deadline*");
    }

    [Fact]
    public async Task GetDisclosureAsync_leaves_a_request_alone_when_no_per_call_timeout_is_supplied()
    {
        var client = ClientWith(new RecordingHttpHandler().WithNoAnswerUntilCancelled());
        using var caller = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var act = () => client.GetDisclosureAsync(
            new ContractId<TypedReadTemplate>("00abc"), Submitter, timeout: null, caller.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_sends_paging_arguments_and_projects_entries_and_token()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK,
            $$$$"""
            {"activeContracts": [{"contractEntry": {"JsActiveContract": {"createdEvent": {{{{CreatedEventJson}}}}, "synchronizerId": "sync::a"}}}],
             "activeAtOffset": "30", "nextPageToken": "AQID"}
            """);

        var page = await ClientWith(transport).GetActiveContractsPageAsync<TypedReadTemplate>(
            Submitter,
            activeAtOffset: LedgerOffset.At(30),
            maxPageSize: 50,
            pageToken: new LedgerPageToken("BAUG"),
            cancellationToken: TestContext.Current.CancellationToken);

        transport.LastRequest!.RequestUri!.PathAndQuery.Should().Be("/v2/state/active-contracts-page");
        using var body = JsonDocument.Parse(transport.LastRequestBody!);
        body.RootElement.GetProperty("activeAtOffset").GetString().Should().Be("30");
        body.RootElement.GetProperty("maxPageSize").GetInt32().Should().Be(50);
        body.RootElement.GetProperty("pageToken").GetString().Should().Be("BAUG");
        page.ActiveAtOffset.Should().Be(LedgerOffset.At(30));
        page.NextPageToken!.Value.Should().Be("AQID");
        page.Entries.Should().ContainSingle().Which
            .Should().BeOfType<AcsSnapshotEntry<TypedReadTemplate>.Created>().Which.ContractId.Value.Should().Be("00abc");
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_asks_for_incomplete_reassignments()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, """{"activeContracts": [], "activeAtOffset": "30"}""");

        await ClientWith(transport).GetActiveContractsPageAsync<TypedReadTemplate>(
            Submitter, activeAtOffset: LedgerOffset.At(30), cancellationToken: TestContext.Current.CancellationToken);

        using var body = JsonDocument.Parse(transport.LastRequestBody!);
        body.RootElement.GetProperty("includeIncompleteReassignments").GetRawText().Should().Be("true");
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_Created_entry_carries_a_Disclosure_built_from_the_created_event_blob()
    {
        var createdWithBlob = CreatedEventJson.Replace("\"nodeId\": 0,", "\"nodeId\": 0, \"createdEventBlob\": \"CgsM\",");
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK,
            $$$$"""
            {"activeContracts": [{"contractEntry": {"JsActiveContract": {"createdEvent": {{{{createdWithBlob}}}}, "synchronizerId": "sync::a"}}}],
             "activeAtOffset": "30"}
            """);

        var page = await ClientWith(transport).GetActiveContractsPageAsync<TypedReadTemplate>(
            Submitter,
            includeDisclosure: true,
            cancellationToken: TestContext.Current.CancellationToken);

        page.Entries.Should().ContainSingle().Which
            .Should().BeOfType<AcsSnapshotEntry<TypedReadTemplate>.Created>()
            .Which.Disclosure.Should().Be(new RuntimeCommands.DisclosedContract(
                "00abc",
                new RuntimeIdentifier("pkg", "Module", "TypedReadTemplate"),
                new byte[] { 0x0A, 0x0B, 0x0C }) { SynchronizerId = new SynchronizerId("sync::a") });
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_omits_optional_arguments_and_reports_the_last_page_without_a_token()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, """{"activeContracts": [], "activeAtOffset": "12", "nextPageToken": ""}""");

        var page = await ClientWith(transport).GetActiveContractsPageAsync<TypedReadTemplate>(
            Submitter, cancellationToken: TestContext.Current.CancellationToken);

        using var body = JsonDocument.Parse(transport.LastRequestBody!);
        body.RootElement.TryGetProperty("activeAtOffset", out _).Should().BeFalse();
        body.RootElement.TryGetProperty("maxPageSize", out _).Should().BeFalse();
        body.RootElement.TryGetProperty("pageToken", out _).Should().BeFalse();
        page.NextPageToken.Should().BeNull();
        page.ActiveAtOffset.Should().Be(LedgerOffset.At(12));
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_answers_the_empty_snapshot_of_ledger_begin_without_asking_the_participant()
    {
        var transport = new RecordingHttpHandler();

        var page = await ClientWith(transport).GetActiveContractsPageAsync<TypedReadTemplate>(
            Submitter, activeAtOffset: LedgerOffset.Begin, cancellationToken: TestContext.Current.CancellationToken);

        page.Entries.Should().BeEmpty();
        page.ActiveAtOffset.Should().Be(LedgerOffset.Begin);
        page.NextPageToken.Should().BeNull();
        transport.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task GetUpdatesPageAsync_sends_paging_arguments_and_projects_transactions_and_token()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK,
            """
            {"updates": [{"update": {"Transaction": {"value": {"updateId": "upd-1", "commandId": "cmd-1", "offset": "21", "events": []}}}}],
             "lowestPageOffsetExclusive": "20", "highestPageOffsetInclusive": "21", "nextPageToken": "AQID"}
            """);

        var page = await ClientWith(transport).GetUpdatesPageAsync(
            Submitter,
            beginExclusive: LedgerOffset.At(20),
            endInclusive: LedgerOffset.At(99),
            maxPageSize: 10,
            descendingOrder: true,
            pageToken: new LedgerPageToken("BAUG"),
            cancellationToken: TestContext.Current.CancellationToken);

        transport.LastRequest!.RequestUri!.PathAndQuery.Should().Be("/v2/updates/get-updates-page");
        using var body = JsonDocument.Parse(transport.LastRequestBody!);
        body.RootElement.GetProperty("beginOffsetExclusive").GetString().Should().Be("20");
        body.RootElement.GetProperty("endOffsetInclusive").GetString().Should().Be("99");
        body.RootElement.GetProperty("maxPageSize").GetInt32().Should().Be(10);
        body.RootElement.GetProperty("descendingOrder").GetBoolean().Should().BeTrue();
        body.RootElement.GetProperty("pageToken").GetString().Should().Be("BAUG");
        page.LowestPageOffsetExclusive.Should().Be(LedgerOffset.At(20));
        page.HighestPageOffsetInclusive.Should().Be(LedgerOffset.At(21));
        page.NextPageToken!.Value.Should().Be("AQID");
        page.Updates.Should().ContainSingle().Which.UpdateId.Should().Be("upd-1");
    }

    [Fact]
    public async Task GetUpdatesPageAsync_rejects_a_non_transaction_update()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK,
            """
            {"updates": [{"update": {"Reassignment": {"value": {"offset": "7", "events": []}}}}],
             "lowestPageOffsetExclusive": "6", "highestPageOffsetInclusive": "7"}
            """);

        var act = () => ClientWith(transport).GetUpdatesPageAsync(Submitter, cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*Reassignment*");
    }
}
