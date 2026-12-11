// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Authentication;
using Canton.Ledger.Testing.Helpers;
using Com.Daml.Ledger.Api.V2;
using Daml.Ledger.Abstractions;
using Daml.Runtime;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Daml.Runtime.Streams;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;
using ProtoCreatedEvent = Com.Daml.Ledger.Api.V2.CreatedEvent;
using ProtoIdentifier = Com.Daml.Ledger.Api.V2.Identifier;
using ProtoRecord = Com.Daml.Ledger.Api.V2.Record;
using ProtoValue = Com.Daml.Ledger.Api.V2.Value;
using RpcStatus = Google.Rpc.Status;
using Status = Grpc.Core.Status;

namespace Canton.Ledger.Grpc.Client.Tests;

public sealed class LedgerClientQueryActiveInterfaceTests : IDisposable
{
    private static readonly Party ActAs = new("party::alice");
    private const string Synchronizer1 = "sync-1";
    private const string Synchronizer2 = "sync-2";

    private static readonly ProtoIdentifier ImplementingTemplate = new()
    {
        PackageId = "impl-pkg",
        ModuleName = "Token.Impl",
        EntityName = "Asset",
    };

    private static readonly ProtoIdentifier ViewedInterface = new()
    {
        PackageId = "viewed-pkg",
        ModuleName = "Token.Api",
        EntityName = "IViewedHolding",
    };

    private readonly LedgerClientOptions _options;
    private readonly GrpcChannel _channel;
    private readonly StateService.StateServiceClient _stateService;
    private readonly CommandService.CommandServiceClient _commandService;
    private readonly UpdateService.UpdateServiceClient _updateService;
    private readonly ITokenProvider _tokenProvider = new StaticTokenProvider("test-token");

    public LedgerClientQueryActiveInterfaceTests()
    {
        _options = new LedgerClientOptions
        {
            GrpcAddress = "https://localhost:5001",
            UserId = "test-user",
        };
        _channel = GrpcChannel.ForAddress(_options.GrpcAddress);

        var callInvoker = Substitute.For<CallInvoker>();
        _commandService = Substitute.ForPartsOf<CommandService.CommandServiceClient>(callInvoker);
        _updateService = Substitute.ForPartsOf<UpdateService.UpdateServiceClient>(callInvoker);
        _stateService = Substitute.ForPartsOf<StateService.StateServiceClient>(callInvoker);
    }

    public void Dispose() => _channel.Dispose();

    private ICantonLedgerClient CreateClient(TimeProvider? timeProvider = null) => new LedgerClient(
        _options,
        _channel,
        _commandService,
        _updateService,
        _stateService,
        _tokenProvider,
        timeProvider: timeProvider);

    [Fact]
    public void TimeProvider_is_the_clock_the_client_was_built_with()
    {
        var clock = new FakeTimeProvider();

        var client = CreateClient(clock);

        ((ILedgerStreamer)client).TimeProvider.Should().BeSameAs(clock);
    }

    [Fact]
    public async Task QueryActiveAsync_with_a_zero_timeout_reports_the_deadline_failure()
    {
        StubGetLedgerEnd(offset: 10L);
        StubGetActiveContracts(MakeActiveContractWithView("00impl", amount: 1m));

        var client = CreateClient(new FakeTimeProvider());
        var querying = async () => await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, timeout: TimeSpan.Zero, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await querying.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.Category.Should().Be(DamlErrorCategory.DeadlineExceededRequestStateUnknown);
        thrown.Status.Should().Be(new TransportStatus.NoResponse());
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    public async Task QueryActiveAsync_decodes_the_participant_computed_interface_view_into_the_view_record()
    {
        StubGetLedgerEnd(offset: 10L);
        StubGetActiveContracts(
            MakeActiveContractWithView("00impl", amount: 42.5m),
            MakeActiveContractWithView("00impl2", amount: 7m, offset: 42L, synchronizerId: Synchronizer2));

        var client = CreateClient();
        var holdings = await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, cancellationToken: TestContext.Current.CancellationToken);

        holdings.Should().HaveCount(2);
        holdings[0].Contract.Id.Value.Should().Be("00impl");
        holdings[0].Contract.View.Amount.Should().Be(42.5m);
        holdings[0].LastUpdateOffset.Should().Be(LedgerOffset.At(41));
        holdings[0].SynchronizerId.Should().Be((SynchronizerId)Synchronizer1);
        holdings[1].Contract.Id.Value.Should().Be("00impl2");
        holdings[1].Contract.View.Amount.Should().Be(7m);
        holdings[1].LastUpdateOffset.Should().Be(LedgerOffset.At(42));
        holdings[1].SynchronizerId.Should().Be((SynchronizerId)Synchronizer2);
    }

