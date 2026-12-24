// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;

namespace Canton.Ledger.Testing;

/// <summary>
/// An in-memory <see cref="IAdminClient"/> test double that serves canned participant, party,
/// user, and package data staged through the fluent <see cref="FakeAdminClientBuilder"/>. It lets
/// business logic that talks to the admin client be unit-tested without a live participant and
/// without a mocking framework.
/// </summary>
/// <remarks>
/// A query-style member you did not stage throws a descriptive <see cref="NotSupportedException"/>
/// naming the missing setup, so a test never silently exercises unconfigured behaviour. The
/// mutation-only members with no return payload — <see cref="GrantUserRightsAsync"/>,
/// <see cref="RevokeUserRightsAsync"/>, <see cref="UploadDarAsync(byte[], string?, CancellationToken)"/>,
/// <see cref="ValidateDarAsync(byte[], CancellationToken)"/>, <see cref="DeleteUserAsync"/>,
/// <see cref="UpdateUserIdentityProviderIdAsync"/>, <see cref="UpdatePartyIdentityProviderIdAsync"/>, <see cref="DeleteIdentityProviderConfigAsync"/>, <see cref="PruneAsync"/>
/// — are unconditional no-op successes instead, the same way <see cref="FakeLedgerClient.Dispose"/>
/// is: there is no return value to fake, so requiring staging first would add ceremony without
/// adding safety. <see cref="CreateUserAsync"/> and <see cref="AllocatePartyAsync"/> sit between
/// these two shapes: they do have a return payload, but rather than echoing it from the call
/// arguments they look up and replay the matching staged <see cref="UserDetails"/> / <see cref="PartyDetails"/>
/// verbatim, ignoring <c>primaryParty</c>/<c>rights</c> and <c>synchronizerId</c> respectively — stage
/// the exact result you expect back under the same id/hint rather than relying on the arguments a test's
/// system under test happens to pass in. <see cref="AllocatePartyAsync"/> in particular does not model
/// the multi-synchronizer allocation failure a live participant surfaces when <c>synchronizerId</c> is
/// omitted; a test exercising that path needs a different approach. The per-id stages
/// (<see cref="AllocatePartyAsync"/>'s and <see cref="CreateUserAsync"/>'s) are also independent from
/// the list-style stages (<see cref="ListKnownPartiesAsync"/>/<see cref="GetPartiesAsync"/> and
/// <see cref="ListUsersAsync"/>): staging an allocated party or a user does not automatically make it
/// appear in the corresponding known-parties/known-users list — unlike a live participant, where
/// allocating a party or creating a user makes it listable. Stage both sides explicitly if your test
/// exercises an allocate/create-then-list flow. Every member succeeds or throws that
/// <see cref="NotSupportedException"/> unless a failure is staged: to test a failed call, such as a
/// user or party the participant reports as not found, stage it through
/// <see cref="FakeAdminClientBuilder.WithThrowingCallFailure(Func{FakeCall, Exception})"/>, which can
/// fail one call or the calls for one id. Construct instances through <see cref="Create"/>.
/// </remarks>
public sealed partial class FakeAdminClient : IAdminClient
{
    private readonly string? _participantId;
    private readonly IReadOnlyDictionary<string, PartyDetails> _allocatedParties;
    private readonly IReadOnlyList<PartyDetails>? _knownParties;
    private readonly IReadOnlyDictionary<string, UserDetails> _users;
    private readonly IReadOnlyList<UserDetails>? _knownUsers;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<UserRight>> _userRights;
    private readonly IReadOnlyList<PackageDetails>? _knownPackages;
    private readonly IReadOnlyDictionary<string, PackageArchive> _packages;
    private readonly IReadOnlyList<VettedPackage>? _vettedPackages;
    private readonly IReadOnlyList<CommandStatus>? _commandStatuses;
    private readonly IReadOnlyList<IdentityProviderConfig>? _identityProviderConfigs;
    private readonly VettedPackagesUpdateResult? _vettedPackagesUpdateResult;
    private readonly ExternalPartyTopology? _externalPartyTopology;
    private readonly Party? _allocatedExternalParty;

    internal FakeCallFailures CallFailures { get; init; } = new(null);

