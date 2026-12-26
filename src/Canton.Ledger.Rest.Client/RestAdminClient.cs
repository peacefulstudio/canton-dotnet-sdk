// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Globalization;
using System.Net;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Telemetry;
using Canton.Ledger.Kernel.Wire;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Canton.Ledger.Rest.Client;

internal sealed partial class RestAdminClient : IAdminClient
{
    private const int PageSize = 100;
    private const string ParticipantIdPath = "/v2/parties/participant-id";
    private const string PartiesPath = "/v2/parties";
    private const string UsersPath = "/v2/users";
    private const string AuthenticatedUserPath = "/v2/authenticated-user";
    private const string PackagesPath = "/v2/packages";
    private const string PackageHashHeader = "Canton-Package-Hash";
    private const string VettedPackagesPath = "/v2/package-vetting/list";
    private const string UpdateVettedPackagesPath = "/v2/package-vetting/update";
    private const string IdentityProviderConfigsPath = "/v2/idps";
    private const string PartyPathTemplate = "/v2/parties/{party}";
    private const string UserPathTemplate = "/v2/users/{userId}";
    private const string UserRightsPathTemplate = "/v2/users/{userId}/rights";
    private const string UserIdentityProviderPathTemplate = "/v2/users/{userId}/identity-provider-id";
    private const string IdentityProviderConfigPathTemplate = "/v2/idps/{identityProviderId}";
    private const string PackagePathTemplate = "/v2/packages/{packageId}";
    private const string DarsPath = "/v2/dars";
    private const string ValidateDarPath = "/v2/dars/validate";

    private const string AuthenticatedUserDotSegmentUnsupported =
        "ListUserRightsAsync for the authenticated user is not available over the JSON Ledger API: the authenticated user's id is '.' or '..', which cannot be addressed over the JSON Ledger API because HTTP removes such a path segment. Use the gRPC IAdminClient registered by AddAdminClient.";

    private const string ListKnownPackagesUnsupported =
        "ListKnownPackagesAsync is not available over the JSON Ledger API: it serves no route for PackageManagementService.ListKnownPackages. Use ListVettedPackagesAsync, or the gRPC IAdminClient registered by AddAdminClient.";

    private const string UpdatePartyIdentityProviderIdUnsupported =
        "UpdatePartyIdentityProviderIdAsync is not available over the JSON Ledger API: it serves no route for PartyManagementService.UpdatePartyIdentityProviderId. Use the gRPC IAdminClient registered by AddAdminClient.";

    private const string DeleteUserWithIdentityProviderUnsupported =
        "DeleteUserAsync with an identityProviderId is not available over the JSON Ledger API: REST has no identity-provider-scoped user delete (DELETE /v2/users/{user-id} takes no query parameter). Use the gRPC IAdminClient registered by AddAdminClient.";

    private const string GetCommandStatusUnsupported =
        "GetCommandStatusAsync is not available over the JSON Ledger API: it serves no route for CommandInspectionService.GetCommandStatus. Use the gRPC IAdminClient registered by AddAdminClient.";

    private const string PruneUnsupported =
        "PruneAsync is not available over the JSON Ledger API: it serves no route for ParticipantPruningService.Prune. Use the gRPC IAdminClient registered by AddAdminClient.";

    private static readonly ActivitySource ActivitySource = LedgerActivitySource.Create<RestAdminClient>();

    private readonly RestCallEnvelope _calls;
    private readonly ILogger _logger;
    private readonly bool _emitPartyAndContractSpanTags;

