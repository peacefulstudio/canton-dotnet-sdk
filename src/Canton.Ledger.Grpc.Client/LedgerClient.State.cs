// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Resilience;
using Canton.Ledger.Kernel.Telemetry;
using Canton.Ledger.Kernel.Wire;
using Com.Daml.Ledger.Api.V2;
using Daml.Runtime;
using Daml.Runtime.Data;

namespace Canton.Ledger.Grpc.Client;

internal sealed partial class LedgerClient
{
    /// <inheritdoc />
    public Task<LedgerOffset> GetLedgerEndAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        return _invoker.ExecuteTracedAsync<LedgerClient, LedgerOffset>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            StateService.Descriptor,
            "GetLedgerEnd",
            async (activity, token) =>
            {
                var response = await _invoker.InvokeAsync(
                    (headers, deadline, callToken) => _stateService.GetLedgerEndAsync(new GetLedgerEndRequest(), headers, deadline, callToken),
                    token,
                    timeout).ConfigureAwait(false);
                activity?.SetTag(LedgerActivityTagNames.CantonOffset, response.Offset);
                return LedgerWireConversions.ToLedgerOffset(response.Offset);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConnectedSynchronizer>> GetConnectedSynchronizersAsync(
        Party? party = null,
        string? participantId = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        var request = new GetConnectedSynchronizersRequest();
        if (party is { } requestedParty)
            request.Party = requestedParty.Value;
        if (participantId is not null)
            request.ParticipantId = participantId;

        return _invoker.InvokeTracedAsync<LedgerClient, GetConnectedSynchronizersResponse, IReadOnlyList<ConnectedSynchronizer>>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            StateService.Descriptor,
            "GetConnectedSynchronizers",
            (headers, deadline, token) => _stateService.GetConnectedSynchronizersAsync(request, headers, deadline, token),
            response => response.ConnectedSynchronizers
                .Select(s => new ConnectedSynchronizer(s.SynchronizerAlias, s.SynchronizerId, GrpcEnumMaps.SynchronizerPermissions.FromWire(s.Permission)))
                .ToList(),
            cancellationToken,
            timeout: timeout,
            configureActivity: activity =>
            {
                if (party is { } taggedParty)
                    activity.SetIdentifierTag(_options, LedgerActivityTagNames.CantonPartyId, taggedParty.Value);
                if (participantId is not null)
                    activity?.SetTag(LedgerActivityTagNames.CantonParticipantId, participantId);
            });
    }

    /// <inheritdoc />
    public Task<string> GetLedgerApiVersionAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        return _invoker.InvokeTracedAsync<LedgerClient, GetLedgerApiVersionResponse, string>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            VersionService.Descriptor,
            "GetLedgerApiVersion",
            (headers, deadline, token) => _versionService.GetLedgerApiVersionAsync(new GetLedgerApiVersionRequest(), headers, deadline, token),
            response => response.Version,
            cancellationToken,
            timeout: timeout);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> GetJwksAsync(
        SynchronizerId synchronizerId,
        Party party,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        PerCallTimeout.ThrowIfInvalid(timeout);

        var request = new GetJwksRequest { SynchronizerId = synchronizerId.Value, PartyId = party.Value };

        return _invoker.InvokeTracedAsync<LedgerClient, GetJwksResponse, IReadOnlyList<string>>(
            LedgerCallKind.Read,
            LedgerCallInvoker.Source,
            JoseService.Descriptor,
            "GetJwks",
            (headers, deadline, token) => _joseService.GetJwksAsync(request, headers, deadline, token),
            response => response.Keys.ToList(),
            cancellationToken,
            timeout: timeout,
            configureActivity: activity => activity.SetIdentifierTag(_options, LedgerActivityTagNames.CantonPartyId, party.Value));
    }
}
