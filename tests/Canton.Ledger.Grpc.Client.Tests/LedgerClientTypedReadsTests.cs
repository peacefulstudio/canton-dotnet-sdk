// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Authentication;
using Com.Daml.Ledger.Api.V2;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Streams;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using NSubstitute;
using Xunit;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Outcomes;
using Canton.Ledger.Kernel.Telemetry;
using Canton.Ledger.Testing.Helpers;
using ProtoCreatedEvent = Com.Daml.Ledger.Api.V2.CreatedEvent;
using ProtoIdentifier = Com.Daml.Ledger.Api.V2.Identifier;
using RuntimeIdentifier = Daml.Runtime.Data.Identifier;
using RuntimeCommands = Daml.Runtime.Commands;
using Status = Grpc.Core.Status;

namespace Canton.Ledger.Grpc.Client.Tests;

[Collection("LedgerClient global ActivitySource")]
public sealed class LedgerClientTypedReadsTests : IDisposable
{
    private static readonly Party Alice = new("alice::ns1");
    private static readonly Party Bob = new("bob::ns1");
    private static readonly RuntimeCommands.SubmitterInfo Submitter =
        new(Alice, new HashSet<Party> { Bob });

    private static readonly ProtoIdentifier FooBarTemplate = new()
    {
        PackageId = "test-pkg",
        ModuleName = "Sample.Foo",
        EntityName = "FooBar",
    };

    private readonly LedgerClientOptions _options = new() { GrpcAddress = "https://localhost:5001", UserId = "test-user" };
    private readonly GrpcChannel _channel;
    private readonly StateService.StateServiceClient _stateService;
    private readonly UpdateService.UpdateServiceClient _updateService;
    private readonly ContractService.ContractServiceClient _contractService;
    private readonly EventQueryService.EventQueryServiceClient _eventQueryService;
    private readonly CommandCompletionService.CommandCompletionServiceClient _completionService;
    private readonly JoseService.JoseServiceClient _joseService;

    public LedgerClientTypedReadsTests()
    {
        _channel = GrpcChannel.ForAddress(_options.GrpcAddress);
        var callInvoker = Substitute.For<CallInvoker>();
        _stateService = Substitute.ForPartsOf<StateService.StateServiceClient>(callInvoker);
        _updateService = Substitute.ForPartsOf<UpdateService.UpdateServiceClient>(callInvoker);
        _contractService = Substitute.ForPartsOf<ContractService.ContractServiceClient>(callInvoker);
        _eventQueryService = Substitute.ForPartsOf<EventQueryService.EventQueryServiceClient>(callInvoker);
        _completionService = Substitute.ForPartsOf<CommandCompletionService.CommandCompletionServiceClient>(callInvoker);
        _joseService = Substitute.ForPartsOf<JoseService.JoseServiceClient>(callInvoker);
    }

    public void Dispose() => _channel.Dispose();

    private LedgerClient CreateClient() => new(
        _options,
        _channel,
        Substitute.ForPartsOf<CommandService.CommandServiceClient>(Substitute.For<CallInvoker>()),
        _updateService,
        _stateService,
        Substitute.ForPartsOf<CommandSubmissionService.CommandSubmissionServiceClient>(Substitute.For<CallInvoker>()),
        _completionService,
        new StaticTokenProvider("test-token"),
        contractService: _contractService,
        eventQueryService: _eventQueryService,
        joseService: _joseService);

    [Fact]
    public async Task GetLatestPrunedOffsetsAsync_projects_both_offsets()
    {
        _stateService
            .GetLatestPrunedOffsetsAsync(Arg.Any<GetLatestPrunedOffsetsRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetLatestPrunedOffsetsResponse
            {
                ParticipantPrunedUpToInclusive = 17L,
                AllDivulgedContractsPrunedUpToInclusive = 9L,
            }));

        var pruned = await CreateClient().GetLatestPrunedOffsetsAsync(cancellationToken: TestContext.Current.CancellationToken);