    [Fact]
    public async Task QueryActiveAsync_asks_the_participant_for_an_InterfaceFilter_carrying_the_view()
    {
        StubGetLedgerEnd(offset: 10L);
        GetActiveContractsRequest? captured = null;
        StubGetActiveContracts(request => captured = request, MakeActiveContractWithView("00impl", amount: 1m));

        var client = CreateClient();
        _ = await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, cancellationToken: TestContext.Current.CancellationToken);

        var filters = captured!.EventFormat.FiltersByParty[ActAs.Value];
        var interfaceFilter = filters.Cumulative.Should().ContainSingle().Subject.InterfaceFilter;
        interfaceFilter.Should().NotBeNull();
        interfaceFilter.IncludeInterfaceView.Should().BeTrue();
        interfaceFilter.InterfaceId.EntityName.Should().Be("IViewedHolding");
    }

    [Fact]
    public async Task QueryActiveAsync_ignores_the_implementing_templates_create_arguments()
    {
        StubGetLedgerEnd(offset: 10L);
        var entry = MakeActiveContractWithView("00impl", amount: 42.5m);
        entry.ActiveContract.CreatedEvent.CreateArguments = new ProtoRecord
        {
            Fields = { new RecordField { Label = "amount", Value = new ProtoValue { Numeric = "999" } } },
        };
        StubGetActiveContracts(entry);

        var client = CreateClient();
        var holdings = await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, cancellationToken: TestContext.Current.CancellationToken);

        holdings.Should().ContainSingle().Which.Contract.View.Amount.Should().Be(42.5m);
    }

    [Fact]
    public async Task QueryActiveAsync_returns_an_empty_list_for_an_empty_snapshot()
    {
        StubGetLedgerEnd(offset: 10L);
        StubGetActiveContracts();

        var client = CreateClient();
        var holdings = await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, cancellationToken: TestContext.Current.CancellationToken);

        holdings.Should().BeEmpty();
    }

    [Fact]
    public async Task QueryActiveAsync_returns_an_empty_list_at_ledger_end_zero_without_calling_GetActiveContracts()
    {
        StubGetLedgerEnd(offset: 0L);

        var client = CreateClient();
        var holdings = await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, cancellationToken: TestContext.Current.CancellationToken);

        holdings.Should().BeEmpty();
        _stateService.DidNotReceive().GetActiveContracts(
            Arg.Any<GetActiveContractsRequest>(),
            Arg.Any<Metadata>(),
            Arg.Any<DateTime?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task QueryActiveAsync_throws_LedgerOperationException_when_the_snapshot_faults()
    {
        StubGetLedgerEnd(offset: 10L);
        StubGetActiveContractsFailure(new RpcException(new Status(StatusCode.Unavailable, "participant down")));

        var client = CreateClient();
        var querying = async () => await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, cancellationToken: TestContext.Current.CancellationToken);

        (await querying.Should().ThrowAsync<LedgerOperationException>())
            .Which.Status.Should().Be(new TransportStatus.Grpc(GrpcStatusCode.Unavailable));
    }

    [Fact]
    public async Task QueryActiveAsync_reports_a_mid_snapshot_fault_as_NotCommitted_with_its_category_error_id_and_transport_exception()
    {
        StubGetLedgerEnd(offset: 10L);
        var transportFault = CategorisedRpcException.WithCategory(
            StatusCode.Aborted, "STALE_STREAM_AUTHORIZATION", "the user's rights changed", "2");
        StubGetActiveContractsFailure(transportFault, MakeActiveContractWithView("00impl", amount: 1m));

        var client = CreateClient();
        var querying = async () => await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await querying.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.Category.Should().Be(DamlErrorCategory.ContentionOnSharedResources);
        thrown.ErrorId.Should().Be("STALE_STREAM_AUTHORIZATION");
        thrown.InnerException.Should().BeSameAs(transportFault);
    }

    [Fact]
    public async Task QueryActiveAsync_throws_LedgerOperationException_rather_than_shortening_the_list_on_an_unclassified_row()
    {
        StubGetLedgerEnd(offset: 10L);
        StubGetActiveContracts(
            MakeActiveContractWithView("00impl", amount: 1m),
            MakeActiveContract("00unrelated", offset: 88L));

        var client = CreateClient();
        var querying = async () => await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, cancellationToken: TestContext.Current.CancellationToken);

        await querying.Should().ThrowAsync<LedgerOperationException>()
            .WithMessage("*unclassified row*offset 88*");
    }

    [Fact]
    public async Task QueryActiveAsync_throws_LedgerOperationException_when_the_view_does_not_decode()
    {
        StubGetLedgerEnd(offset: 10L);
        var entry = MakeActiveContractWithView("00impl", amount: 1m);
        entry.ActiveContract.CreatedEvent.InterfaceViews[0].ViewValue = new ProtoRecord
        {
            Fields = { new RecordField { Label = "quantity", Value = new ProtoValue { Numeric = "1" } } },
        };
        StubGetActiveContracts(entry);

        var client = CreateClient();
        var querying = async () => await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, cancellationToken: TestContext.Current.CancellationToken);

        await querying.Should().ThrowAsync<LedgerOperationException>()
            .WithMessage("*DecodeFailure*");
    }

    [Fact]
    public async Task QueryActiveAsync_throws_LedgerOperationException_when_the_view_status_is_not_Ok()
    {
        StubGetLedgerEnd(offset: 10L);
        var entry = MakeActiveContractWithView("00impl", amount: 1m);
        entry.ActiveContract.CreatedEvent.InterfaceViews[0].ViewStatus = new RpcStatus { Code = 9, Message = "view failed" };
        StubGetActiveContracts(entry);

        var client = CreateClient();
        var querying = async () => await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, cancellationToken: TestContext.Current.CancellationToken);

        await querying.Should().ThrowAsync<LedgerOperationException>()
            .WithMessage("*InterfaceViewUnavailable*");
    }

    [Fact]
    public async Task QueryActiveAsync_returning_unreadable_rows_lists_a_row_of_another_interface_beside_the_readable_rows()
    {
        StubGetLedgerEnd(offset: 10L);
        StubGetActiveContracts(
            MakeActiveContractWithView("00impl", amount: 1m),
            MakeActiveContract("00unrelated", offset: 88L),
            MakeActiveContractWithView("00impl2", amount: 2m, offset: 42L));

        var client = CreateClient();
        var holdings = await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, unreadableRows: UnreadableRows.Return, cancellationToken: TestContext.Current.CancellationToken);

        holdings.Select(holding => holding.Contract.Id.Value).Should().Equal("00impl", "00impl2");
        holdings.Unreadable.Should().HaveCount(1);
        holdings.Unreadable[0].Offset.Should().Be(LedgerOffset.At(88));
    }

    [Fact]
    public async Task QueryActiveAsync_returning_unreadable_rows_lists_a_view_that_does_not_decode()
    {
        StubGetLedgerEnd(offset: 10L);
        var entry = MakeActiveContractWithView("00impl", amount: 1m);
        entry.ActiveContract.CreatedEvent.InterfaceViews[0].ViewValue = new ProtoRecord
        {
            Fields = { new RecordField { Label = "quantity", Value = new ProtoValue { Numeric = "1" } } },
        };
        StubGetActiveContracts(entry);

        var client = CreateClient();
        var holdings = await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, unreadableRows: UnreadableRows.Return, cancellationToken: TestContext.Current.CancellationToken);

        holdings.Should().BeEmpty();
        holdings.Unreadable.Should().Equal(new UnreadableRow(UnclassifiedKind.DecodeFailure, null, LedgerOffset.At(41))
        {
            ContractId = "00impl",
            TemplateId = new Daml.Runtime.Data.Identifier("impl-pkg", "Token.Impl", "Asset"),
        });
    }

    [Theory]
    [InlineData(UnreadableRows.Fail)]
    [InlineData(UnreadableRows.Return)]
    public async Task QueryActiveAsync_returns_a_holding_whose_reassignment_is_in_flight_on_its_source_synchronizer(
        UnreadableRows policy)
    {
        StubGetLedgerEnd(offset: 10L);
        var moving = new GetActiveContractsResponse
        {
            IncompleteUnassigned = new IncompleteUnassigned
            {
                CreatedEvent = MakeActiveContractWithView("00moving", amount: 3m).ActiveContract.CreatedEvent,
                UnassignedEvent = new UnassignedEvent
                {
                    ContractId = "00moving",
                    Source = Synchronizer1,
                    Target = Synchronizer2,
                    Offset = 500L,
                },
            },
        };
        StubGetActiveContracts(MakeActiveContractWithView("00impl", amount: 1m), moving);

        var client = CreateClient();
        var holdings = await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, unreadableRows: policy, cancellationToken: TestContext.Current.CancellationToken);

        holdings.Select(holding => holding.Contract.Id.Value).Should().Equal("00impl", "00moving");
        holdings[1].Contract.View.Amount.Should().Be(3m);
        holdings[1].SynchronizerId.Should().Be((SynchronizerId)Synchronizer1);
        holdings.Unreadable.Should().BeEmpty();
    }

    [Fact]
    public async Task QueryActiveAsync_returns_a_holding_whose_assignment_is_in_flight_on_its_target_synchronizer()
    {
        StubGetLedgerEnd(offset: 10L);
        StubGetActiveContracts(new GetActiveContractsResponse
        {
            IncompleteAssigned = new IncompleteAssigned
            {
                AssignedEvent = new AssignedEvent
                {
                    Source = Synchronizer1,
                    Target = Synchronizer2,
                    CreatedEvent = MakeActiveContractWithView("00arriving", amount: 4m).ActiveContract.CreatedEvent,
                },
            },
        });

        var client = CreateClient();
        var holdings = await client.QueryActiveAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            ActAs, cancellationToken: TestContext.Current.CancellationToken);

        var arriving = holdings.Should().ContainSingle().Subject;
        arriving.Contract.Id.Value.Should().Be("00arriving");
        arriving.SynchronizerId.Should().Be((SynchronizerId)Synchronizer2);
    }

    private static GetActiveContractsResponse MakeActiveContract(
        string contractId,
        long offset = 0L,
        string synchronizerId = Synchronizer1) =>
        new()
        {
            ActiveContract = new ActiveContract
            {
                CreatedEvent = new ProtoCreatedEvent
                {
                    ContractId = contractId,
                    PackageName = "token-impl",
                    TemplateId = ImplementingTemplate,
                    CreateArguments = new ProtoRecord(),
                    Offset = offset,
                },
                SynchronizerId = synchronizerId,
            },
        };

    private static GetActiveContractsResponse MakeActiveContractWithView(
        string contractId,
        decimal amount,
        long offset = 41L,
        string synchronizerId = Synchronizer1)
    {
        var response = MakeActiveContract(contractId, offset, synchronizerId);
        response.ActiveContract.CreatedEvent.InterfaceViews.Add(new InterfaceView
        {
            InterfaceId = ViewedInterface,
            ViewStatus = new RpcStatus { Code = 0 },
            ViewValue = new ProtoRecord
            {
                Fields =
                {
                    new RecordField
                    {
                        Label = "amount",
                        Value = new ProtoValue { Numeric = amount.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                    },
                },
            },
        });
        return response;
    }

    private void StubGetLedgerEnd(long offset) =>
        _stateService
            .GetLedgerEndAsync(
                Arg.Any<GetLedgerEndRequest>(),
                Arg.Any<Metadata>(),
                Arg.Any<DateTime?>(),
                Arg.Any<CancellationToken>())
            .Returns(new AsyncUnaryCall<GetLedgerEndResponse>(
                Task.FromResult(new GetLedgerEndResponse { Offset = offset }),
                Task.FromResult(new Metadata()),
                () => Status.DefaultSuccess,
                () => new Metadata(),
                () => { }));

    private void StubGetActiveContracts(params GetActiveContractsResponse[] responses) =>
        StubGetActiveContracts(captureRequest: null, responses);

    private void StubGetActiveContracts(
        Action<GetActiveContractsRequest>? captureRequest,
        params GetActiveContractsResponse[] responses) =>
        StubGetActiveContractsCall(new FakeStreamReader<GetActiveContractsResponse>(responses), captureRequest);

    private void StubGetActiveContractsFailure(
        RpcException fault,
        params GetActiveContractsResponse[] responsesBeforeFault) =>
        StubGetActiveContractsCall(
            new FakeStreamReader<GetActiveContractsResponse>(responsesBeforeFault, fault),
            captureRequest: null);

    private void StubGetActiveContractsCall(
        FakeStreamReader<GetActiveContractsResponse> reader,
        Action<GetActiveContractsRequest>? captureRequest)
    {
        var call = new AsyncServerStreamingCall<GetActiveContractsResponse>(
            reader,
            Task.FromResult(new Metadata()),
            () => Status.DefaultSuccess,
            () => new Metadata(),
            () => { });

        _stateService
            .GetActiveContracts(
                Arg.Any<GetActiveContractsRequest>(),
                Arg.Any<Metadata>(),
                Arg.Any<DateTime?>(),
                Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                if (captureRequest is { } capture && callInfo.Arg<GetActiveContractsRequest>() is { } request)
                {
                    capture(request);
                }
                return call;
            });
    }
}