    internal FakeAdminClient(
        string? participantId,
        IReadOnlyDictionary<string, PartyDetails> allocatedParties,
        IReadOnlyList<PartyDetails>? knownParties,
        IReadOnlyDictionary<string, UserDetails> users,
        IReadOnlyList<UserDetails>? knownUsers,
        IReadOnlyDictionary<string, IReadOnlyList<UserRight>> userRights,
        IReadOnlyList<PackageDetails>? knownPackages,
        IReadOnlyDictionary<string, PackageArchive> packages,
        IReadOnlyList<VettedPackage>? vettedPackages,
        IReadOnlyList<CommandStatus>? commandStatuses,
        IReadOnlyList<IdentityProviderConfig>? identityProviderConfigs,
        VettedPackagesUpdateResult? vettedPackagesUpdateResult,
        ExternalPartyTopology? externalPartyTopology,
        Party? allocatedExternalParty)
    {
        _participantId = participantId;
        _allocatedParties = allocatedParties;
        _knownParties = knownParties;
        _users = users;
        _knownUsers = knownUsers;
        _userRights = userRights;
        _knownPackages = knownPackages;
        _packages = packages;
        _vettedPackages = vettedPackages;
        _commandStatuses = commandStatuses;
        _identityProviderConfigs = identityProviderConfigs;
        _vettedPackagesUpdateResult = vettedPackagesUpdateResult;
        _externalPartyTopology = externalPartyTopology;
        _allocatedExternalParty = allocatedExternalParty;
    }

    /// <summary>Starts a new fluent builder for a <see cref="FakeAdminClient"/>.</summary>
    /// <returns>An empty builder; stage data on it, then call <see cref="FakeAdminClientBuilder.Build"/>.</returns>
    public static FakeAdminClientBuilder Create() => new();

