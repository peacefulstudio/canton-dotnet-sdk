// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Daml.Ledger.Abstractions;
using Daml.Runtime;
using RuntimeCommands = Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Streams;


namespace Canton.Ledger.Testing;

public sealed partial class FakeLedgerClient
{
    internal FakeTypedReads TypedReads { get; init; } = FakeTypedReads.Empty;

    /// <inheritdoc />
    public Task<CreatedContract<T>> GetContractAsync<T>(
        ContractId<T> contractId, RuntimeCommands.SubmitterInfo submitter, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        return Answering(nameof(GetContractAsync), [contractId, submitter, timeout], () => TypedReads.Contracts.TryGetValue((typeof(T), contractId.Value), out var contract)
            ? (CreatedContract<T>)contract
            : throw StagingMissing($"contract '{contractId.Value}'", nameof(GetContractAsync), $"WithContract<{typeof(T).Name}>"));
    }

    /// <inheritdoc />
    public Task<ContractLifecycle<T>> GetEventsByContractIdAsync<T>(
        ContractId<T> contractId, RuntimeCommands.SubmitterInfo submitter, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        return Answering(nameof(GetEventsByContractIdAsync), [contractId, submitter, timeout], () => TypedReads.ContractLifecycles.TryGetValue((typeof(T), contractId.Value), out var lifecycle)
            ? (ContractLifecycle<T>)lifecycle
            : throw StagingMissing(
                $"events for contract '{contractId.Value}'", nameof(GetEventsByContractIdAsync), $"WithContractLifecycle<{typeof(T).Name}>"));
    }

    /// <inheritdoc />
    public Task<InterfaceContractLifecycle<TInterface, TView>> GetEventsByContractIdAsync<TInterface, TView>(
        ContractId<TInterface> contractId, RuntimeCommands.SubmitterInfo submitter, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView>
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        return Answering(nameof(GetEventsByContractIdAsync), [contractId, submitter, timeout], () => TypedReads.ContractLifecycles.TryGetValue((typeof(TInterface), contractId.Value), out var lifecycle)
            ? (InterfaceContractLifecycle<TInterface, TView>)lifecycle
            : throw StagingMissing(
                $"events for contract '{contractId.Value}'",
                nameof(GetEventsByContractIdAsync),
                $"WithInterfaceContractLifecycle<{typeof(TInterface).Name}, {typeof(TView).Name}>"));
    }

    /// <inheritdoc />
    public Task<RuntimeCommands.DisclosedContract?> GetDisclosureAsync<T>(
        ContractId<T> contractId, RuntimeCommands.SubmitterInfo submitter, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where T : IDamlType
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        return Answering(nameof(GetDisclosureAsync), [contractId, submitter, timeout], () => TypedReads.Disclosures.GetValueOrDefault(contractId.Value));
    }

    /// <inheritdoc />
    public Task<AcsPage<T>> GetActiveContractsPageAsync<T>(
        RuntimeCommands.SubmitterInfo submitter, LedgerOffset? activeAtOffset = null, int? maxPageSize = null, LedgerPageToken? pageToken = null,
        bool includeDisclosure = false, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        return Answering(nameof(GetActiveContractsPageAsync), [submitter, activeAtOffset, maxPageSize, pageToken, includeDisclosure, timeout], () =>
        {
            if (activeAtOffset == LedgerOffset.Begin)
            {
                return new AcsPage<T>([], LedgerOffset.Begin, null);
            }

            var pages = TypedReads.ActiveContractsPages.TryGetValue(typeof(T), out var staged)
                ? (AcsPage<T>[])staged
                : throw StagingMissing(
                    "active-contracts pages", nameof(GetActiveContractsPageAsync), $"WithActiveContractsPages<{typeof(T).Name}>");
            return PageAfter(pages, page => page.NextPageToken, pageToken, nameof(GetActiveContractsPageAsync));
        });
    }

