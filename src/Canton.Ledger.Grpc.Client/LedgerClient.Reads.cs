// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Resilience;
using Canton.Ledger.Kernel.Streams;
using Canton.Ledger.Kernel.Telemetry;
using Canton.Ledger.Kernel.Wire;
using Com.Daml.Ledger.Api.V2;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Streams;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using RuntimeCommands = Daml.Runtime.Commands;

namespace Canton.Ledger.Grpc.Client;

internal sealed partial class LedgerClient
{
    /// <inheritdoc />
    public Task<CreatedContract<T>> GetContractAsync<T>(
        ContractId<T> contractId, RuntimeCommands.SubmitterInfo submitter, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        return GetContractAsyncCore<T>(contractId, submitter, timeout, cancellationToken);
    }

    private async Task<CreatedContract<T>> GetContractAsyncCore<T>(
        ContractId<T> contractId, RuntimeCommands.SubmitterInfo submitter, TimeSpan? timeout, CancellationToken cancellationToken)
        where T : ITemplate, IDamlRecord<T>
    {
        var request = new GetContractRequest { ContractId = contractId.Value };
        request.QueryingParties.AddRange(SubscribeFilterPolicy.FilteredPartyIds(submitter));

        var created = await _invoker.InvokeTracedAsync<LedgerClient, GetContractResponse, Com.Daml.Ledger.Api.V2.CreatedEvent?>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            ContractService.Descriptor,
            "GetContract",
            (headers, deadline, token) => _contractService.GetContractAsync(request, headers, deadline, token),
            response => response.CreatedEvent,
            cancellationToken,
            timeout: timeout,
            configureActivity: activity =>
            {
                activity.SetIdentifierTag(_options, LedgerActivityTagNames.DamlContractId, contractId.Value);
                activity.SetSubmitterTags(submitter, _options);
            }).ConfigureAwait(false);