        pruned.ParticipantPrunedUpToInclusive.Should().Be(LedgerOffset.At(17));
        pruned.AllDivulgedContractsPrunedUpToInclusive.Should().Be(LedgerOffset.At(9));
    }

    [Fact]
    public async Task ConvertRecordTimeToOffsetAsync_maps_the_record_time_and_synchronizer_and_projects_the_offset()
    {
        ConvertRecordTimeToOffsetRequest? captured = null;
        _stateService
            .ConvertRecordTimeToOffsetAsync(Arg.Do<ConvertRecordTimeToOffsetRequest>(r => captured = r), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new ConvertRecordTimeToOffsetResponse { Offset = 123L }));

        var offset = await CreateClient().ConvertRecordTimeToOffsetAsync(
            new DateTimeOffset(2026, 11, 4, 13, 5, 7, 500, TimeSpan.FromHours(2)),
            new SynchronizerId("global-domain::1220aa"),
            cancellationToken: TestContext.Current.CancellationToken);

        offset.Should().Be(LedgerOffset.At(123));
        captured!.SynchronizerId.Should().Be("global-domain::1220aa");
        captured.RecordTime.ToDateTimeOffset().Should().Be(new DateTimeOffset(2026, 11, 4, 11, 5, 7, 500, TimeSpan.Zero));
    }

    [Theory]
    [InlineData("RECORD_TIME_NOT_OBSERVED_YET", StatusCode.OutOfRange, "InvalidGivenCurrentSystemStateSeekAfterEnd", DamlErrorCategory.InvalidGivenCurrentSystemStateSeekAfterEnd)]
    [InlineData("RECORD_TIME_NOT_FOUND", StatusCode.NotFound, "InvalidGivenCurrentSystemStateResourceMissing", DamlErrorCategory.InvalidGivenCurrentSystemStateResourceMissing)]
    public async Task ConvertRecordTimeToOffsetAsync_surfaces_a_participant_rejection_with_its_error_id_as_a_not_committed_failure(
        string errorId, StatusCode statusCode, string wireCategory, DamlErrorCategory expectedCategory)
    {
        _stateService
            .ConvertRecordTimeToOffsetAsync(Arg.Any<ConvertRecordTimeToOffsetRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Faulted<ConvertRecordTimeToOffsetResponse>(
                CategorisedRpcException.WithCategory(statusCode, errorId, "record time rejected", wireCategory)));

        var act = () => CreateClient().ConvertRecordTimeToOffsetAsync(
            DateTimeOffset.UnixEpoch, new SynchronizerId("sync::a"), cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be(errorId);
        thrown.Category.Should().Be(expectedCategory);
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public void ConvertRecordTimeToOffsetAsync_rejects_a_default_synchronizer_id_at_the_call()
    {
        var client = CreateClient();

        var act = () => { _ = client.ConvertRecordTimeToOffsetAsync(DateTimeOffset.UnixEpoch, default); };

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task GetUpdateByHashAsync_sends_the_hash_bytes_and_the_submitter_scope_and_projects_the_transaction()
    {
        GetUpdateByHashRequest? captured = null;
        _updateService
            .GetUpdateByHashAsync(Arg.Do<GetUpdateByHashRequest>(r => captured = r), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetUpdateResponse { Transaction = new Transaction { UpdateId = "update-7", Offset = 7L } }));

        var result = await CreateClient().GetUpdateByHashAsync(
            new byte[] { 0xde, 0xad, 0xbe, 0xef }, Submitter, cancellationToken: TestContext.Current.CancellationToken);

        result.UpdateId.Should().Be("update-7");
        result.CompletionOffset.Should().Be(LedgerOffset.At(7));
        captured!.TransactionHash.ToByteArray().Should().Equal(0xde, 0xad, 0xbe, 0xef);
        captured.UpdateFormat.IncludeTransactions.TransactionShape.Should().Be(TransactionShape.LedgerEffects);
        captured.UpdateFormat.IncludeTransactions.EventFormat.FiltersByParty.Keys.Should().BeEquivalentTo("alice::ns1", "bob::ns1");
    }

    [Fact]
    public async Task GetUpdateByHashAsync_surfaces_UPDATE_NOT_FOUND_as_a_not_committed_failure()
    {
        _updateService
            .GetUpdateByHashAsync(Arg.Any<GetUpdateByHashRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Faulted<GetUpdateResponse>(
                CategorisedRpcException.WithCategory(StatusCode.NotFound, "UPDATE_NOT_FOUND", "no update for the hash", "InvalidGivenCurrentSystemStateResourceMissing")));

        var act = () => CreateClient().GetUpdateByHashAsync(
            new byte[] { 1 }, Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be("UPDATE_NOT_FOUND");
        thrown.Category.Should().Be(DamlErrorCategory.InvalidGivenCurrentSystemStateResourceMissing);
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public void GetUpdateByHashAsync_rejects_an_empty_hash_at_the_call()
    {
        var client = CreateClient();

        var act = () => { _ = client.GetUpdateByHashAsync(ReadOnlyMemory<byte>.Empty, Submitter); };

        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("transactionHash");
    }

    [Fact]
    public async Task GetCompletionByHashAsync_sends_the_hash_bytes_and_projects_an_accepted_completion()
    {
        GetCompletionByHashRequest? captured = null;
        StubCompletionByHash(
            new GetCompletionByHashResponse { AcceptedCompletion = AcceptedCompletion("cmd-1", "update-1", 21) },
            request => captured = request);

        var result = await CreateClient().GetCompletionByHashAsync(
            new byte[] { 0xde, 0xad, 0xbe, 0xef }, cancellationToken: TestContext.Current.CancellationToken);

        captured!.TransactionHash.ToByteArray().Should().Equal(0xde, 0xad, 0xbe, 0xef);
        var accepted = result.Accepted.Should().NotBeNull().And.Subject.As<CompletionStreamEvent.CommandAccepted>();
        accepted.UpdateId.Should().Be("update-1");
        accepted.Completion.CommandId.Value.Should().Be("cmd-1");
        accepted.Completion.Offset.Should().Be(LedgerOffset.At(21));
        result.LastRejected.Should().BeEmpty();
    }

    [Fact]
    public async Task GetCompletionByHashAsync_projects_the_rejected_completions_in_the_order_the_participant_sent_them()
    {
        StubCompletionByHash(new GetCompletionByHashResponse
        {
            LastRejectedCompletions =
            {
                RejectedCompletion("cmd-2", 30, "ABORTED", 10),
                RejectedCompletion("cmd-1", 20, "UNAVAILABLE", 14),
            },
        });

        var result = await CreateClient().GetCompletionByHashAsync(
            new byte[] { 1 }, cancellationToken: TestContext.Current.CancellationToken);

        result.Accepted.Should().BeNull();
        result.LastRejected.Select(rejected => (rejected.Completion.CommandId.Value, rejected.Completion.Offset, rejected.Status.Code, rejected.Status.ErrorId))
            .Should().Equal(
                ("cmd-2", LedgerOffset.At(30), 10, "ABORTED"),
                ("cmd-1", LedgerOffset.At(20), 14, "UNAVAILABLE"));
    }

    [Fact]
    public async Task GetCompletionByHashAsync_projects_the_accepted_and_the_rejected_completions_together()
    {
        StubCompletionByHash(new GetCompletionByHashResponse
        {
            AcceptedCompletion = AcceptedCompletion("cmd-3", "update-3", 40),
            LastRejectedCompletions = { RejectedCompletion("cmd-2", 30, "ABORTED", 10) },
        });

        var result = await CreateClient().GetCompletionByHashAsync(
            new byte[] { 1 }, cancellationToken: TestContext.Current.CancellationToken);

        result.Accepted!.UpdateId.Should().Be("update-3");
        result.LastRejected.Should().ContainSingle().Which.Completion.CommandId.Value.Should().Be("cmd-2");
    }

    [Fact]
    public async Task GetCompletionByHashAsync_surfaces_COMPLETION_NOT_FOUND_as_a_not_committed_failure()
    {
        _completionService
            .GetCompletionByHashAsync(Arg.Any<GetCompletionByHashRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Faulted<GetCompletionByHashResponse>(
                CategorisedRpcException.WithCategory(StatusCode.NotFound, "COMPLETION_NOT_FOUND", "no completion for the hash", "InvalidGivenCurrentSystemStateResourceMissing")));

        var act = () => CreateClient().GetCompletionByHashAsync(
            new byte[] { 1 }, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be("COMPLETION_NOT_FOUND");
        thrown.Category.Should().Be(DamlErrorCategory.InvalidGivenCurrentSystemStateResourceMissing);
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public async Task GetCompletionByHashAsync_rejects_a_response_with_neither_an_accepted_nor_a_rejected_completion_as_undecodable()
    {
        StubCompletionByHash(new GetCompletionByHashResponse());

        var act = () => CreateClient().GetCompletionByHashAsync(
            new byte[] { 1 }, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.Status.Should().BeOfType<TransportStatus.UndecodableBody>();
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public async Task GetCompletionByHashAsync_rejects_an_accepted_slot_that_carries_a_rejection_as_undecodable()
    {
        StubCompletionByHash(new GetCompletionByHashResponse { AcceptedCompletion = RejectedCompletion("cmd-1", 20, "ABORTED", 10) });

        var act = () => CreateClient().GetCompletionByHashAsync(
            new byte[] { 1 }, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.Status.Should().BeOfType<TransportStatus.UndecodableBody>();
    }

    [Fact]
    public void GetCompletionByHashAsync_rejects_an_empty_hash_at_the_call()
    {
        var client = CreateClient();

        var act = () => { _ = client.GetCompletionByHashAsync(ReadOnlyMemory<byte>.Empty); };

        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("transactionHash");
    }

    [Fact]
    public async Task GetJwksAsync_maps_the_synchronizer_and_party_and_returns_the_keys_in_order()
    {
        GetJwksRequest? captured = null;
        _joseService
            .GetJwksAsync(Arg.Do<GetJwksRequest>(r => captured = r), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetJwksResponse { Keys = { """{"kty":"OKP","crv":"Ed25519","x":"a"}""", """{"kty":"EC","crv":"P-256","x":"b","y":"c"}""" } }));

        var keys = await CreateClient().GetJwksAsync(
            new SynchronizerId("global-domain::1220aa"), Alice, cancellationToken: TestContext.Current.CancellationToken);

        keys.Should().Equal("""{"kty":"OKP","crv":"Ed25519","x":"a"}""", """{"kty":"EC","crv":"P-256","x":"b","y":"c"}""");
        captured!.SynchronizerId.Should().Be("global-domain::1220aa");
        captured.PartyId.Should().Be("alice::ns1");
    }

    [Fact]
    public async Task GetJwksAsync_for_a_response_without_keys_returns_an_empty_list()
    {
        _joseService
            .GetJwksAsync(Arg.Any<GetJwksRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetJwksResponse()));

        var keys = await CreateClient().GetJwksAsync(
            new SynchronizerId("sync::a"), Alice, cancellationToken: TestContext.Current.CancellationToken);

        keys.Should().BeEmpty();
    }

    [Theory]
    [InlineData("SYNCHRONIZER_NOT_FOUND")]
    [InlineData("PARTY_SIGNING_KEYS_NOT_FOUND")]
    public async Task GetJwksAsync_surfaces_a_not_found_rejection_with_its_error_id_as_a_not_committed_failure(string errorId)
    {
        _joseService
            .GetJwksAsync(Arg.Any<GetJwksRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Faulted<GetJwksResponse>(
                CategorisedRpcException.WithCategory(
                    StatusCode.NotFound, errorId, "no keys", "InvalidGivenCurrentSystemStateResourceMissing")));

        var act = () => CreateClient().GetJwksAsync(
            new SynchronizerId("sync::a"), Alice, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be(errorId);
        thrown.Category.Should().Be(DamlErrorCategory.InvalidGivenCurrentSystemStateResourceMissing);
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public void GetJwksAsync_rejects_a_default_synchronizer_id_at_the_call()
    {
        var client = CreateClient();

        var act = () => { _ = client.GetJwksAsync(default, Alice); };

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void GetJwksAsync_rejects_a_default_party_at_the_call()
    {
        var client = CreateClient();

        var act = () => { _ = client.GetJwksAsync(new SynchronizerId("sync::a"), default); };

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task GetContractAsync_scopes_lookup_to_the_submitter_parties_and_decodes_the_payload()
    {
        GetContractRequest? captured = null;
        _contractService
            .GetContractAsync(Arg.Do<GetContractRequest>(r => captured = r), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetContractResponse
            {
                CreatedEvent = CreatedEvent("00abc", offset: 42L, "alice::ns1", "bob::ns1"),
            }));

        var contract = await CreateClient().GetContractAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        captured!.ContractId.Should().Be("00abc");
        captured.QueryingParties.Should().Equal("alice::ns1", "bob::ns1");
        contract.ContractId.Value.Should().Be("00abc");
        contract.Payload.Owner.Should().Be("alice::ns1");
        contract.WitnessParties.Select(p => p.Value).Should().Equal("alice::ns1", "bob::ns1");
    }

    [Fact]
    public async Task GetContractAsync_decodes_the_unlabelled_payload_of_its_one_GetContract_call()
    {
        var unlabelled = CreatedEvent("00abc", offset: 0L, "alice::ns1");
        foreach (var field in unlabelled.CreateArguments.Fields)
        {
            field.Label = string.Empty;
        }

        _contractService
            .GetContractAsync(Arg.Any<GetContractRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetContractResponse { CreatedEvent = unlabelled }));

        var contract = await CreateClient().GetContractAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        contract.ContractId.Value.Should().Be("00abc");
        contract.Payload.Owner.Should().Be("alice::ns1");
        contract.WitnessParties.Select(p => p.Value).Should().Equal("alice::ns1");
        _ = _contractService.Received(1).GetContractAsync(
            Arg.Any<GetContractRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>());
        _ = _eventQueryService.DidNotReceive().GetEventsByContractIdAsync(
            Arg.Any<GetEventsByContractIdRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetContractAsync_rejects_a_contract_of_another_template()
    {
        var foreign = CreatedEvent("00abc", offset: 1L);
        foreign.TemplateId = new ProtoIdentifier { PackageId = "test-pkg", ModuleName = "Sample.Foo", EntityName = "Other" };
        _contractService
            .GetContractAsync(Arg.Any<GetContractRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetContractResponse { CreatedEvent = foreign }));

        var act = async () => await CreateClient().GetContractAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Sample.Foo.Other*");
    }

    [Fact]
    public async Task GetContractAsync_surfaces_a_server_rejection_as_a_not_committed_ledger_operation_failure()
    {
        _contractService
            .GetContractAsync(Arg.Any<GetContractRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Faulted<GetContractResponse>(new RpcException(new Status(StatusCode.NotFound, "CONTRACT_NOT_FOUND"))));

        var act = async () => await CreateClient().GetContractAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.Status.Should().Be(new TransportStatus.Grpc(GrpcStatusCode.NotFound));
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException.Should().BeOfType<RpcException>();
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_returns_creation_and_archival_with_the_template_filtered_format()
    {
        GetEventsByContractIdRequest? captured = null;
        _eventQueryService
            .GetEventsByContractIdAsync(Arg.Do<GetEventsByContractIdRequest>(r => captured = r), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetEventsByContractIdResponse
            {
                Created = new Created { CreatedEvent = CreatedEvent("00abc", 5L, "alice::ns1"), SynchronizerId = "sync::a" },
                Archived = new Archived
                {
                    ArchivedEvent = new Com.Daml.Ledger.Api.V2.ArchivedEvent
                    {
                        ContractId = "00abc",
                        PackageName = "test-package",
                        TemplateId = FooBarTemplate,
                        Offset = 8L,
                        WitnessParties = { "alice::ns1" },
                    },
                    SynchronizerId = "sync::a",
                },
            }));

        var lifecycle = await CreateClient().GetEventsByContractIdAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        captured!.ContractId.Should().Be("00abc");
        captured.EventFormat.FiltersByParty.Keys.Should().BeEquivalentTo("alice::ns1", "bob::ns1");
        captured.EventFormat.FiltersByParty["alice::ns1"].Cumulative.Should().ContainSingle()
            .Which.TemplateFilter.TemplateId.EntityName.Should().Contain("FooBar");
        lifecycle.Created!.Offset.Should().Be(LedgerOffset.At(5));
        lifecycle.Created.SynchronizerId.Value.Should().Be("sync::a");
        lifecycle.Created.Payload.Owner.Should().Be("alice::ns1");
        lifecycle.Archived!.Offset.Should().Be(LedgerOffset.At(8));
        lifecycle.Archived.ContractId.Value.Should().Be("00abc");
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_leaves_archival_empty_for_a_live_contract()
    {
        _eventQueryService
            .GetEventsByContractIdAsync(Arg.Any<GetEventsByContractIdRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetEventsByContractIdResponse
            {
                Created = new Created { CreatedEvent = CreatedEvent("00abc", 5L, "alice::ns1"), SynchronizerId = "sync::a" },
            }));

        var lifecycle = await CreateClient().GetEventsByContractIdAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        lifecycle.Created.Should().NotBeNull();
        lifecycle.Archived.Should().BeNull();
    }

    public static TheoryData<string> ContractReadsTaggingTheContractId => new()
    {
        "GetContract",
        "GetEventsByContractId",
        "GetDisclosure",
    };

    private async Task ReadContract(string read)
    {
        var contractId = new ContractId<FooBar>("00abc");
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = CreateClient();
        switch (read)
        {
            case "GetContract":
                _contractService
                    .GetContractAsync(Arg.Any<GetContractRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
                    .Returns(Unary(new GetContractResponse { CreatedEvent = CreatedEvent("00abc", offset: 42L, "alice::ns1", "bob::ns1") }));
                await client.GetContractAsync(contractId, Submitter, cancellationToken: cancellationToken);
                break;
            case "GetEventsByContractId":
                StubEventsByContractId(onRequest: null, DisclosedCreated("00abc"));
                await client.GetEventsByContractIdAsync(contractId, Submitter, cancellationToken: cancellationToken);
                break;
            case "GetDisclosure":
                StubEventsByContractId(onRequest: null, DisclosedCreated("00abc"));
                await client.GetDisclosureAsync(contractId, Submitter, cancellationToken: cancellationToken);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(read), read, null);
        }
    }

    [Theory]
    [MemberData(nameof(ContractReadsTaggingTheContractId))]
    public async Task Contract_read_leaves_the_contract_id_off_the_span_by_default(string read)
    {
        using var capture = ActivityCapture.Of(LedgerActivitySourceNames.GrpcLedgerClient);

        await ReadContract(read);

        capture.Activities.Should().ContainSingle().Subject.GetTagItem(LedgerActivityTagNames.DamlContractId).Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(ContractReadsTaggingTheContractId))]
    public async Task Contract_read_tags_the_contract_id_when_opted_in(string read)
    {
        _options.EmitPartyAndContractSpanTags = true;
        using var capture = ActivityCapture.Of(LedgerActivitySourceNames.GrpcLedgerClient);

        await ReadContract(read);

        capture.Activities.Should().ContainSingle().Subject.GetTagItem(LedgerActivityTagNames.DamlContractId).Should().Be("00abc");
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_tags_the_daml_template_id_not_the_clr_type_name()
    {
        using var capture = ActivityCapture.Of(LedgerActivitySourceNames.GrpcLedgerClient);

        await ReadContract("GetEventsByContractId");

        capture.Activities.Should().ContainSingle().Subject
            .GetTagItem(LedgerActivityTagNames.DamlTemplateId).Should().Be("test-pkg:Sample.Foo:FooBar");
    }

    [Fact]
    public async Task GetDisclosureAsync_asks_for_the_created_event_blob_through_a_wildcard_filter_for_every_submitter_party()
    {
        GetEventsByContractIdRequest? captured = null;
        StubEventsByContractId(request => captured = request, DisclosedCreated("00abc"));

        await CreateClient().GetDisclosureAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        captured!.ContractId.Should().Be("00abc");
        captured.EventFormat.FiltersByParty.Keys.Should().BeEquivalentTo("alice::ns1", "bob::ns1");
        captured.EventFormat.FiltersByParty.Values.Should().AllSatisfy(filters =>
            filters.Cumulative.Should().ContainSingle()
                .Which.WildcardFilter.IncludeCreatedEventBlob.Should().BeTrue());
    }

    [Fact]
    public async Task GetDisclosureAsync_returns_the_contract_id_template_id_and_blob_of_a_visible_template_leaving_the_synchronizer_unset()
    {
        StubEventsByContractId(onRequest: null, DisclosedCreated("00abc"));

        var disclosure = await CreateClient().GetDisclosureAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        disclosure.Should().NotBeNull();
        disclosure!.ContractId.Should().Be("00abc");
        disclosure.TemplateId.Should().Be(new RuntimeIdentifier("test-pkg", "Sample.Foo", "FooBar"));
        disclosure.CreatedEventBlob.ToArray().Should().Equal(1, 2, 3);
        disclosure.SynchronizerId.Should().BeNull();
    }

    [Fact]
    public async Task GetDisclosureAsync_serves_a_contract_reached_through_an_interface_type_parameter()
    {
        GetEventsByContractIdRequest? captured = null;
        StubEventsByContractId(request => captured = request, DisclosedCreated("00holding"));

        var disclosure = await CreateClient().GetDisclosureAsync(
            new ContractId<IHolding>("00holding"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        disclosure!.ContractId.Should().Be("00holding");
        disclosure.TemplateId.EntityName.Should().Be("FooBar");
        captured!.EventFormat.FiltersByParty["alice::ns1"].Cumulative.Single().WildcardFilter.Should().NotBeNull();
    }

    [Fact]
    public async Task GetDisclosureAsync_returns_null_for_an_archived_contract()
    {
        var response = DisclosedCreated("00abc");
        response.Archived = new Archived
        {
            ArchivedEvent = new Com.Daml.Ledger.Api.V2.ArchivedEvent { ContractId = "00abc", TemplateId = FooBarTemplate, Offset = 8L },
            SynchronizerId = "sync::a",
        };
        StubEventsByContractId(onRequest: null, response);

        var disclosure = await CreateClient().GetDisclosureAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        disclosure.Should().BeNull();
    }

    [Fact]
    public async Task GetDisclosureAsync_returns_null_when_the_participant_answers_without_events()
    {
        StubEventsByContractId(onRequest: null, new GetEventsByContractIdResponse());

        var disclosure = await CreateClient().GetDisclosureAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        disclosure.Should().BeNull();
    }

    [Fact]
    public async Task GetDisclosureAsync_returns_null_when_the_participant_answers_NOT_FOUND_with_error_id_CONTRACT_EVENTS_NOT_FOUND()
    {
        StubEventsByContractIdFailure(
            CategorisedRpcException.WithCategory(StatusCode.NotFound, "CONTRACT_EVENTS_NOT_FOUND", "no such contract", "11"));

        var disclosure = await CreateClient().GetDisclosureAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        disclosure.Should().BeNull();
    }

    [Fact]
    public async Task GetDisclosureAsync_throws_when_the_participant_answers_NOT_FOUND_with_error_id_UNSUPPORTED_CONTRACT_ID()
    {
        StubEventsByContractIdFailure(
            CategorisedRpcException.WithCategory(StatusCode.NotFound, "UNSUPPORTED_CONTRACT_ID", "unsupported contract id", "11"));

        var act = () => CreateClient().GetDisclosureAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be("UNSUPPORTED_CONTRACT_ID");
        thrown.Category.Should().Be(DamlErrorCategory.InvalidGivenCurrentSystemStateResourceMissing);
        thrown.Status.Should().Be(new TransportStatus.Grpc(GrpcStatusCode.NotFound));
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public async Task GetDisclosureAsync_throws_when_the_participant_answers_NOT_FOUND_with_error_id_CONTRACT_NOT_FOUND()
    {
        StubEventsByContractIdFailure(
            CategorisedRpcException.WithCategory(StatusCode.NotFound, "CONTRACT_NOT_FOUND", "no such contract", "11"));

        var act = () => CreateClient().GetDisclosureAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be("CONTRACT_NOT_FOUND");
    }

    [Fact]
    public async Task GetDisclosureAsync_throws_when_the_participant_answers_NOT_FOUND_with_another_error_id()
    {
        StubEventsByContractIdFailure(
            CategorisedRpcException.WithCategory(StatusCode.NotFound, "PACKAGE_NAMES_NOT_FOUND", "no such package name", "11"));

        var act = () => CreateClient().GetDisclosureAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().Be("PACKAGE_NAMES_NOT_FOUND");
    }

    [Fact]
    public async Task GetDisclosureAsync_throws_when_the_participant_answers_NOT_FOUND_without_an_error_id()
    {
        StubEventsByContractIdFailure(new RpcException(new Status(StatusCode.NotFound, "CONTRACT_NOT_FOUND")));

        var act = () => CreateClient().GetDisclosureAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.ErrorId.Should().BeNull();
        thrown.Status.Should().Be(new TransportStatus.Grpc(GrpcStatusCode.NotFound));
    }

    [Fact]
    public async Task GetDisclosureAsync_lets_other_participant_failures_surface()
    {
        _eventQueryService
            .GetEventsByContractIdAsync(Arg.Any<GetEventsByContractIdRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Faulted<GetEventsByContractIdResponse>(new RpcException(new Status(StatusCode.PermissionDenied, "denied"))));

        var act = () => CreateClient().GetDisclosureAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.Status.Should().Be(new TransportStatus.Grpc(GrpcStatusCode.PermissionDenied));
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException.Should().BeOfType<RpcException>();
    }

    [Fact]
    public async Task GetDisclosureAsync_maps_the_per_call_timeout_to_the_call_deadline()
    {
        DateTime? deadline = null;
        _eventQueryService
            .GetEventsByContractIdAsync(Arg.Any<GetEventsByContractIdRequest>(), Arg.Any<Metadata>(), Arg.Do<DateTime?>(d => deadline = d), Arg.Any<CancellationToken>())
            .Returns(Unary(DisclosedCreated("00abc")));
        _options.Timeout = TimeSpan.FromSeconds(30);

        var before = DateTime.UtcNow;
        await CreateClient().GetDisclosureAsync(
            new ContractId<FooBar>("00abc"), Submitter, TimeSpan.FromMinutes(7), TestContext.Current.CancellationToken);

        deadline!.Value.Should().BeCloseTo(before.AddMinutes(7), TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task GetDisclosureAsync_falls_back_to_the_options_timeout_without_a_per_call_timeout()
    {
        DateTime? deadline = null;
        _eventQueryService
            .GetEventsByContractIdAsync(Arg.Any<GetEventsByContractIdRequest>(), Arg.Any<Metadata>(), Arg.Do<DateTime?>(d => deadline = d), Arg.Any<CancellationToken>())
            .Returns(Unary(DisclosedCreated("00abc")));
        _options.Timeout = TimeSpan.FromSeconds(30);

        var before = DateTime.UtcNow;
        await CreateClient().GetDisclosureAsync(
            new ContractId<FooBar>("00abc"), Submitter, timeout: null, TestContext.Current.CancellationToken);

        deadline!.Value.Should().BeCloseTo(before.AddSeconds(30), TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task GetDisclosureAsync_carries_no_deadline_without_any_timeout()
    {
        DateTime? deadline = DateTime.MinValue;
        _eventQueryService
            .GetEventsByContractIdAsync(Arg.Any<GetEventsByContractIdRequest>(), Arg.Any<Metadata>(), Arg.Do<DateTime?>(d => deadline = d), Arg.Any<CancellationToken>())
            .Returns(Unary(DisclosedCreated("00abc")));
        _options.Timeout = null;

        await CreateClient().GetDisclosureAsync(
            new ContractId<FooBar>("00abc"), Submitter, cancellationToken: TestContext.Current.CancellationToken);

        deadline.Should().BeNull();
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_sends_paging_arguments_and_projects_entries_and_token()
    {
        GetActiveContractsPageRequest? captured = null;
        _stateService
            .GetActiveContractsPageAsync(Arg.Do<GetActiveContractsPageRequest>(r => captured = r), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetActiveContractsPageResponse
            {
                ActiveContracts =
                {
                    new GetActiveContractsResponse
                    {
                        ActiveContract = new ActiveContract
                        {
                            CreatedEvent = CreatedEvent("00abc", 5L, "alice::ns1"),
                            SynchronizerId = "sync::a",
                        },
                    },
                },
                ActiveAtOffset = 30L,
                NextPageToken = ByteString.CopyFrom([1, 2, 3]),
            }));

        var page = await CreateClient().GetActiveContractsPageAsync<FooBar>(
            Submitter,
            activeAtOffset: LedgerOffset.At(30),
            maxPageSize: 50,
            pageToken: new LedgerPageToken("AQID"),
            cancellationToken: TestContext.Current.CancellationToken);

        captured!.ActiveAtOffset.Should().Be(30L);
        captured.MaxPageSize.Should().Be(50);
        captured.PageToken.ToBase64().Should().Be("AQID");
        captured.EventFormat.FiltersByParty.Keys.Should().BeEquivalentTo("alice::ns1", "bob::ns1");
        page.ActiveAtOffset.Should().Be(LedgerOffset.At(30));
        page.NextPageToken!.Value.Should().Be("AQID");
        page.Entries.Should().ContainSingle().Which
            .Should().BeOfType<AcsSnapshotEntry<FooBar>.Created>().Which.ContractId.Value.Should().Be("00abc");
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_asks_for_incomplete_reassignments()
    {
        GetActiveContractsPageRequest? captured = null;
        _stateService
            .GetActiveContractsPageAsync(Arg.Do<GetActiveContractsPageRequest>(r => captured = r), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetActiveContractsPageResponse { ActiveAtOffset = 30L }));

        await CreateClient().GetActiveContractsPageAsync<FooBar>(
            Submitter, activeAtOffset: LedgerOffset.At(30), cancellationToken: TestContext.Current.CancellationToken);

        captured!.IncludeIncompleteReassignments.Should().Be(true);
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_Created_entry_carries_a_Disclosure_built_from_the_created_event_blob()
    {
        var created = CreatedEvent("00abc", 5L, "alice::ns1");
        created.CreatedEventBlob = ByteString.CopyFrom(0x0A, 0x0B, 0x0C);
        _stateService
            .GetActiveContractsPageAsync(Arg.Any<GetActiveContractsPageRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetActiveContractsPageResponse
            {
                ActiveContracts =
                {
                    new GetActiveContractsResponse
                    {
                        ActiveContract = new ActiveContract { CreatedEvent = created, SynchronizerId = "sync::a" },
                    },
                },
                ActiveAtOffset = 30L,
            }));

        var page = await CreateClient().GetActiveContractsPageAsync<FooBar>(
            Submitter,
            includeDisclosure: true,
            cancellationToken: TestContext.Current.CancellationToken);

        page.Entries.Should().ContainSingle().Which
            .Should().BeOfType<AcsSnapshotEntry<FooBar>.Created>()
            .Which.Disclosure.Should().Be(new RuntimeCommands.DisclosedContract(
                "00abc",
                new RuntimeIdentifier("test-pkg", "Sample.Foo", "FooBar"),
                new byte[] { 0x0A, 0x0B, 0x0C }) { SynchronizerId = new SynchronizerId("sync::a") });
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_omits_optional_arguments_and_reports_the_last_page_without_a_token()
    {
        GetActiveContractsPageRequest? captured = null;
        _stateService
            .GetActiveContractsPageAsync(Arg.Do<GetActiveContractsPageRequest>(r => captured = r), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetActiveContractsPageResponse { ActiveAtOffset = 12L }));

        var page = await CreateClient().GetActiveContractsPageAsync<FooBar>(
            Submitter, cancellationToken: TestContext.Current.CancellationToken);

        captured!.HasActiveAtOffset.Should().BeFalse();
        captured.HasMaxPageSize.Should().BeFalse();
        captured.HasPageToken.Should().BeFalse();
        page.NextPageToken.Should().BeNull();
        page.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_at_ledger_begin_answers_an_empty_page_without_calling_the_ledger()
    {
        var page = await CreateClient().GetActiveContractsPageAsync<FooBar>(
            Submitter, LedgerOffset.Begin, cancellationToken: TestContext.Current.CancellationToken);

        page.Entries.Should().BeEmpty();
        page.ActiveAtOffset.Should().Be(LedgerOffset.Begin);
        page.NextPageToken.Should().BeNull();
        _ = _stateService.DidNotReceive().GetActiveContractsPageAsync(
            Arg.Any<GetActiveContractsPageRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetUpdatesPageAsync_sends_paging_arguments_and_projects_transactions_and_token()
    {
        GetUpdatesPageRequest? captured = null;
        _updateService
            .GetUpdatesPageAsync(Arg.Do<GetUpdatesPageRequest>(r => captured = r), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetUpdatesPageResponse
            {
                Updates =
                {
                    new GetUpdateResponse { Transaction = new Transaction { UpdateId = "u-1", Offset = 21L, CommandId = "cmd-1" } },
                },
                LowestPageOffsetExclusive = 20L,
                HighestPageOffsetInclusive = 21L,
                NextPageToken = ByteString.CopyFrom([4, 5, 6]),
            }));

        var page = await CreateClient().GetUpdatesPageAsync(
            Submitter,
            beginExclusive: LedgerOffset.At(20),
            endInclusive: LedgerOffset.At(99),
            maxPageSize: 10,
            descendingOrder: true,
            pageToken: new LedgerPageToken("AQID"),
            cancellationToken: TestContext.Current.CancellationToken);

        captured!.BeginOffsetExclusive.Should().Be(20L);
        captured.EndOffsetInclusive.Should().Be(99L);
        captured.MaxPageSize.Should().Be(10);
        captured.DescendingOrder.Should().BeTrue();
        captured.PageToken.ToBase64().Should().Be("AQID");
        captured.UpdateFormat.IncludeTransactions.EventFormat.FiltersByParty.Keys.Should().BeEquivalentTo("alice::ns1", "bob::ns1");
        page.LowestPageOffsetExclusive.Should().Be(LedgerOffset.At(20));
        page.HighestPageOffsetInclusive.Should().Be(LedgerOffset.At(21));
        page.NextPageToken!.Value.Should().Be("BAUG");
        page.Updates.Should().ContainSingle().Which.UpdateId.Should().Be("u-1");
    }

    [Fact]
    public async Task GetUpdatesPageAsync_omits_optional_arguments_by_default()
    {
        GetUpdatesPageRequest? captured = null;
        _updateService
            .GetUpdatesPageAsync(Arg.Do<GetUpdatesPageRequest>(r => captured = r), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetUpdatesPageResponse()));

        var page = await CreateClient().GetUpdatesPageAsync(Submitter, cancellationToken: TestContext.Current.CancellationToken);

        captured!.HasBeginOffsetExclusive.Should().BeFalse();
        captured.HasEndOffsetInclusive.Should().BeFalse();
        captured.HasMaxPageSize.Should().BeFalse();
        captured.HasPageToken.Should().BeFalse();
        captured.DescendingOrder.Should().BeFalse();
        page.Updates.Should().BeEmpty();
        page.NextPageToken.Should().BeNull();
    }

    [Fact]
    public async Task GetUpdatesPageAsync_rejects_a_non_transaction_update()
    {
        _updateService
            .GetUpdatesPageAsync(Arg.Any<GetUpdatesPageRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(new GetUpdatesPageResponse
            {
                Updates = { new GetUpdateResponse { Reassignment = new Reassignment { UpdateId = "r-1" } } },
            }));

        var act = async () => await CreateClient().GetUpdatesPageAsync(Submitter, cancellationToken: TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Reassignment*");
    }

    [Fact]
    public async Task GetCompletionsAsync_requests_the_given_parties_across_users_and_yields_completions()
    {
        GetCompletionsRequest? captured = null;
        var reader = new FakeStreamReader<CompletionStreamResponse>(
        [
            new CompletionStreamResponse { Completion = new Com.Daml.Ledger.Api.V2.Completion { CommandId = "c1", UpdateId = "u1" } },
            new CompletionStreamResponse { OffsetCheckpoint = new OffsetCheckpoint { Offset = 5L } },
        ]);
        _completionService
            .GetCompletions(Arg.Do<GetCompletionsRequest>(r => captured = r), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(new AsyncServerStreamingCall<CompletionStreamResponse>(
                reader, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { }));

        var events = new List<CompletionStreamEvent>();
        await foreach (var item in CreateClient().GetCompletionsAsync(
            [Alice, Bob], LedgerOffset.At(3), TestContext.Current.CancellationToken))
        {
            events.Add(item);
        }

        captured!.Parties.Should().Equal("alice::ns1", "bob::ns1");
        captured.BeginExclusive.Should().Be(3L);
        events[0].Should().BeOfType<CompletionStreamEvent.CommandAccepted>().Which.UpdateId.Should().Be("u1");
        events[1].Should().BeOfType<CompletionStreamEvent.Checkpoint>().Which.Offset.Should().Be(LedgerOffset.At(5));
    }

    [Fact]
    public async Task GetCompletionsAsync_surfaces_a_stream_fault_in_band()
    {
        var reader = new FakeStreamReader<CompletionStreamResponse>(
            Array.Empty<CompletionStreamResponse>(), new RpcException(new Status(StatusCode.Unavailable, "down")));
        _completionService
            .GetCompletions(Arg.Any<GetCompletionsRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(new AsyncServerStreamingCall<CompletionStreamResponse>(
                reader, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { }));

        var events = new List<CompletionStreamEvent>();
        await foreach (var item in CreateClient().GetCompletionsAsync([Alice], cancellationToken: TestContext.Current.CancellationToken))
        {
            events.Add(item);
        }

        events.Should().ContainSingle().Which.Should().BeOfType<CompletionStreamEvent.StreamError>();
    }

    [Fact]
    public async Task GetCompletionsAsync_rejects_a_null_party_list()
    {
        var act = async () =>
        {
            await foreach (var _ in CreateClient().GetCompletionsAsync(null!, cancellationToken: TestContext.Current.CancellationToken))
            {
            }
        };

        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("parties");
    }

    private void StubEventsByContractId(Action<GetEventsByContractIdRequest>? onRequest, GetEventsByContractIdResponse response) =>
        _eventQueryService
            .GetEventsByContractIdAsync(
                Arg.Do<GetEventsByContractIdRequest>(request => onRequest?.Invoke(request)),
                Arg.Any<Metadata>(),
                Arg.Any<DateTime?>(),
                Arg.Any<CancellationToken>())
            .Returns(Unary(response));

    private void StubEventsByContractIdFailure(RpcException failure) =>
        _eventQueryService
            .GetEventsByContractIdAsync(Arg.Any<GetEventsByContractIdRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Faulted<GetEventsByContractIdResponse>(failure));

    private static GetEventsByContractIdResponse DisclosedCreated(string contractId)
    {
        var created = CreatedEvent(contractId, 5L, "alice::ns1");
        created.CreatedEventBlob = ByteString.CopyFrom([1, 2, 3]);
        return new GetEventsByContractIdResponse
        {
            Created = new Created { CreatedEvent = created, SynchronizerId = "sync::a" },
        };
    }

    private static ProtoCreatedEvent CreatedEvent(string contractId, long offset, params string[] witnesses)
    {
        var created = new ProtoCreatedEvent
        {
            ContractId = contractId,
            PackageName = "test-package",
            TemplateId = FooBarTemplate,
            CreateArguments = LedgerClientTestFixtures.OwnerArgumentsFor("alice::ns1"),
            Offset = offset,
        };
        created.WitnessParties.AddRange(witnesses);
        return created;
    }

    private void StubCompletionByHash(GetCompletionByHashResponse response, Action<GetCompletionByHashRequest>? capture = null) =>
        _completionService
            .GetCompletionByHashAsync(Arg.Do<GetCompletionByHashRequest>(r => capture?.Invoke(r)), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(Unary(response));

    private static Com.Daml.Ledger.Api.V2.Completion AcceptedCompletion(string commandId, string updateId, long offset) => new()
    {
        CommandId = commandId,
        UpdateId = updateId,
        Offset = offset,
        Status = new Google.Rpc.Status { Code = 0 },
    };

    private static Com.Daml.Ledger.Api.V2.Completion RejectedCompletion(string commandId, long offset, string errorId, int code)
    {
        var completion = new Com.Daml.Ledger.Api.V2.Completion
        {
            CommandId = commandId,
            Offset = offset,
            Status = new Google.Rpc.Status { Code = code, Message = "rejected" },
        };
        completion.Status.Details.Add(Google.Protobuf.WellKnownTypes.Any.Pack(new Google.Rpc.ErrorInfo { Reason = errorId }));
        return completion;
    }

    private static AsyncUnaryCall<TResponse> Unary<TResponse>(TResponse response) =>
        new(
            Task.FromResult(response),
            Task.FromResult(new Metadata()),
            () => Status.DefaultSuccess,
            () => new Metadata(),
            () => { });

    private static AsyncUnaryCall<TResponse> Faulted<TResponse>(RpcException exception) =>
        new(
            Task.FromException<TResponse>(exception),
            Task.FromResult(new Metadata()),
            () => exception.Status,
            () => new Metadata(),
            () => { });

    private sealed record IHolding : IDamlInterface
    {
        public static RuntimeIdentifier InterfaceId { get; } = new("iface-pkg", "Token.Api", "IHolding");
        public static string PackageId => "iface-pkg";
        public static string PackageName => "token-api";
        public static Version PackageVersion { get; } = new(0, 1, 0);
        public static DamlTypeDescriptor DamlTypeId { get; } = new(InterfaceId, DamlTypeKind.Interface, PackageName);

        public DamlRecord ToRecord() => DamlRecord.Create();
    }
}