    /// <inheritdoc />
    public Task<PrunedOffsets> GetLatestPrunedOffsetsAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        return Answering(nameof(GetLatestPrunedOffsetsAsync), [timeout], () => TypedReads.PrunedOffsets ?? throw StagingMissing(
            "pruned offsets", nameof(GetLatestPrunedOffsetsAsync), "WithPrunedOffsets"));
    }

    /// <inheritdoc />
    public Task<LedgerOffset> ConvertRecordTimeToOffsetAsync(
        DateTimeOffset recordTime, SynchronizerId synchronizerId, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();
        var synchronizer = synchronizerId.Value;

        return Answering(nameof(ConvertRecordTimeToOffsetAsync), [recordTime, synchronizerId, timeout], () => TypedReads.RecordTimeOffsets.TryGetValue((synchronizerId, recordTime), out var offset)
            ? offset
            : throw StagingMissing(
                $"offset for record time {recordTime:O} on synchronizer '{synchronizer}'",
                nameof(ConvertRecordTimeToOffsetAsync),
                "WithRecordTimeOffset"));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> GetJwksAsync(
        SynchronizerId synchronizerId, Party party, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();
        var synchronizer = synchronizerId.Value;
        var partyId = party.Value;

        return Answering<IReadOnlyList<string>>(nameof(GetJwksAsync), [synchronizerId, party, timeout], () => TypedReads.Jwks.TryGetValue((synchronizerId, party), out var keys)
            ? keys
            : throw StagingMissing(
                $"keys for party '{partyId}' on synchronizer '{synchronizer}'", nameof(GetJwksAsync), "WithJwks"));
    }

    /// <inheritdoc />
    public Task<TransactionResult> GetUpdateByHashAsync(
        ReadOnlyMemory<byte> transactionHash, RuntimeCommands.SubmitterInfo submitter, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();
        TransactionHashArgument.ThrowIfEmpty(transactionHash, nameof(transactionHash));
        var hash = Convert.ToHexString(transactionHash.Span);

        return Answering(nameof(GetUpdateByHashAsync), [transactionHash, submitter, timeout], () => TypedReads.UpdatesByHash.TryGetValue(hash, out var result)
            ? result
            : throw StagingMissing($"update with hash '{hash}'", nameof(GetUpdateByHashAsync), "WithUpdateByHash"));
    }

    /// <inheritdoc />
    public Task<CompletionByHashResult> GetCompletionByHashAsync(
        ReadOnlyMemory<byte> transactionHash, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();
        TransactionHashArgument.ThrowIfEmpty(transactionHash, nameof(transactionHash));
        var hash = Convert.ToHexString(transactionHash.Span);

        return Answering(nameof(GetCompletionByHashAsync), [transactionHash, timeout], () => TypedReads.CompletionsByHash.TryGetValue(hash, out var result)
            ? result
            : throw StagingMissing($"completion with hash '{hash}'", nameof(GetCompletionByHashAsync), "WithCompletionByHash"));
    }

    /// <inheritdoc />
    public Task<UpdatesPage> GetUpdatesPageAsync(
        RuntimeCommands.SubmitterInfo submitter, LedgerOffset? beginExclusive = null, LedgerOffset? endInclusive = null, int? maxPageSize = null,
        bool descendingOrder = false, LedgerPageToken? pageToken = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        PerCallTimeoutRule.ThrowIfInvalid(timeout);
        cancellationToken.ThrowIfCancellationRequested();

        return Answering(nameof(GetUpdatesPageAsync), [submitter, beginExclusive, endInclusive, maxPageSize, descendingOrder, pageToken, timeout], () =>
        {
            var pages = TypedReads.UpdatesPages ?? throw StagingMissing(
                "updates pages", nameof(GetUpdatesPageAsync), "WithUpdatesPages");
            return PageAfter(pages, page => page.NextPageToken, pageToken, nameof(GetUpdatesPageAsync));
        });
    }

    /// <inheritdoc />
    public IAsyncEnumerable<CompletionStreamEvent> GetCompletionsAsync(
        IEnumerable<Party> parties, LedgerOffset? beginExclusiveOffset = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parties);
        return Replay(After(StagedCompletions(), beginExclusiveOffset ?? LedgerOffset.Begin), cancellationToken);
    }

    private static TPage PageAfter<TPage>(
        IReadOnlyList<TPage> pages, Func<TPage, LedgerPageToken?> nextTokenOf, LedgerPageToken? requestedToken, string member)
    {
        if (requestedToken is null)
        {
            return pages.Count > 0
                ? pages[0]
                : throw new NotSupportedException($"FakeLedgerClient has no page staged for '{member}'.");
        }

        for (var index = 0; index < pages.Count - 1; index++)
        {
            if (nextTokenOf(pages[index]) == requestedToken)
            {
                return pages[index + 1];
            }
        }

        throw new ArgumentException(
            $"FakeLedgerClient staged no page after page token '{requestedToken.Value}' for '{member}'.", nameof(requestedToken));
    }
}

internal sealed record FakeTypedReads(
    IReadOnlyDictionary<(Type Template, string ContractId), object> Contracts,
    IReadOnlyDictionary<(Type Template, string ContractId), object> ContractLifecycles,
    IReadOnlyDictionary<Type, object> ActiveContractsPages,
    IReadOnlyDictionary<string, RuntimeCommands.DisclosedContract> Disclosures,
    IReadOnlyList<UpdatesPage>? UpdatesPages,
    PrunedOffsets? PrunedOffsets,
    IReadOnlyDictionary<(SynchronizerId Synchronizer, DateTimeOffset RecordTime), LedgerOffset> RecordTimeOffsets,
    IReadOnlyDictionary<string, TransactionResult> UpdatesByHash,
    IReadOnlyDictionary<string, CompletionByHashResult> CompletionsByHash,
    IReadOnlyDictionary<(SynchronizerId Synchronizer, Party Party), IReadOnlyList<string>> Jwks)
{
    internal static FakeTypedReads Empty { get; } = new(
        new Dictionary<(Type Template, string ContractId), object>(),
        new Dictionary<(Type Template, string ContractId), object>(),
        new Dictionary<Type, object>(),
        new Dictionary<string, RuntimeCommands.DisclosedContract>(),
        null,
        null,
        new Dictionary<(SynchronizerId Synchronizer, DateTimeOffset RecordTime), LedgerOffset>(),
        new Dictionary<string, TransactionResult>(),
        new Dictionary<string, CompletionByHashResult>(),
        new Dictionary<(SynchronizerId Synchronizer, Party Party), IReadOnlyList<string>>());
}
