// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Streams;
using RuntimeCommands = Daml.Runtime.Commands;

namespace Canton.Ledger.Testing;

public sealed partial class FakeLedgerClientBuilder
{
    private readonly Dictionary<(Type Template, string ContractId), object> _contracts = [];
    private readonly Dictionary<(Type Template, string ContractId), object> _contractLifecycles = [];
    private readonly Dictionary<Type, object> _activeContractsPages = [];
    private readonly Dictionary<string, RuntimeCommands.DisclosedContract> _disclosures = [];
    private UpdatesPage[]? _updatesPages;
    private PrunedOffsets? _prunedOffsets;
    private readonly Dictionary<(SynchronizerId Synchronizer, DateTimeOffset RecordTime), LedgerOffset> _recordTimeOffsets = [];
    private readonly Dictionary<string, TransactionResult> _updatesByHash = [];
    private readonly Dictionary<string, CompletionByHashResult> _completionsByHash = [];
    private readonly Dictionary<(SynchronizerId Synchronizer, Party Party), IReadOnlyList<string>> _jwks = [];

    /// <summary>
    /// Stages the contract <see cref="FakeLedgerClient.GetContractAsync{T}"/> returns for
    /// <paramref name="contract"/>'s id.
    /// </summary>
    /// <param name="contract">The contract to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithContract<T>(CreatedContract<T> contract)
        where T : ITemplate, IDamlRecord<T>
    {
        ArgumentNullException.ThrowIfNull(contract);
        _contracts[(typeof(T), contract.ContractId.Value)] = contract;
        return this;
    }

    /// <summary>
    /// Stages the creation and archival <see cref="FakeLedgerClient.GetEventsByContractIdAsync{T}"/>
    /// returns for <paramref name="contractId"/>.
    /// </summary>
    /// <param name="contractId">The contract the events belong to.</param>
    /// <param name="lifecycle">The events to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithContractLifecycle<T>(ContractId<T> contractId, ContractLifecycle<T> lifecycle)
        where T : ITemplate, IDamlRecord<T>
    {
        ArgumentNullException.ThrowIfNull(lifecycle);
        _contractLifecycles[(typeof(T), contractId.Value)] = lifecycle;
        return this;
    }

