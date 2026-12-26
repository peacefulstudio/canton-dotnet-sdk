// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using Canton.Ledger.Abstractions;
using Daml.Codegen.Testing.Conformance.RichTypes;
using Daml.Runtime.Commands;
using Daml.Runtime.Data;

namespace Canton.Ledger.Testing.Helpers;

/// <summary>
/// The steps of the external-signing flow that every LocalNet suite onboarding an externally signed party
/// shares: generate the topology, allocate the party under a key the caller holds, prepare a
/// <see cref="Marker"/> create, and sign it.
/// </summary>
internal static class ExternalSigningFlow
{
    private const string GlobalSynchronizerAlias = "global";

    internal static async Task<(ExternalPartyTopology Generated, Party Allocated)> OnboardAsync(
        IAdminClient admin,
        ICantonLedgerClient client,
        string partyHint,
        ECDsa key,
        CancellationToken cancellationToken)
    {
        var synchronizer = await ResolveSynchronizerAsync(client, cancellationToken);
        var publicKey = new SigningPublicKey(
            PublicKeyFormat.DerX509SubjectPublicKeyInfo, key.ExportSubjectPublicKeyInfo(), SigningKeySpec.EcP256);

        var generated = await admin.GenerateExternalPartyTopologyAsync(
            new ExternalPartyTopologyRequest(synchronizer, partyHint, publicKey), cancellationToken);
        var allocated = await admin.AllocateExternalPartyAsync(
            new ExternalPartyAllocation(
                synchronizer,
                generated.TopologyTransactions
                    .Select(transaction => new SignedTopologyTransaction(transaction, []))
                    .ToList(),
                [Sign(key, generated.MultiHash, generated.PublicKeyFingerprint)]),
            cancellationToken);

        return (generated, allocated);
    }

    internal static async Task<(ExternalPartyTopology Generated, Party Allocated)> OnboardAsync(
        IAdminClient admin,
        ICantonLedgerClient client,
        string partyHint,
        IExternalPartySigner signer,
        CancellationToken cancellationToken)
    {
        var synchronizer = await ResolveSynchronizerAsync(client, cancellationToken);

        var generated = await admin.GenerateExternalPartyTopologyAsync(
            new ExternalPartyTopologyRequest(synchronizer, partyHint, signer.PublicKey), cancellationToken);
        var allocated = await admin.AllocateExternalPartyAsync(
            new ExternalPartyAllocation(
                synchronizer,
                generated.TopologyTransactions
                    .Select(transaction => new SignedTopologyTransaction(transaction, []))
                    .ToList(),
                [signer.Sign(generated.MultiHash, generated.PublicKeyFingerprint)]),
            cancellationToken);

        return (generated, allocated);
    }

    internal static LedgerSignature Sign(ECDsa key, ReadOnlyMemory<byte> hash, string fingerprint) => new(
        SignatureFormat.Der,
        key.SignData(hash.Span, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence),
        fingerprint,
        SigningAlgorithm.EcDsaSha256);

    internal static Task<PreparedSubmission> PrepareMarkerAsync(
        ICantonLedgerClient client, Party party, CancellationToken cancellationToken) =>
        client.PrepareSubmissionAsync(
            CommandsSubmission.Single(CreateCommand.For(new Marker(party)))
                .WithActAs(party)
                .WithCommandId(new CommandId(Guid.NewGuid().ToString())),
            cancellationToken: cancellationToken);

    internal static SignedSubmission SignSubmission(
        PreparedSubmission prepared,
        Party party,
        ECDsa key,
        ExternalPartyTopology generated,
        string submissionId) =>
        new(
            prepared,
            [new PartySignatures(party, [Sign(key, prepared.Hash, generated.PublicKeyFingerprint)])],
            submissionId);

    internal static SignedSubmission SignSubmission(
        PreparedSubmission prepared,
        Party party,
        IExternalPartySigner signer,
        ExternalPartyTopology generated,
        string submissionId) =>
        new(
            prepared,
            [new PartySignatures(party, [signer.Sign(prepared.Hash, generated.PublicKeyFingerprint)])],
            submissionId);

    internal static async Task<SynchronizerId> ResolveSynchronizerAsync(
        ICantonLedgerClient client, CancellationToken cancellationToken)
    {
        var connected = await client.GetConnectedSynchronizersAsync(cancellationToken: cancellationToken);
        var chosen = connected.FirstOrDefault(
                synchronizer => synchronizer.SynchronizerAlias == GlobalSynchronizerAlias)
            ?? connected[0];
        return new SynchronizerId(chosen.SynchronizerId);
    }
}
