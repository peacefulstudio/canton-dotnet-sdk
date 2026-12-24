// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Canton.Ledger.Testing.Localnet;
using Daml.Ledger.Abstractions;
using Daml.Ledger.Abstractions.Extensions;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Lf24;
using NonSerializable;
using Peaceful.Canton.Localnet.Testing;
using Xunit;
using NonSerializableLedger = NonSerializable.Ledger;

namespace Canton.Ledger.Testing.LiveConformance;

/// <summary>
/// The create, exercise and read-back round trip each Daml-LF target's DAR is proven with, run over
/// whichever transport the caller's client speaks.
/// </summary>
internal static class LfTargetRoundTrips
{
    private const string Lf22PackageId = "8a4c82c3175d0c4ab6783981a6c2be77c3d2c0ffb6998f658f7bfc76951a067e";
    private const string Lf24PackageId = "f1d073524a2f032f8c8e474dfe196d6a5902c193a5aa2c267f32054aa8c267ac";

    private static readonly TimeSpan SnapshotTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Creates a <c>NonSerializable.Ledger</c> (Daml-LF 2.2), reads it back, exercises <c>Increment</c>,
    /// reads the successor back and archives it.
    /// </summary>
    internal static async Task RunLf22Async(
        ICantonLedgerClient client, string userId, Party owner, CancellationToken cancellationToken)
    {
        var created = Committed(await client.TryCreateAsync(
            new NonSerializableLedger(owner, 41L), cancellationToken: cancellationToken));
        var createdPayload = await ReadBackAsync<NonSerializableLedger>(client, userId, owner, created, cancellationToken);
        Assert.Equal(owner, createdPayload.Owner);
        Assert.Equal(41L, createdPayload.Balance);
        await AssertCreatedFromPackageAsync(client, created, owner, Lf22PackageId, cancellationToken);

        var incremented = Committed(await created.TryIncrementAsync(
            client, new NonSerializableLedger.Increment(), owner, cancellationToken: cancellationToken));
        var incrementedPayload = await ReadBackAsync<NonSerializableLedger>(client, userId, owner, incremented, cancellationToken);
        Assert.Equal(owner, incrementedPayload.Owner);
        Assert.Equal(42L, incrementedPayload.Balance);
        Assert.DoesNotContain(created.Value, await ActiveIdsAsync<NonSerializableLedger>(client, userId, owner, cancellationToken));

        Committed(await incremented.TryArchiveAsync(client, owner, cancellationToken: cancellationToken));
        Assert.DoesNotContain(incremented.Value, await ActiveIdsAsync<NonSerializableLedger>(client, userId, owner, cancellationToken));
    }

    /// <summary>
    /// Creates a <c>Lf24.Marker</c> (Daml-LF 2.4), reads it back, archives it and confirms it left the
    /// active set.
    /// </summary>
    internal static async Task RunLf24Async(
        ICantonLedgerClient client, string userId, Party owner, CancellationToken cancellationToken)
    {
        var created = Committed(await client.TryCreateAsync(
            new Marker(owner, "lf24-marker"), cancellationToken: cancellationToken));
        var payload = await ReadBackAsync<Marker>(client, userId, owner, created, cancellationToken);
        Assert.Equal(owner, payload.Owner);
        Assert.Equal("lf24-marker", payload.Label);
        await AssertCreatedFromPackageAsync(client, created, owner, Lf24PackageId, cancellationToken);

        Committed(await created.TryArchiveAsync(client, owner, cancellationToken: cancellationToken));
        Assert.DoesNotContain(created.Value, await ActiveIdsAsync<Marker>(client, userId, owner, cancellationToken));
    }

    private static async Task AssertCreatedFromPackageAsync<T>(
        ICantonLedgerClient client, ContractId<T> id, Party owner, string expectedPackageId, CancellationToken cancellationToken)
        where T : ITemplate, IDamlRecord<T>
    {
        var disclosure = await client.GetDisclosureAsync(id, owner, cancellationToken: cancellationToken);
        Assert.NotNull(disclosure);
        Assert.Equal(expectedPackageId, disclosure.TemplateId.PackageId);
    }

    private static async Task<T> ReadBackAsync<T>(
        ICantonLedgerClient client, string userId, Party owner, ContractId<T> id, CancellationToken cancellationToken)
        where T : ITemplate, IDamlRecord<T>
    {
        using var streamHold = await LedgerUserRightsGate.Shared.HoldStreamAsync(userId, cancellationToken);
        var snapshot = await client.SnapshotAsync<T>(owner, timeout: SnapshotTimeout, cancellationToken: cancellationToken);
        return Assert.Single(snapshot, contract => contract.Id.Value == id.Value).Data;
    }

    private static async Task<IReadOnlyList<string>> ActiveIdsAsync<T>(
        ICantonLedgerClient client, string userId, Party owner, CancellationToken cancellationToken)
        where T : ITemplate, IDamlRecord<T>
    {
        using var streamHold = await LedgerUserRightsGate.Shared.HoldStreamAsync(userId, cancellationToken);
        var snapshot = await client.SnapshotAsync<T>(owner, timeout: SnapshotTimeout, cancellationToken: cancellationToken);
        return snapshot.Select(contract => contract.Id.Value).ToList();
    }

    private static T Committed<T>(ExerciseOutcome<T> outcome) =>
        Assert.IsType<ExerciseOutcome<T>.One>(outcome).Result;
}