    /// <summary>
    /// Stages the creation and archival
    /// <see cref="FakeLedgerClient.GetEventsByContractIdAsync{TInterface, TView}"/> returns for
    /// <paramref name="contractId"/>, read through <typeparamref name="TInterface"/>.
    /// </summary>
    /// <typeparam name="TInterface">The Daml interface marker the contract is read through.</typeparam>
    /// <typeparam name="TView">The interface's view record.</typeparam>
    /// <param name="contractId">The interface-typed contract the events belong to.</param>
    /// <param name="lifecycle">The events to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithInterfaceContractLifecycle<TInterface, TView>(
        ContractId<TInterface> contractId, InterfaceContractLifecycle<TInterface, TView> lifecycle)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView>
    {
        ArgumentNullException.ThrowIfNull(lifecycle);
        _contractLifecycles[(typeof(TInterface), contractId.Value)] = lifecycle;
        return this;
    }

    /// <summary>
    /// Stages the disclosure <see cref="FakeLedgerClient.GetDisclosureAsync{T}"/> returns for
    /// <paramref name="contractId"/>, whether the id is typed as a template or an interface. A contract with
    /// no staged disclosure reads as not visible or archived, and the call returns <see langword="null"/>.
    /// </summary>
    /// <param name="contractId">The contract the disclosure belongs to.</param>
    /// <param name="disclosure">The disclosure to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithDisclosure<T>(ContractId<T> contractId, RuntimeCommands.DisclosedContract disclosure)
        where T : IDamlType
    {
        ArgumentNullException.ThrowIfNull(disclosure);
        _disclosures[contractId.Value] = disclosure;
        return this;
    }

    /// <summary>
    /// Stages the pages <see cref="FakeLedgerClient.GetActiveContractsPageAsync{T}"/> serves for
    /// <typeparamref name="T"/>, in reading order: a request with no page token gets the first page, and a
    /// request carrying a page's <see cref="AcsPage{T}.NextPageToken"/> gets the page after it. A request
    /// at <see cref="LedgerOffset.Begin"/> gets the empty snapshot of ledger begin, staged or not.
    /// </summary>
    /// <param name="pages">The pages, first to last.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithActiveContractsPages<T>(params AcsPage<T>[] pages)
        where T : ITemplate, IDamlRecord<T>
    {
        ArgumentNullException.ThrowIfNull(pages);
        _activeContractsPages[typeof(T)] = pages.ToArray();
        return this;
    }

    /// <summary>
    /// Stages the pages <see cref="FakeLedgerClient.GetUpdatesPageAsync"/> serves, in reading order: a
    /// request with no page token gets the first page, and a request carrying a page's
    /// <see cref="UpdatesPage.NextPageToken"/> gets the page after it.
    /// </summary>
    /// <param name="pages">The pages, first to last.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithUpdatesPages(params UpdatesPage[] pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        _updatesPages = pages.ToArray();
        return this;
    }

    /// <summary>
    /// Stages the offsets <see cref="FakeLedgerClient.GetLatestPrunedOffsetsAsync"/> returns.
    /// </summary>
    /// <param name="offsets">The pruned offsets to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithPrunedOffsets(PrunedOffsets offsets)
    {
        ArgumentNullException.ThrowIfNull(offsets);
        _prunedOffsets = offsets;
        return this;
    }

    /// <summary>
    /// Stages the offset <see cref="FakeLedgerClient.ConvertRecordTimeToOffsetAsync"/> returns for
    /// <paramref name="recordTime"/> on <paramref name="synchronizerId"/>. A record time is matched as an
    /// instant, whatever its UTC offset; one with nothing staged for it is not answered.
    /// </summary>
    /// <param name="recordTime">The record time the offset belongs to.</param>
    /// <param name="synchronizerId">The synchronizer the record time belongs to.</param>
    /// <param name="offset">The offset to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithRecordTimeOffset(DateTimeOffset recordTime, SynchronizerId synchronizerId, LedgerOffset offset)
    {
        _recordTimeOffsets[(synchronizerId, recordTime)] = offset;
        return this;
    }

    /// <summary>
    /// Stages the transaction <see cref="FakeLedgerClient.GetUpdateByHashAsync"/> returns for
    /// <paramref name="transactionHash"/>. A hash is matched by its bytes, not by buffer identity; one with
    /// nothing staged for it is not answered. The fake replays the staged transaction as it is, so stage the
    /// lists the real client would report.
    /// </summary>
    /// <param name="transactionHash">The prepared-transaction hash the point read looks up.</param>
    /// <param name="transaction">The transaction to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentException"><paramref name="transactionHash"/> is empty.</exception>
    public FakeLedgerClientBuilder WithUpdateByHash(ReadOnlyMemory<byte> transactionHash, TransactionResult transaction)
    {
        TransactionHashArgument.ThrowIfEmpty(transactionHash, nameof(transactionHash));
        ArgumentNullException.ThrowIfNull(transaction);
        _updatesByHash[Convert.ToHexString(transactionHash.Span)] = transaction;
        return this;
    }

    /// <summary>
    /// Stages the result <see cref="FakeLedgerClient.GetCompletionByHashAsync"/> returns for
    /// <paramref name="transactionHash"/>. A hash is matched by its bytes, not by buffer identity; one with
    /// nothing staged for it is not answered, where a participant answers <c>COMPLETION_NOT_FOUND</c>.
    /// </summary>
    /// <param name="transactionHash">The prepared-transaction hash the lookup uses.</param>
    /// <param name="result">The accepted and rejected completions to reply with.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentException"><paramref name="transactionHash"/> is empty.</exception>
    public FakeLedgerClientBuilder WithCompletionByHash(ReadOnlyMemory<byte> transactionHash, CompletionByHashResult result)
    {
        TransactionHashArgument.ThrowIfEmpty(transactionHash, nameof(transactionHash));
        ArgumentNullException.ThrowIfNull(result);
        _completionsByHash[Convert.ToHexString(transactionHash.Span)] = result;
        return this;
    }

    /// <summary>
    /// Stages the keys <see cref="FakeLedgerClient.GetJwksAsync"/> returns for <paramref name="party"/> on
    /// <paramref name="synchronizerId"/>. Each key is one JWK as JSON text, as the real client reports it; a
    /// pair with nothing staged for it is not answered, where a participant answers
    /// <c>PARTY_SIGNING_KEYS_NOT_FOUND</c> or <c>SYNCHRONIZER_NOT_FOUND</c>.
    /// </summary>
    /// <param name="synchronizerId">The synchronizer holding the keys.</param>
    /// <param name="party">The party the keys belong to.</param>
    /// <param name="keys">The keys to reply with, in order.</param>
    /// <returns>The same builder, for chaining.</returns>
    public FakeLedgerClientBuilder WithJwks(SynchronizerId synchronizerId, Party party, IEnumerable<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        _jwks[(synchronizerId, party)] = keys.ToArray();
        return this;
    }

    private FakeTypedReads SnapshotTypedReads() => new(
        new Dictionary<(Type Template, string ContractId), object>(_contracts),
        new Dictionary<(Type Template, string ContractId), object>(_contractLifecycles),
        new Dictionary<Type, object>(_activeContractsPages),
        new Dictionary<string, RuntimeCommands.DisclosedContract>(_disclosures),
        _updatesPages?.ToArray(),
        _prunedOffsets,
        new Dictionary<(SynchronizerId Synchronizer, DateTimeOffset RecordTime), LedgerOffset>(_recordTimeOffsets),
        new Dictionary<string, TransactionResult>(_updatesByHash),
        new Dictionary<string, CompletionByHashResult>(_completionsByHash),
        new Dictionary<(SynchronizerId Synchronizer, Party Party), IReadOnlyList<string>>(_jwks));
}