    /// <inheritdoc />
    public Task<string> GetParticipantIdAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Answering(nameof(GetParticipantIdAsync), [], () => _participantId ?? throw StagingMissing(
            "participant id", "one", "WithParticipantId(...)"));
    }

    /// <inheritdoc />
    public Task<PartyDetails> AllocatePartyAsync(
        string partyIdHint,
        SynchronizerId? synchronizerId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(partyIdHint);

        return Answering(nameof(AllocatePartyAsync), [partyIdHint, synchronizerId], () =>
            _allocatedParties.TryGetValue(partyIdHint, out var details)
                ? details
                : throw StagingMissing(
                    "allocated party", "one", $"WithAllocatedParty(\"{partyIdHint}\", ...)",
                    $" for party id hint '{partyIdHint}'"));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PartyDetails>> GetPartiesAsync(
        IEnumerable<Party> parties,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(parties);
        var requested = new HashSet<Party>(parties);
        return Answering<IReadOnlyList<PartyDetails>>(nameof(GetPartiesAsync), [parties], () =>
            KnownParties().Where(p => requested.Contains(p.Party)).ToList());
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PartyDetails>> ListKnownPartiesAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Answering(nameof(ListKnownPartiesAsync), [], KnownParties);
    }

    /// <inheritdoc />
    public Task<UserDetails> CreateUserAsync(
        string userId,
        Party? primaryParty,
        IEnumerable<UserRight>? rights = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return Answering(nameof(CreateUserAsync), [userId, primaryParty, rights], () => StagedUser(userId));
    }

    /// <inheritdoc />
    public Task<UserDetails?> GetUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(userId);
        return Answering(nameof(GetUserAsync), [userId], () => _users.GetValueOrDefault(userId));
    }

    /// <inheritdoc />
    public Task GrantUserRightsAsync(
        string userId,
        IEnumerable<UserRight> rights,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(rights);
        return Completing(nameof(GrantUserRightsAsync), [userId, rights]);
    }

    /// <inheritdoc />
    public Task RevokeUserRightsAsync(
        string userId,
        IEnumerable<UserRight> rights,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(rights);
        return Completing(nameof(RevokeUserRightsAsync), [userId, rights]);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<UserRight>?> ListUserRightsAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(userId);
        return Answering(nameof(ListUserRightsAsync), [userId], () => _userRights.GetValueOrDefault(userId));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<UserDetails>> ListUsersAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Answering(nameof(ListUsersAsync), [], () => _knownUsers as IReadOnlyList<UserDetails> ?? throw StagingMissing(
            "known users", "them", "WithUsers(...)"));
    }

    /// <inheritdoc />
    public Task<UserDetails> UpdateUserAsync(
        string userId,
        UserUpdate update,
        string? identityProviderId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(update);
        _ = update.UpdatePaths();
        return Answering(nameof(UpdateUserAsync), [userId, update, identityProviderId], () => StagedUser(userId));
    }

    /// <inheritdoc />
    public Task DeleteUserAsync(
        string userId,
        string? identityProviderId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return Completing(nameof(DeleteUserAsync), [userId, identityProviderId]);
    }

    /// <inheritdoc />
    public Task UpdateUserIdentityProviderIdAsync(
        string userId,
        string? sourceIdentityProviderId,
        string? targetIdentityProviderId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return Completing(
            nameof(UpdateUserIdentityProviderIdAsync), [userId, sourceIdentityProviderId, targetIdentityProviderId]);
    }

    /// <inheritdoc />
    public Task<PartyDetails> UpdatePartyDetailsAsync(
        Party party,
        PartyUpdate update,
        string? identityProviderId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(update);
        _ = update.UpdatePaths();

        return Answering(nameof(UpdatePartyDetailsAsync), [party, update, identityProviderId], () =>
            KnownParties().FirstOrDefault(details => details.Party == party)
            ?? throw StagingMissing(
                "known party", "it", "WithParties(...)", $" for party '{party.Value}'"));
    }

    /// <inheritdoc />
    public Task UpdatePartyIdentityProviderIdAsync(
        Party party,
        string? sourceIdentityProviderId,
        string? targetIdentityProviderId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Completing(
            nameof(UpdatePartyIdentityProviderIdAsync), [party, sourceIdentityProviderId, targetIdentityProviderId]);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CommandStatus>> GetCommandStatusAsync(
        string commandIdPrefix = "",
        CommandState state = CommandState.Unspecified,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(commandIdPrefix);

        return Answering<IReadOnlyList<CommandStatus>>(
            nameof(GetCommandStatusAsync), [commandIdPrefix, state, limit], () =>
            {
                var statuses = _commandStatuses ?? throw StagingMissing(
                    "command statuses", "them", "WithCommandStatuses(...)");
                var matching = statuses
                    .Where(status => status.CommandId.StartsWith(commandIdPrefix, StringComparison.Ordinal))
                    .Where(status => state == CommandState.Unspecified || status.State == state);
                return (limit is > 0 ? matching.Take(limit.Value) : matching).ToList();
            });
    }

    /// <inheritdoc />
    public Task<IdentityProviderConfig> CreateIdentityProviderConfigAsync(
        IdentityProviderConfig config,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(config);
        return Answering(
            nameof(CreateIdentityProviderConfigAsync), [config], () => StagedIdentityProviderConfig(config.IdentityProviderId));
    }

    /// <inheritdoc />
    public Task<IdentityProviderConfig?> GetIdentityProviderConfigAsync(
        string identityProviderId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentException.ThrowIfNullOrWhiteSpace(identityProviderId);
        return Answering(nameof(GetIdentityProviderConfigAsync), [identityProviderId], () => StagedIdentityProviderConfigs()
            .FirstOrDefault(config => config.IdentityProviderId == identityProviderId));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<IdentityProviderConfig>> ListIdentityProviderConfigsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Answering(nameof(ListIdentityProviderConfigsAsync), [], StagedIdentityProviderConfigs);
    }

    /// <inheritdoc />
    public Task<IdentityProviderConfig> UpdateIdentityProviderConfigAsync(
        string identityProviderId,
        IdentityProviderConfigUpdate update,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentException.ThrowIfNullOrWhiteSpace(identityProviderId);
        ArgumentNullException.ThrowIfNull(update);
        _ = update.UpdatePaths();
        return Answering(
            nameof(UpdateIdentityProviderConfigAsync),
            [identityProviderId, update],
            () => StagedIdentityProviderConfig(identityProviderId));
    }

    /// <inheritdoc />
    public Task DeleteIdentityProviderConfigAsync(
        string identityProviderId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentException.ThrowIfNullOrWhiteSpace(identityProviderId);
        return Completing(nameof(DeleteIdentityProviderConfigAsync), [identityProviderId]);
    }

    /// <inheritdoc />
    public Task<VettedPackagesUpdateResult> UpdateVettedPackagesAsync(
        IReadOnlyList<VettedPackagesChange> changes,
        bool dryRun = false,
        SynchronizerId? synchronizerId = null,
        ExpectedTopologySerial? expectedTopologySerial = null,
        VettingOverrides safetyOverrides = VettingOverrides.None,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(changes);
        return Answering(
            nameof(UpdateVettedPackagesAsync),
            [changes, dryRun, synchronizerId, expectedTopologySerial, safetyOverrides],
            () => _vettedPackagesUpdateResult ?? throw StagingMissing(
                "vetted packages update result", "it", "WithVettedPackagesUpdateResult(...)"));
    }

    /// <inheritdoc />
    public Task PruneAsync(
        long pruneUpTo,
        string? submissionId = null,
        bool pruneAllDivulgedContracts = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Completing(nameof(PruneAsync), [pruneUpTo, submissionId, pruneAllDivulgedContracts]);
    }

    private IReadOnlyList<IdentityProviderConfig> StagedIdentityProviderConfigs() =>
        _identityProviderConfigs ?? throw StagingMissing(
            "identity provider configs", "them", "WithIdentityProviderConfigs(...)");

    private IdentityProviderConfig StagedIdentityProviderConfig(string identityProviderId) =>
        StagedIdentityProviderConfigs().FirstOrDefault(config => config.IdentityProviderId == identityProviderId)
        ?? throw StagingMissing(
            "identity provider config", "one", "WithIdentityProviderConfigs(...)", $" for id '{identityProviderId}'");

    /// <inheritdoc />
    public Task<IReadOnlyList<PackageDetails>> ListKnownPackagesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Answering(nameof(ListKnownPackagesAsync), [], () => _knownPackages as IReadOnlyList<PackageDetails> ?? throw StagingMissing(
            "known packages", "them", "WithKnownPackages(...)"));
    }

    /// <inheritdoc />
    public Task<PackageArchive> GetPackageAsync(string packageId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);

        return Answering(nameof(GetPackageAsync), [packageId], () =>
            _packages.TryGetValue(packageId, out var archive)
                ? archive
                : throw StagingMissing(
                    "package archive", "one", $"WithPackage(\"{packageId}\", ...)", $" for package id '{packageId}'"));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<VettedPackage>> ListVettedPackagesAsync(
        IEnumerable<string>? packageNamePrefixes = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Answering<IReadOnlyList<VettedPackage>>(nameof(ListVettedPackagesAsync), [packageNamePrefixes], () =>
        {
            var vetted = _vettedPackages ?? throw StagingMissing("vetted packages", "them", "WithVettedPackages(...)");
            var prefixes = packageNamePrefixes?.ToList();
            return prefixes is not { Count: > 0 }
                ? vetted
                : vetted.Where(p => prefixes.Any(prefix => p.PackageName.StartsWith(prefix, StringComparison.Ordinal))).ToList();
        });
    }

    /// <inheritdoc />
    public Task UploadDarAsync(
        byte[] darFile,
        string? submissionId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ThrowIfNullOrEmpty(darFile);
        return Completing(nameof(UploadDarAsync), [darFile, submissionId]);
    }

    /// <inheritdoc />
    public Task UploadDarAsync(
        byte[] darFile,
        SynchronizerId synchronizerId,
        string? submissionId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ThrowIfNullOrEmpty(darFile);
        return Completing(nameof(UploadDarAsync), [darFile, synchronizerId, submissionId]);
    }

    /// <inheritdoc />
    public Task ValidateDarAsync(
        byte[] darFile,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ThrowIfNullOrEmpty(darFile);
        return Completing(nameof(ValidateDarAsync), [darFile]);
    }

    /// <inheritdoc />
    public Task ValidateDarAsync(
        byte[] darFile,
        SynchronizerId synchronizerId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ThrowIfNullOrEmpty(darFile);
        return Completing(nameof(ValidateDarAsync), [darFile, synchronizerId]);
    }

    /// <inheritdoc />
    public Task<ExternalPartyTopology> GenerateExternalPartyTopologyAsync(
        ExternalPartyTopologyRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(request);
        return Answering(nameof(GenerateExternalPartyTopologyAsync), [request], () => _externalPartyTopology ?? throw StagingMissing(
            "external party topology", "one", "WithExternalPartyTopology(...)"));
    }

    /// <inheritdoc />
    /// <remarks>
    /// Returns the staged party without reading <see cref="ExternalPartyAllocation.OnboardingTransactions"/>,
    /// as <see cref="GenerateExternalPartyTopologyAsync"/> returns its staged topology unverified, so a test
    /// can stage any party; the clients compare the allocated party with the one the transactions are for.
    /// </remarks>
    public Task<Party> AllocateExternalPartyAsync(
        ExternalPartyAllocation allocation,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(allocation);
        return Answering(nameof(AllocateExternalPartyAsync), [allocation], () => _allocatedExternalParty ?? throw StagingMissing(
            "allocated external party", "one", "WithAllocatedExternalParty(...)"));
    }

    private static void ThrowIfNullOrEmpty(byte[] darFile)
    {
        ArgumentNullException.ThrowIfNull(darFile);
        if (darFile.Length == 0)
            throw new ArgumentException("DAR file must not be empty.", nameof(darFile));
    }

    private Task<T> Answering<T>(string member, object?[] arguments, Func<T> answer) =>
        CallFailures.For(member, arguments) is { } failure ? Task.FromException<T>(failure) : Task.FromResult(answer());

    private Task Completing(string member, object?[] arguments) =>
        CallFailures.For(member, arguments) is { } failure ? Task.FromException(failure) : Task.CompletedTask;

    private UserDetails StagedUser(string userId) =>
        _users.TryGetValue(userId, out var details)
            ? details
            : throw StagingMissing(
                "user", "one", $"WithUser(new UserDetails(\"{userId}\", ...))", $" for user id '{userId}'");

    private IReadOnlyList<PartyDetails> KnownParties() =>
        _knownParties ?? throw StagingMissing("known parties", "them", "WithParties(...)");

    private static NotSupportedException StagingMissing(
        string what, string stageVerb, string builderCall, string context = "") =>
        new($"FakeAdminClient has no {what} staged{context}. Stage {stageVerb} with " +
            $"FakeAdminClient.Create().{builderCall}.Build() before exercising this path.");
}