    internal RestAdminClient(
        IHttpClientFactory httpClientFactory,
        ILogger<RestAdminClient>? logger = null,
        IOptions<RestLedgerClientOptions>? options = null)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);

        _emitPartyAndContractSpanTags = options?.Value.EmitPartyAndContractSpanTags ?? false;
        _logger = (logger ?? NullLogger<RestAdminClient>.Instance).RedactingExceptionsUnless(_emitPartyAndContractSpanTags);
        _calls = new RestCallEnvelope(
            httpClientFactory,
            _logger,
            options?.Value.MaxResponseBodyBytes ?? RestLedgerClientOptions.DefaultMaxResponseBodyBytes,
            options is null ? RestLedgerClientOptions.DefaultTimeout : options.Value.Timeout);
    }

    public Task<string> GetParticipantIdAsync(CancellationToken cancellationToken = default) =>
        TracedAsync(nameof(GetParticipantIdAsync), () => _calls.SendAsync<Raw.GetParticipantIdResponse, string>(
            Read(ParticipantIdPath, "participant id"),
            response => response.ParticipantId,
            timeout: null,
            cancellationToken));

    public Task<PartyDetails> AllocatePartyAsync(
        string partyIdHint,
        SynchronizerId? synchronizerId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(partyIdHint);

        return TracedAsync(nameof(AllocatePartyAsync), () => AllocatePartyCoreAsync(partyIdHint, synchronizerId, cancellationToken));
    }

    private async Task<PartyDetails> AllocatePartyCoreAsync(
        string partyIdHint,
        SynchronizerId? synchronizerId,
        CancellationToken cancellationToken)
    {
        if (_emitPartyAndContractSpanTags)
        {
            LogAllocatingParty(_logger, partyIdHint);
        }
        else
        {
            LogAllocatingParty(_logger);
        }

        var request = new Raw.AllocatePartyRequest { PartyIdHint = partyIdHint };
        if (synchronizerId is { } synchronizer)
            request.SynchronizerId = synchronizer.Value;

        var details = await _calls.SendAsync<Raw.AllocatePartyResponse, PartyDetails>(
            Mutate(HttpMethod.Post, PartiesPath, request, "allocated party"),
            response => FromWire(response.PartyDetails),
            timeout: null,
            cancellationToken).ConfigureAwait(false);

        if (_emitPartyAndContractSpanTags)
            LogPartyAllocated(_logger, details.Party.Value);
        else
            LogPartyAllocatedWithoutId(_logger);
        return details;
    }

    public Task<IReadOnlyList<PartyDetails>> GetPartiesAsync(
        IEnumerable<Party> parties,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parties);

        var paths = parties.Select(party => PartyPath(party, nameof(parties))).ToList();
        return TracedAsync(nameof(GetPartiesAsync), () => GetPartiesCoreAsync(paths, cancellationToken));
    }

    private async Task<IReadOnlyList<PartyDetails>> GetPartiesCoreAsync(
        IReadOnlyList<string> partyPaths,
        CancellationToken cancellationToken)
    {
        var details = new List<PartyDetails>(partyPaths.Count);
        foreach (var partyPath in partyPaths)
        {
            details.AddRange(await _calls.SendAsync<Raw.GetPartiesResponse, IReadOnlyList<PartyDetails>>(
                Read(partyPath, "party details", PartyPathTemplate),
                response => (response.PartyDetails ?? []).Select(FromWire).ToList(),
                timeout: null,
                cancellationToken).ConfigureAwait(false));
        }

        return details;
    }

    public Task<IReadOnlyList<PartyDetails>> ListKnownPartiesAsync(CancellationToken cancellationToken = default) =>
        TracedAsync(nameof(ListKnownPartiesAsync), () => FetchAllPagesAsync(
            "ListKnownParties",
            (pageToken, budget) => _calls.SendAsync<Raw.ListKnownPartiesResponse, Page<PartyDetails>>(
                Read(PagedPath(PartiesPath, pageToken), "known parties"),
                (response, bytes) => Received(
                    budget, bytes, (response.PartyDetails ?? []).Select(FromWire).ToList(), response.NextPageToken),
                timeout: null,
                cancellationToken)));

    public Task<UserDetails> CreateUserAsync(
        string userId,
        Party? primaryParty,
        IEnumerable<UserRight>? rights = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        var user = new Raw.User { Id = userId };
        if (primaryParty is { } party)
            user.PrimaryParty = party.Value;

        var request = new Raw.CreateUserRequest { User = user, Rights = (rights ?? []).Select(ToWire).ToList() };
        return TracedAsync(
            nameof(CreateUserAsync),
            () => CreateUserCoreAsync(request, cancellationToken),
            UserIdTag(userId));
    }

    private async Task<UserDetails> CreateUserCoreAsync(Raw.CreateUserRequest request, CancellationToken cancellationToken)
    {
        if (_emitPartyAndContractSpanTags)
        {
            LogCreatingUser(_logger, request.User.Id);
        }
        else
        {
            LogCreatingUser(_logger);
        }

        var details = await _calls.SendAsync<Raw.CreateUserResponse, UserDetails>(
            Mutate(HttpMethod.Post, UsersPath, request, "created user"),
            response => FromWire(response.User),
            timeout: null,
            cancellationToken).ConfigureAwait(false);

        if (_emitPartyAndContractSpanTags)
            LogUserCreated(_logger, request.User.Id);
        else
            LogUserCreatedWithoutId(_logger);
        return details;
    }

    public Task<UserDetails?> GetUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userId);

        var path = userId.Length == 0 ? AuthenticatedUserPath : UserPath(userId, nameof(userId));
        return TracedAsync(
            nameof(GetUserAsync),
            () => NullWhenNotFoundAsync(GetUserCoreAsync(path, cancellationToken)),
            UserIdTag(userId));
    }

    private Task<UserDetails?> GetUserCoreAsync(string path, CancellationToken cancellationToken) =>
        _calls.SendAsync<Raw.GetUserResponse, UserDetails?>(
            Read(path, "user", path == AuthenticatedUserPath ? null : UserPathTemplate),
            response => FromWire(response.User),
            timeout: null,
            cancellationToken);

    public Task GrantUserRightsAsync(
        string userId,
        IEnumerable<UserRight> rights,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(rights);

        var path = UserRightsPath(userId, nameof(userId));
        var request = new Raw.GrantUserRightsRequest { UserId = userId, Rights = rights.Select(ToWire).ToList() };
        return TracedAsync(
            nameof(GrantUserRightsAsync),
            () => GrantUserRightsCoreAsync(path, request, cancellationToken),
            UserIdTag(userId));
    }

    private async Task<Raw.GrantUserRightsResponse> GrantUserRightsCoreAsync(
        string path,
        Raw.GrantUserRightsRequest request,
        CancellationToken cancellationToken)
    {
        var response = await _calls.SendAsync<Raw.GrantUserRightsResponse, Raw.GrantUserRightsResponse>(
            Mutate(HttpMethod.Post, path, request, "granted rights", UserRightsPathTemplate),
            granted => granted,
            timeout: null,
            cancellationToken).ConfigureAwait(false);

        if (_emitPartyAndContractSpanTags)
            LogRightsGranted(_logger, request.UserId);
        else
            LogRightsGrantedWithoutId(_logger);
        return response;
    }

    public Task RevokeUserRightsAsync(
        string userId,
        IEnumerable<UserRight> rights,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(rights);

        var path = UserRightsPath(userId, nameof(userId));
        var request = new Raw.RevokeUserRightsRequest { UserId = userId, Rights = rights.Select(ToWire).ToList() };
        return TracedAsync(
            nameof(RevokeUserRightsAsync),
            () => RevokeUserRightsCoreAsync(path, request, cancellationToken),
            UserIdTag(userId));
    }

    private async Task<Raw.RevokeUserRightsResponse> RevokeUserRightsCoreAsync(
        string path,
        Raw.RevokeUserRightsRequest request,
        CancellationToken cancellationToken)
    {
        var response = await _calls.SendAsync<Raw.RevokeUserRightsResponse, Raw.RevokeUserRightsResponse>(
            Mutate(HttpMethod.Patch, path, request, "revoked rights", UserRightsPathTemplate),
            revoked => revoked,
            timeout: null,
            cancellationToken).ConfigureAwait(false);

        if (_emitPartyAndContractSpanTags)
            LogRightsRevoked(_logger, request.UserId);
        else
            LogRightsRevokedWithoutId(_logger);
        return response;
    }

    public Task<IReadOnlyList<UserRight>?> ListUserRightsAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userId);

        var path = userId.Length == 0 ? null : UserRightsPath(userId, nameof(userId));
        return TracedAsync(
            nameof(ListUserRightsAsync),
            () => NullWhenNotFoundAsync(ListUserRightsCoreAsync(path, cancellationToken)),
            UserIdTag(userId));
    }

    private async Task<IReadOnlyList<UserRight>?> ListUserRightsCoreAsync(string? path, CancellationToken cancellationToken)
    {
        var rightsPath = path ?? await AuthenticatedUserRightsPathAsync(cancellationToken).ConfigureAwait(false);

        return await _calls.SendAsync<Raw.ListUserRightsResponse, IReadOnlyList<UserRight>?>(
            Read(rightsPath, "user rights", UserRightsPathTemplate),
            response => (response.Rights ?? []).Select(FromWire).ToList(),
            timeout: null,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> AuthenticatedUserRightsPathAsync(CancellationToken cancellationToken)
    {
        var authenticatedUserId = (await GetUserCoreAsync(AuthenticatedUserPath, cancellationToken).ConfigureAwait(false))?.UserId
            ?? string.Empty;
        return RestPathSegment.IsDotSegment(authenticatedUserId)
            ? throw new NotSupportedException(AuthenticatedUserDotSegmentUnsupported)
            : UserRightsPath(authenticatedUserId, "userId");
    }

    public Task<IReadOnlyList<UserDetails>> ListUsersAsync(CancellationToken cancellationToken = default) =>
        TracedAsync(nameof(ListUsersAsync), () => FetchAllPagesAsync(
            "ListUsers",
            (pageToken, budget) => _calls.SendAsync<Raw.ListUsersResponse, Page<UserDetails>>(
                Read(PagedPath(UsersPath, pageToken), "users"),
                (response, bytes) => Received(
                    budget, bytes, (response.Users ?? []).Select(FromWire).ToList(), response.NextPageToken),
                timeout: null,
                cancellationToken)));

    public Task<UserDetails> UpdateUserAsync(
        string userId,
        UserUpdate update,
        string? identityProviderId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(update);

        var path = UserPath(userId, nameof(userId));
        var user = new Raw.User
        {
            Id = userId,
            PrimaryParty = update.PrimaryParty?.Value ?? string.Empty,
            IsDeactivated = update.IsDeactivated,
            PrimaryPartyAuthentication = update.PrimaryPartyAuthentication,
        };
        if (identityProviderId is not null)
            user.IdentityProviderId = identityProviderId;
        if (ToWireMetadata(update.Annotations) is { } metadata)
            user.Metadata = metadata;
        var request = new WireUpdateUserRequest(user, new WireFieldMask(update.UpdatePaths()));

        return TracedAsync(
            nameof(UpdateUserAsync),
            () => _calls.SendAsync<Raw.UpdateUserResponse, UserDetails>(
                Mutate(HttpMethod.Patch, path, request, "updated user", UserPathTemplate),
                response => FromWire(response.User),
                timeout: null,
                cancellationToken),
            UserIdTag(userId));
    }

    public Task DeleteUserAsync(
        string userId,
        string? identityProviderId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        if (identityProviderId is { Length: > 0 })
            return Task.FromException(new NotSupportedException(DeleteUserWithIdentityProviderUnsupported));

        var path = UserPath(userId, nameof(userId));
        return TracedAsync(
            nameof(DeleteUserAsync),
            () => _calls.SendAsync(
                new RestCall(HttpMethod.Delete, path, Body: null, MissingBody("user deletion"), MalformedBody("user deletion"), LedgerCallKind.EffectAppliedWrite, Replayable: false, PathTemplate: UserPathTemplate),
                IgnoreBodyAsync,
                timeout: null,
                cancellationToken),
            UserIdTag(userId));
    }

    public Task UpdateUserIdentityProviderIdAsync(
        string userId,
        string? sourceIdentityProviderId,
        string? targetIdentityProviderId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        var path = $"{UserPath(userId, nameof(userId))}/identity-provider-id";
        var request = new Raw.UpdateUserIdentityProviderIdRequest { UserId = userId };
        if (sourceIdentityProviderId is not null)
            request.SourceIdentityProviderId = sourceIdentityProviderId;
        if (targetIdentityProviderId is not null)
            request.TargetIdentityProviderId = targetIdentityProviderId;
        return TracedAsync(
            nameof(UpdateUserIdentityProviderIdAsync),
            () => _calls.SendAsync(
                Mutate(HttpMethod.Patch, path, request, "user identity provider update", UserIdentityProviderPathTemplate),
                IgnoreBodyAsync,
                timeout: null,
                cancellationToken),
            UserIdTag(userId));
    }

    public Task<PartyDetails> UpdatePartyDetailsAsync(
        Party party,
        PartyUpdate update,
        string? identityProviderId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        var path = PartyPath(party, nameof(party));
        var details = new Raw.PartyDetails { Party = party.Value };
        if (identityProviderId is not null)
            details.IdentityProviderId = identityProviderId;
        if (ToWireMetadata(update.Annotations) is { } metadata)
            details.LocalMetadata = metadata;
        var request = new WireUpdatePartyDetailsRequest(details, new WireFieldMask(update.UpdatePaths()));

        return TracedAsync(
            nameof(UpdatePartyDetailsAsync),
            () => _calls.SendAsync<Raw.UpdatePartyDetailsResponse, PartyDetails>(
                Mutate(HttpMethod.Patch, path, request, "updated party", PartyPathTemplate),
                response => FromWire(response.PartyDetails),
                timeout: null,
                cancellationToken));
    }

    public Task UpdatePartyIdentityProviderIdAsync(
        Party party,
        string? sourceIdentityProviderId,
        string? targetIdentityProviderId,
        CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException(UpdatePartyIdentityProviderIdUnsupported));

    public Task<IReadOnlyList<CommandStatus>> GetCommandStatusAsync(
        string commandIdPrefix = "",
        CommandState state = CommandState.Unspecified,
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        Task.FromException<IReadOnlyList<CommandStatus>>(new NotSupportedException(GetCommandStatusUnsupported));

    private static Raw.ObjectMeta? ToWireMetadata(IReadOnlyDictionary<string, string>? annotations) =>
        annotations is null
            ? null
            : new Raw.ObjectMeta { Annotations = new Dictionary<string, string>(annotations) };

    public Task<IReadOnlyList<PackageDetails>> ListKnownPackagesAsync(CancellationToken cancellationToken = default) =>
        Task.FromException<IReadOnlyList<PackageDetails>>(new NotSupportedException(ListKnownPackagesUnsupported));

    public Task<PackageArchive> GetPackageAsync(string packageId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);

        var path = $"{PackagesPath}/{RestPathSegment.Of(packageId, nameof(packageId))}";
        return TracedAsync(
            nameof(GetPackageAsync),
            () => _calls.SendAsync(
                new RestCall(
                    HttpMethod.Get,
                    path,
                    Body: null,
                    MissingBody("package archive"),
                    MalformedBody("package archive"),
                    LedgerCallKind.Read,
                    Accept: RestCallEnvelope.OctetStream,
                    PathTemplate: PackagePathTemplate),
                ReadPackageArchiveAsync,
                timeout: null,
                cancellationToken),
            (LedgerActivityTagNames.DamlPackageId, packageId));
    }

    private async Task<PackageArchive> ReadPackageArchiveAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.Headers.TryGetValues(PackageHashHeader, out var hashes) || hashes.FirstOrDefault() is not { } hash)
            throw MalformedResponse.WithDetail($"The response carries no {PackageHashHeader} header.");

        var payload = await _calls.ReadBodyBytesAsync(response, cancellationToken).ConfigureAwait(false);
        return new PackageArchive(payload, hash, HashFunction.Sha256);
    }

    public Task<IdentityProviderConfig> CreateIdentityProviderConfigAsync(
        IdentityProviderConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        var request = new Raw.CreateIdentityProviderConfigRequest { IdentityProviderConfig = ToWire(config) };
        return TracedAsync(
            nameof(CreateIdentityProviderConfigAsync),
            () => _calls.SendAsync<Raw.CreateIdentityProviderConfigResponse, IdentityProviderConfig>(
                Mutate(HttpMethod.Post, IdentityProviderConfigsPath, request, "created identity provider config"),
                response => FromWire(response.IdentityProviderConfig),
                timeout: null,
                cancellationToken));
    }

    public Task<IdentityProviderConfig?> GetIdentityProviderConfigAsync(
        string identityProviderId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identityProviderId);

        var path = IdentityProviderConfigPath(identityProviderId, nameof(identityProviderId));
        return TracedAsync(
            nameof(GetIdentityProviderConfigAsync),
            () => NullWhenNotFoundAsync(_calls.SendAsync<Raw.GetIdentityProviderConfigResponse, IdentityProviderConfig?>(
                Read(path, "identity provider config", IdentityProviderConfigPathTemplate),
                response => FromWire(response.IdentityProviderConfig),
                timeout: null,
                cancellationToken)));
    }

    public Task<IReadOnlyList<IdentityProviderConfig>> ListIdentityProviderConfigsAsync(
        CancellationToken cancellationToken = default) =>
        TracedAsync(nameof(ListIdentityProviderConfigsAsync), () => _calls.SendAsync<Raw.ListIdentityProviderConfigsResponse, IReadOnlyList<IdentityProviderConfig>>(
            Read(IdentityProviderConfigsPath, "identity provider configs"),
            response => (response.IdentityProviderConfigs ?? []).Select(FromWire).ToList(),
            timeout: null,
            cancellationToken));

    public Task<IdentityProviderConfig> UpdateIdentityProviderConfigAsync(
        string identityProviderId,
        IdentityProviderConfigUpdate update,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identityProviderId);
        ArgumentNullException.ThrowIfNull(update);

        var path = IdentityProviderConfigPath(identityProviderId, nameof(identityProviderId));
        var config = new Raw.IdentityProviderConfig
        {
            IdentityProviderId = identityProviderId,
            IsDeactivated = update.IsDeactivated,
            Issuer = update.Issuer ?? string.Empty,
            JwksUrl = update.JwksUrl ?? string.Empty,
            Audience = update.Audience ?? string.Empty,
        };
        var request = new WireUpdateIdentityProviderConfigRequest(config, new WireFieldMask(update.UpdatePaths()));

        return TracedAsync(
            nameof(UpdateIdentityProviderConfigAsync),
            () => _calls.SendAsync<Raw.UpdateIdentityProviderConfigResponse, IdentityProviderConfig>(
                Mutate(HttpMethod.Patch, path, request, "updated identity provider config", IdentityProviderConfigPathTemplate),
                response => FromWire(response.IdentityProviderConfig),
                timeout: null,
                cancellationToken));
    }

    public Task DeleteIdentityProviderConfigAsync(
        string identityProviderId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identityProviderId);

        var path = IdentityProviderConfigPath(identityProviderId, nameof(identityProviderId));
        return TracedAsync(
            nameof(DeleteIdentityProviderConfigAsync),
            () => _calls.SendAsync(
                new RestCall(
                    HttpMethod.Delete,
                    path,
                    Body: null,
                    MissingBody("identity provider config deletion"),
                    MalformedBody("identity provider config deletion"),
                    LedgerCallKind.EffectAppliedWrite,
                    Replayable: false,
                    PathTemplate: IdentityProviderConfigPathTemplate),
                IgnoreBodyAsync,
                timeout: null,
                cancellationToken));
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="expectedTopologySerial"/> names a prior serial above the <see cref="int.MaxValue"/> the
    /// JSON Ledger API accepts.
    /// </exception>
    public Task<VettedPackagesUpdateResult> UpdateVettedPackagesAsync(
        IReadOnlyList<VettedPackagesChange> changes,
        bool dryRun = false,
        SynchronizerId? synchronizerId = null,
        ExpectedTopologySerial? expectedTopologySerial = null,
        VettingOverrides safetyOverrides = VettingOverrides.None,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (expectedTopologySerial?.Prior is { } prior)
            ArgumentOutOfRangeException.ThrowIfGreaterThan(prior, (uint)int.MaxValue, nameof(expectedTopologySerial));

        var request = new WireUpdateVettedPackagesRequest(
            changes.Select(ToWire).ToList(),
            dryRun,
            synchronizerId?.Value,
            expectedTopologySerial is null ? null : ToWire(expectedTopologySerial),
            ToWireForceFlags(safetyOverrides));

        return TracedAsync(
            nameof(UpdateVettedPackagesAsync),
            () => _calls.SendAsync<Raw.UpdateVettedPackagesResponse, VettedPackagesUpdateResult>(
                Mutate(HttpMethod.Post, UpdateVettedPackagesPath, request, "vetted packages update") with
                {
                    Kind = dryRun ? LedgerCallKind.Read : LedgerCallKind.EffectAppliedWrite,
                },
                response => new VettedPackagesUpdateResult(
                    FromWireSnapshot(response.PastVettedPackages),
                    FromWireSnapshot(response.NewVettedPackages)),
                timeout: null,
                cancellationToken));
    }

    public Task PruneAsync(
        long pruneUpTo,
        string? submissionId = null,
        bool pruneAllDivulgedContracts = false,
        CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException(PruneUnsupported));

    public Task<IReadOnlyList<VettedPackage>> ListVettedPackagesAsync(
        IEnumerable<string>? packageNamePrefixes = null,
        CancellationToken cancellationToken = default)
    {
        var prefixes = packageNamePrefixes?.ToList();
        var filter = prefixes is { Count: > 0 }
            ? new Raw.PackageMetadataFilter { PackageNamePrefixes = prefixes }
            : null;

        return TracedAsync(nameof(ListVettedPackagesAsync), () => FetchAllPagesAsync(
            "ListVettedPackages",
            (pageToken, budget) => _calls.SendAsync<Raw.ListVettedPackagesResponse, Page<VettedPackage>>(
                new RestCall(
                    HttpMethod.Post,
                    VettedPackagesPath,
                    VettedPackagesPage(filter, pageToken),
                    MissingBody("vetted packages"),
                    MalformedBody("vetted packages"),
                    LedgerCallKind.Read),
                (response, bytes) => Received(
                    budget, bytes, (response.VettedPackages ?? []).SelectMany(FromWire).ToList(), response.NextPageToken),
                timeout: null,
                cancellationToken)));
    }

    private static Raw.ListVettedPackagesRequest VettedPackagesPage(Raw.PackageMetadataFilter? filter, string pageToken)
    {
        var request = new Raw.ListVettedPackagesRequest();
        if (filter is not null)
            request.PackageMetadataFilter = filter;
        if (pageToken.Length > 0)
            request.PageToken = pageToken;
        return request;
    }

    public Task UploadDarAsync(
        byte[] darFile,
        string? submissionId = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfNullOrEmpty(darFile);

        return TracedAsync(nameof(UploadDarAsync), () => UploadDarCoreAsync(darFile, synchronizerId: null, cancellationToken));
    }

    public Task UploadDarAsync(
        byte[] darFile,
        SynchronizerId synchronizerId,
        string? submissionId,
        CancellationToken cancellationToken = default)
    {
        ThrowIfNullOrEmpty(darFile);

        return TracedAsync(nameof(UploadDarAsync), () => UploadDarCoreAsync(darFile, synchronizerId, cancellationToken));
    }

    private async Task<bool> UploadDarCoreAsync(byte[] darFile, SynchronizerId? synchronizerId, CancellationToken cancellationToken)
    {
        LogUploadingDar(_logger, darFile.Length);

        await _calls.SendAsync(
            new RestCall(HttpMethod.Post, DarPath(DarsPath, synchronizerId), darFile, MissingBody("DAR upload"), MalformedBody("DAR upload"), LedgerCallKind.EffectAppliedWrite, Replayable: false),
            IgnoreBodyAsync,
            timeout: null,
            cancellationToken).ConfigureAwait(false);

        LogDarUploaded(_logger, darFile.Length);
        return true;
    }

    public Task ValidateDarAsync(
        byte[] darFile,
        CancellationToken cancellationToken = default)
    {
        ThrowIfNullOrEmpty(darFile);

        return TracedAsync(nameof(ValidateDarAsync), () => ValidateDarCoreAsync(darFile, synchronizerId: null, cancellationToken));
    }

    public Task ValidateDarAsync(
        byte[] darFile,
        SynchronizerId synchronizerId,
        CancellationToken cancellationToken = default)
    {
        ThrowIfNullOrEmpty(darFile);

        return TracedAsync(nameof(ValidateDarAsync), () => ValidateDarCoreAsync(darFile, synchronizerId, cancellationToken));
    }

    private async Task<bool> ValidateDarCoreAsync(byte[] darFile, SynchronizerId? synchronizerId, CancellationToken cancellationToken)
    {
        await _calls.SendAsync(
            new RestCall(HttpMethod.Post, DarPath(ValidateDarPath, synchronizerId), darFile, MissingBody("DAR validation"), MalformedBody("DAR validation"), LedgerCallKind.Read),
            IgnoreBodyAsync,
            timeout: null,
            cancellationToken).ConfigureAwait(false);

        LogDarValidated(_logger, darFile.Length);
        return true;
    }

    private static string DarPath(string path, SynchronizerId? synchronizerId) =>
        synchronizerId is { } synchronizer
            ? $"{path}?synchronizerId={Uri.EscapeDataString(synchronizer.Value)}"
            : path;

    private (string Name, string Value)? UserIdTag(string userId) =>
        _emitPartyAndContractSpanTags ? (LedgerActivityTagNames.CantonUserId, userId) : null;

    private string StatusDescriptionOf(Exception failure) =>
        _emitPartyAndContractSpanTags ? failure.Message : failure switch
        {
            LedgerOperationException { Status: TransportStatus.Http http } => ((int)http.StatusCode).ToString(CultureInfo.InvariantCulture),
            LedgerOperationException { Status: { } status } => status.GetType().Name,
            _ => failure.GetType().Name,
        };

    private async Task<T> TracedAsync<T>(
        string operation,
        Func<Task<T>> call,
        (string Name, string Value)? tag = null)
    {
        using var activity = ActivitySource.StartActivity($"{nameof(RestAdminClient)}.{operation}", ActivityKind.Internal);
        if (tag is { } attribute)
            activity?.SetTag(attribute.Name, attribute.Value);

        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            activity.RecordException(failure, StatusDescriptionOf(failure));
            throw;
        }
    }

    private sealed record Page<TItem>(IReadOnlyList<TItem> Items, string NextPageToken);

    private static Page<TItem> Received<TItem>(
        ListingBudget budget, long bytes, IReadOnlyList<TItem> items, string? nextPageToken)
    {
        var next = nextPageToken ?? string.Empty;
        budget.Receive(bytes, next);
        return new Page<TItem>(items, next);
    }

    private async Task<IReadOnlyList<TItem>> FetchAllPagesAsync<TItem>(
        string operation,
        Func<string, ListingBudget, Task<Page<TItem>>> fetchPage)
    {
        var budget = new ListingBudget(operation, nameof(RestLedgerClientOptions.MaxResponseBodyBytes), _calls.MaxResponseBodyBytes);
        var items = new List<TItem>();
        var pageToken = string.Empty;

        do
        {
            var page = await fetchPage(pageToken, budget).ConfigureAwait(false);
            items.AddRange(page.Items);
            pageToken = page.NextPageToken;
        } while (pageToken.Length > 0);

        return items;
    }

    private static async Task<T?> NullWhenNotFoundAsync<T>(Task<T?> call)
        where T : class
    {
        try
        {
            return await call.ConfigureAwait(false);
        }
        catch (LedgerOperationException rejection) when (IsNotFound(rejection))
        {
            return null;
        }
    }

    private static bool IsNotFound(LedgerOperationException rejection) =>
        LedgerCallOutcome.ReportsAbsence(rejection.Status, rejection.Category);

    private static RestCall Read(string path, string subject, string? pathTemplate = null) =>
        new(HttpMethod.Get, path, Body: null, MissingBody(subject), MalformedBody(subject), LedgerCallKind.Read, PathTemplate: pathTemplate);

    private static RestCall Mutate(HttpMethod method, string path, object body, string subject, string? pathTemplate = null) =>
        new(method, path, body, MissingBody(subject), MalformedBody(subject), LedgerCallKind.EffectAppliedWrite, Replayable: false, PathTemplate: pathTemplate);

    private static string MissingBody(string subject) =>
        $"Server returned a successful response but no body was present for the {subject}.";

    private static string MalformedBody(string subject) =>
        $"Server returned a malformed {subject} response body: ";

    private static string PagedPath(string path, string pageToken) =>
        pageToken.Length == 0
            ? $"{path}?pageSize={PageSize}"
            : $"{path}?pageSize={PageSize}&pageToken={Uri.EscapeDataString(pageToken)}";

    private static string UserPath(string userId, string parameterName) =>
        $"{UsersPath}/{RestPathSegment.Of(userId, parameterName)}";

    private static string UserRightsPath(string userId, string parameterName) =>
        $"{UserPath(userId, parameterName)}/rights";

    private static string PartyPath(Party party, string parameterName) =>
        $"{PartiesPath}/{RestPathSegment.Of(party.Value, parameterName)}";

    private static Task<bool> IgnoreBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        Task.FromResult(true);

    private static void ThrowIfNullOrEmpty(byte[] darFile)
    {
        ArgumentNullException.ThrowIfNull(darFile);
        if (darFile.Length == 0)
            throw new ArgumentException("DAR file must not be empty.", nameof(darFile));
    }

    private static PartyDetails FromWire(Raw.PartyDetails details) =>
        new(RestWireConversions.ToParty(details.Party), details.IsLocal ?? false);

    private static string IdentityProviderConfigPath(string identityProviderId, string parameterName) =>
        $"{IdentityProviderConfigsPath}/{RestPathSegment.Of(identityProviderId, parameterName)}";

    private static Raw.IdentityProviderConfig ToWire(IdentityProviderConfig config) =>
        new()
        {
            IdentityProviderId = config.IdentityProviderId,
            IsDeactivated = config.IsDeactivated,
            Issuer = config.Issuer,
            JwksUrl = config.JwksUrl,
            Audience = config.Audience,
        };

    private static IdentityProviderConfig FromWire(Raw.IdentityProviderConfig config) =>
        new(
            config.IdentityProviderId,
            config.IsDeactivated ?? false,
            config.Issuer ?? string.Empty,
            config.JwksUrl ?? string.Empty,
            config.Audience ?? string.Empty);

    private static Raw.VettedPackagesRef ToWire(PackageSelector selector) =>
        new()
        {
            PackageId = selector.PackageId,
            PackageName = selector.PackageName,
            PackageVersion = selector.PackageVersion,
        };

    private static Raw.VettedPackagesChange ToWire(VettedPackagesChange change)
    {
        ArgumentNullException.ThrowIfNull(change);

        return change switch
        {
            VettedPackagesChange.Vet vet => new Raw.VettedPackagesChange
            {
                Operation = new Raw.VettedPackagesChangeOperation
                {
                    Vet = new Raw.VettedPackagesChange_Vet
                    {
                        Packages = vet.Packages.Select(ToWire).ToList(),
                        NewValidFromInclusive = vet.ValidFromInclusive,
                        NewValidUntilExclusive = vet.ValidUntilExclusive,
                    },
                },
            },
            VettedPackagesChange.Unvet unvet => new Raw.VettedPackagesChange
            {
                Operation = new Raw.VettedPackagesChangeOperation
                {
                    Unvet = new Raw.VettedPackagesChange_Unvet { Packages = unvet.Packages.Select(ToWire).ToList() },
                },
            },
            _ => throw new NotSupportedException($"Unknown vetted packages change '{change.GetType().Name}'."),
        };
    }

    private static Raw.PriorTopologySerial ToWire(ExpectedTopologySerial expected) =>
        new()
        {
            Serial = expected.Prior is { } prior
                ? new Raw.PriorTopologySerialSerial { Prior = checked((int)prior) }
                : new Raw.PriorTopologySerialSerial { NoPrior = new Raw.PriorTopologySerial_NoPrior() },
        };

    private static List<string> ToWireForceFlags(VettingOverrides overrides)
    {
        var flags = new List<string>();
        if (overrides.HasFlag(VettingOverrides.AllowVetIncompatibleUpgrades))
            flags.Add("UPDATE_VETTED_PACKAGES_FORCE_FLAG_ALLOW_VET_INCOMPATIBLE_UPGRADES");
        if (overrides.HasFlag(VettingOverrides.AllowUnvettedDependencies))
            flags.Add("UPDATE_VETTED_PACKAGES_FORCE_FLAG_ALLOW_UNVETTED_DEPENDENCIES");
        return flags;
    }

    private static VettedPackagesSnapshot? FromWireSnapshot(Raw.VettedPackages? snapshot) =>
        snapshot is null
            ? null
            : new VettedPackagesSnapshot(
                (snapshot.Packages ?? []).Select(package => new VettedPackageEntry(
                    MalformedResponse.RequireNonBlank(package.PackageId, "a package id"),
                    package.PackageName,
                    package.PackageVersion,
                    package.ValidFromInclusive,
                    package.ValidUntilExclusive)).ToList(),
                snapshot.ParticipantId,
                snapshot.SynchronizerId,
                (uint)MalformedResponse.RequireNonNegative(
                    snapshot.TopologySerial ?? 0, "the topology serial of a vetted-packages snapshot"));

    private static UserDetails FromWire(Raw.User user) =>
        new(MalformedResponse.RequireNonBlank(user.Id, "the id of a user"), string.IsNullOrEmpty(user.PrimaryParty) ? null : RestWireConversions.ToParty(user.PrimaryParty));

    private static IEnumerable<VettedPackage> FromWire(Raw.VettedPackages group) =>
        (group.Packages ?? []).Select(package => new VettedPackage(
            MalformedResponse.RequireNonBlank(package.PackageId, "a package id"),
            package.PackageName,
            package.PackageVersion,
            group.ParticipantId,
            RestWireConversions.ToSynchronizerId(group.SynchronizerId)));

    private static UserRight FromWire(Raw.Right right) => right.Kind switch
    {
        { CanActAs: { } actAs } => new UserRight.ActAs(RestWireConversions.ToParty(actAs.Party)),
        { CanReadAs: { } readAs } => new UserRight.ReadAs(RestWireConversions.ToParty(readAs.Party)),
        { ParticipantAdmin: not null } => new UserRight.ParticipantAdmin(),
        { IdentityProviderAdmin: not null } => new UserRight.IdentityProviderAdmin(),
        { CanReadAsAnyParty: not null } => new UserRight.ReadAsAnyParty(),
        { CanExecuteAs: { } executeAs } => new UserRight.ExecuteAs(RestWireConversions.ToParty(executeAs.Party)),
        { CanExecuteAsAnyParty: not null } => new UserRight.ExecuteAsAnyParty(),
        { CanActAsAnyParty: not null } => new UserRight.ActAsAnyParty(),
        _ => throw MalformedResponse.WithDetail("Unknown right kind served by the participant."),
    };

    private static Raw.Right ToWire(UserRight right) => new()
    {
        Kind = right switch
        {
            UserRight.ActAs actAs => new Raw.RightKind { CanActAs = new Raw.Right_CanActAs { Party = actAs.Party.Value } },
            UserRight.ReadAs readAs => new Raw.RightKind { CanReadAs = new Raw.Right_CanReadAs { Party = readAs.Party.Value } },
            UserRight.ParticipantAdmin => new Raw.RightKind { ParticipantAdmin = new Raw.Right_ParticipantAdmin() },
            UserRight.IdentityProviderAdmin => new Raw.RightKind { IdentityProviderAdmin = new Raw.Right_IdentityProviderAdmin() },
            UserRight.ReadAsAnyParty => new Raw.RightKind { CanReadAsAnyParty = new Raw.Right_CanReadAsAnyParty() },
            UserRight.ExecuteAs executeAs => new Raw.RightKind { CanExecuteAs = new Raw.Right_CanExecuteAs { Party = executeAs.Party.Value } },
            UserRight.ExecuteAsAnyParty => new Raw.RightKind { CanExecuteAsAnyParty = new Raw.Right_CanExecuteAsAnyParty() },
            UserRight.ActAsAnyParty => new Raw.RightKind { CanActAsAnyParty = new Raw.Right_CanActAsAnyParty() },
            _ => throw new NotSupportedException($"Unknown right type: {right.GetType().Name}"),
        },
    };

    [LoggerMessage(Level = LogLevel.Debug, Message = "Allocating party")]
    private static partial void LogAllocatingParty(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Allocating party with hint: {PartyIdHint}")]
    private static partial void LogAllocatingParty(ILogger logger, string partyIdHint);

    [LoggerMessage(Level = LogLevel.Information, Message = "Party allocated: {PartyId}")]
    private static partial void LogPartyAllocated(ILogger logger, string partyId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Party allocated")]
    private static partial void LogPartyAllocatedWithoutId(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Creating user")]
    private static partial void LogCreatingUser(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Creating user: {UserId}")]
    private static partial void LogCreatingUser(ILogger logger, string userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "User created: {UserId}")]
    private static partial void LogUserCreated(ILogger logger, string userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "User created")]
    private static partial void LogUserCreatedWithoutId(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Rights granted to user {UserId}")]
    private static partial void LogRightsGranted(ILogger logger, string userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Rights granted")]
    private static partial void LogRightsGrantedWithoutId(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Rights revoked from user {UserId}")]
    private static partial void LogRightsRevoked(ILogger logger, string userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Rights revoked")]
    private static partial void LogRightsRevokedWithoutId(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Uploading DAR file ({DarSize} bytes)")]
    private static partial void LogUploadingDar(ILogger logger, int darSize);

    [LoggerMessage(Level = LogLevel.Information, Message = "DAR file uploaded ({DarSize} bytes)")]
    private static partial void LogDarUploaded(ILogger logger, int darSize);

    [LoggerMessage(Level = LogLevel.Information, Message = "DAR file validated ({DarSize} bytes)")]
    private static partial void LogDarValidated(ILogger logger, int darSize);
}