        try
        {
            return GrpcContractStreamProjector.ProjectCreatedContract<T>(created);
        }
        catch (Exception decodeFailure) when (MalformedResponse.IsWireDecodeFailure(decodeFailure))
        {
            throw RpcCallEnding.Undecodable(decodeFailure).ToException(LedgerCallKind.Read);
        }
    }

    /// <inheritdoc />
    public Task<ContractLifecycle<T>> GetEventsByContractIdAsync<T>(
        ContractId<T> contractId, RuntimeCommands.SubmitterInfo submitter, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        var request = new GetEventsByContractIdRequest
        {
            ContractId = contractId.Value,
            EventFormat = GrpcSubscribeRequestBuilder.BuildEventFormat(
                submitter, GrpcMarkerMatcher<T>.StreamFilterIdentifier(), GrpcMarkerMatcher<T>.IsInterface),
        };

        return _invoker.InvokeTracedAsync<LedgerClient, GetEventsByContractIdResponse, ContractLifecycle<T>>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            EventQueryService.Descriptor,
            "GetEventsByContractId",
            (headers, deadline, token) => _eventQueryService.GetEventsByContractIdAsync(request, headers, deadline, token),
            GrpcContractStreamProjector.ProjectContractLifecycle<T>,
            cancellationToken,
            timeout: timeout,
            configureActivity: activity =>
            {
                activity.SetIdentifierTag(_options, LedgerActivityTagNames.DamlContractId, contractId.Value);
                activity.SetDamlType<T>();
                activity.SetSubmitterTags(submitter, _options);
            });
    }

    /// <inheritdoc />
    public Task<InterfaceContractLifecycle<TInterface, TView>> GetEventsByContractIdAsync<TInterface, TView>(
        ContractId<TInterface> contractId, RuntimeCommands.SubmitterInfo submitter, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView>
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        var request = new GetEventsByContractIdRequest
        {
            ContractId = contractId.Value,
            EventFormat = GrpcSubscribeRequestBuilder.BuildEventFormat(
                submitter, GrpcMarkerMatcher<TInterface>.StreamFilterIdentifier(), SubscribesAsAnInterface),
        };

        return _invoker.InvokeTracedAsync<LedgerClient, GetEventsByContractIdResponse, InterfaceContractLifecycle<TInterface, TView>>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            EventQueryService.Descriptor,
            "GetEventsByContractId",
            (headers, deadline, token) => _eventQueryService.GetEventsByContractIdAsync(request, headers, deadline, token),
            GrpcInterfaceStreamProjector.ProjectContractLifecycle<TInterface, TView>,
            cancellationToken,
            timeout: timeout,
            configureActivity: activity =>
            {
                activity.SetIdentifierTag(_options, LedgerActivityTagNames.DamlContractId, contractId.Value);
                activity.SetDamlType<TInterface>();
                activity.SetSubmitterTags(submitter, _options);
            });
    }

    /// <inheritdoc />
    public Task<RuntimeCommands.DisclosedContract?> GetDisclosureAsync<T>(
        ContractId<T> contractId, RuntimeCommands.SubmitterInfo submitter, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where T : IDamlType
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        return GetDisclosureAsyncCore<T>(contractId, submitter, timeout, cancellationToken);
    }

    private async Task<RuntimeCommands.DisclosedContract?> GetDisclosureAsyncCore<T>(
        ContractId<T> contractId, RuntimeCommands.SubmitterInfo submitter, TimeSpan? timeout, CancellationToken cancellationToken)
        where T : IDamlType
    {
        var request = new GetEventsByContractIdRequest
        {
            ContractId = contractId.Value,
            EventFormat = GrpcSubscribeRequestBuilder.BuildDisclosureEventFormat(submitter),
        };

        try
        {
            return await _invoker.InvokeTracedAsync<LedgerClient, GetEventsByContractIdResponse, RuntimeCommands.DisclosedContract?>(
                LedgerCallKind.Read,
                LedgerCallInvoker.Source,
                EventQueryService.Descriptor,
                "GetEventsByContractId",
                (headers, deadline, token) => _eventQueryService.GetEventsByContractIdAsync(request, headers, deadline, token),
                GrpcContractStreamProjector.DisclosureOf,
                cancellationToken,
                timeout: timeout,
                configureActivity: activity =>
                {
                    activity.SetIdentifierTag(_options, LedgerActivityTagNames.DamlContractId, contractId.Value);
                    activity.SetSubmitterTags(submitter, _options);
                },
                isExpectedFailure: IsContractEventsNotFound).ConfigureAwait(false);
        }
        catch (RpcException notFound) when (IsContractEventsNotFound(notFound))
        {
            return null;
        }
    }

    private static bool IsContractEventsNotFound(RpcException exception) =>
        exception.StatusCode == StatusCode.NotFound
        && DamlErrorParser.Parse(exception) is ParsedLedgerError.Structured { ErrorId: "CONTRACT_EVENTS_NOT_FOUND" };

    /// <inheritdoc />
    public Task<AcsPage<T>> GetActiveContractsPageAsync<T>(
        RuntimeCommands.SubmitterInfo submitter, LedgerOffset? activeAtOffset = null, int? maxPageSize = null, LedgerPageToken? pageToken = null,
        bool includeDisclosure = false, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        // Workaround: Canton 3.5.18's StateService.GetActiveContractsPage reads an active_at_offset of
        // 0 as unset and answers at the ledger end, where its own documentation answers the empty
        // snapshot of ledger begin.
        if (activeAtOffset == LedgerOffset.Begin)
        {
            return Task.FromResult(new AcsPage<T>([], LedgerOffset.Begin, null));
        }

        var request = new GetActiveContractsPageRequest
        {
            EventFormat = GrpcSubscribeRequestBuilder.BuildEventFormat(
                submitter, GrpcMarkerMatcher<T>.StreamFilterIdentifier(), GrpcMarkerMatcher<T>.IsInterface, includeDisclosure),
            IncludeIncompleteReassignments = true,
        };
        if (activeAtOffset is { } offset) request.ActiveAtOffset = offset.Value;
        if (maxPageSize is { } pageSize) request.MaxPageSize = pageSize;
        if (pageToken is not null) request.PageToken = ToWireToken(pageToken);

        return _invoker.InvokeTracedAsync<LedgerClient, GetActiveContractsPageResponse, AcsPage<T>>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            StateService.Descriptor,
            "GetActiveContractsPage",
            (headers, deadline, token) => _stateService.GetActiveContractsPageAsync(request, headers, deadline, token),
            ProjectAcsPage<T>,
            cancellationToken,
            timeout: timeout,
            configureActivity: activity =>
            {
                activity.SetDamlType<T>();
                activity.SetSubmitterTags(submitter, _options);
            });
    }

    private AcsPage<T> ProjectAcsPage<T>(GetActiveContractsPageResponse response)
        where T : ITemplate, IDamlRecord<T>
    {
        var activeAt = LedgerWireConversions.ToLedgerOffset(response.ActiveAtOffset);
        var entries = new List<AcsSnapshotEntry<T>>();
        foreach (var wireEntry in response.ActiveContracts)
        {
            var disclosure = GrpcContractStreamProjector.DisclosureOf(wireEntry);
            entries.AddRange(GrpcContractStreamProjector
                .ProjectActiveContractEntry<T>(wireEntry, _logger, activeAt)
                .Select(projected => ContractSnapshotEntryArms<T>.From(projected, disclosure)));
        }

        return new AcsPage<T>(entries, activeAt, FromWireToken(response.HasNextPageToken ? response.NextPageToken : null));
    }

    /// <inheritdoc />
    public Task<PrunedOffsets> GetLatestPrunedOffsetsAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        return _invoker.InvokeTracedAsync<LedgerClient, GetLatestPrunedOffsetsResponse, PrunedOffsets>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            StateService.Descriptor,
            "GetLatestPrunedOffsets",
            (headers, deadline, token) => _stateService.GetLatestPrunedOffsetsAsync(new GetLatestPrunedOffsetsRequest(), headers, deadline, token),
            response => new PrunedOffsets(
                LedgerWireConversions.ToLedgerOffset(response.ParticipantPrunedUpToInclusive),
                LedgerWireConversions.ToLedgerOffset(response.AllDivulgedContractsPrunedUpToInclusive)),
            cancellationToken,
            timeout: timeout);
    }

    /// <inheritdoc />
    public Task<LedgerOffset> ConvertRecordTimeToOffsetAsync(
        DateTimeOffset recordTime, SynchronizerId synchronizerId, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        var request = new ConvertRecordTimeToOffsetRequest
        {
            RecordTime = Timestamp.FromDateTimeOffset(recordTime),
            SynchronizerId = synchronizerId.Value,
        };

        return _invoker.InvokeTracedAsync<LedgerClient, ConvertRecordTimeToOffsetResponse, LedgerOffset>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            StateService.Descriptor,
            "ConvertRecordTimeToOffset",
            (headers, deadline, token) => _stateService.ConvertRecordTimeToOffsetAsync(request, headers, deadline, token),
            response => LedgerWireConversions.ToLedgerOffset(response.Offset),
            cancellationToken,
            timeout: timeout);
    }

    /// <inheritdoc />
    public Task<UpdatesPage> GetUpdatesPageAsync(
        RuntimeCommands.SubmitterInfo submitter, LedgerOffset? beginExclusive = null, LedgerOffset? endInclusive = null, int? maxPageSize = null,
        bool descendingOrder = false, LedgerPageToken? pageToken = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        var request = new GetUpdatesPageRequest
        {
            UpdateFormat = GrpcSubscribeRequestBuilder.BuildTransactionUpdateFormat(submitter),
            DescendingOrder = descendingOrder,
        };
        if (beginExclusive is { } begin) request.BeginOffsetExclusive = begin.Value;
        if (endInclusive is { } end) request.EndOffsetInclusive = end.Value;
        if (maxPageSize is { } pageSize) request.MaxPageSize = pageSize;
        if (pageToken is not null) request.PageToken = ToWireToken(pageToken);

        return _invoker.InvokeTracedAsync<LedgerClient, GetUpdatesPageResponse, UpdatesPage>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            UpdateService.Descriptor,
            "GetUpdatesPage",
            (headers, deadline, token) => _updateService.GetUpdatesPageAsync(request, headers, deadline, token),
            ProjectUpdatesPage,
            cancellationToken,
            timeout: timeout,
            configureActivity: activity => activity.SetSubmitterTags(submitter, _options));
    }

    private static UpdatesPage ProjectUpdatesPage(GetUpdatesPageResponse response) =>
        new(
            response.Updates
                .Select((update, index) => ProjectPointRead(update, $"page position {index}", GrpcTransactionResultProjector.ProjectAcsDelta))
                .ToList(),
            LedgerWireConversions.ToLedgerOffset(response.LowestPageOffsetExclusive),
            LedgerWireConversions.ToLedgerOffset(response.HighestPageOffsetInclusive),
            FromWireToken(response.HasNextPageToken ? response.NextPageToken : null));

    /// <inheritdoc />
    public IAsyncEnumerable<CompletionStreamEvent> GetCompletionsAsync(
        IEnumerable<Party> parties, LedgerOffset? beginExclusiveOffset = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parties);

        var request = new GetCompletionsRequest { BeginExclusive = (beginExclusiveOffset ?? LedgerOffset.Begin).Value };
        request.Parties.AddRange(parties.Select(party => party.Value).Distinct());
        return GetCompletionsAsyncCore(request, cancellationToken);
    }

    private async IAsyncEnumerable<CompletionStreamEvent> GetCompletionsAsyncCore(
        GetCompletionsRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var activity = LedgerActivitySource.StartActivity<LedgerClient>(LedgerCallInvoker.Source);
        _invoker.TagServerCall(activity, CommandCompletionService.Descriptor, "GetCompletions");
        activity?.SetTag(LedgerActivityTagNames.CantonFromOffset, request.BeginExclusive);

        LogCompletionStreamStarted(_logger, request.BeginExclusive);

        var opening = await _invoker.OpenStreamAsync(activity, cancellationToken).ConfigureAwait(false);
        if (opening.Fault is { } openingFault)
        {
            LogCompletionStreamError(_logger, openingFault.Status, _options.StatusDescriptionOf(openingFault.Status, openingFault.Message));
            yield return new CompletionStreamEvent.StreamError(
                openingFault.Status, openingFault.Message, openingFault.Category, openingFault.ErrorId, openingFault.SourceException);
            yield break;
        }

        using var call = _commandCompletionService.GetCompletions(
            request,
            headers: opening.Headers,
            deadline: null,
            cancellationToken: cancellationToken);

        await foreach (var completionEvent in DrainCompletionStreamAsync(call.ResponseStream, activity, cancellationToken).ConfigureAwait(false))
        {
            yield return completionEvent;
        }
    }

    private static ByteString ToWireToken(LedgerPageToken token) => ByteString.FromBase64(token.Value);

    private static LedgerPageToken? FromWireToken(ByteString? token) =>
        token is { IsEmpty: false } ? new LedgerPageToken(token.ToBase64()) : null;
}
