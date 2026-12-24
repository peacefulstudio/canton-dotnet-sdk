# Choosing a signing key for external parties

Which key to give an external party, how the SDK and Canton encode it, and how to sign with it on .NET.

Back to the [README](../../README.md).

An external party is controlled by a key you hold. The SDK never sees the private key: it hands you a
hash (`ExternalPartyTopology.MultiHash` to onboard, `PreparedSubmission.Hash` to submit), you sign it
with your key, and you pass the `LedgerSignature` back. The choice of key decides the sizes on the
wire, what the participant accepts, and which signing libraries you can use.

## The choice in one table

| Key | `SigningKeySpec` | `SigningAlgorithm` | Public key as SPKI | Signature |
|---|---|---|---|---|
| Ed25519 | `EcCurve25519` | `Ed25519` | 44 bytes | 64 bytes as `Concat` |
| P-256 | `EcP256` | `EcDsaSha256` | 91 bytes | at most 72 bytes as `Der` |
| P-384 | `EcP384` | `EcDsaSha384` | 120 bytes | at most 104 bytes as `Der` |
| ML-DSA-65 | `MlDsa65` | `MlDsa65` | 1974 bytes | 3309 bytes as `Concat` |

The ML-DSA-65 sizes are fixed by FIPS 204: a 1952-byte public key and a 3309-byte signature. The
1974 bytes are that key wrapped in an X.509 `SubjectPublicKeyInfo` (SPKI).

Pick P-384 unless you have a reason to pay for ML-DSA-65. Canton 3.8.1 makes P-384 the default signing
scheme for new keys, so it matches the network's classical default. Pick ML-DSA-65 when a signature you
produce today has to stay unforgeable against an attacker with a quantum computer.

## What ML-DSA-65 does and does not change

- ML-DSA-65 is a signature scheme. It protects who authorized a transaction. It does not change how
  keys are exchanged or how payloads are encrypted in transit, and the SDK exposes no post-quantum
  encryption setting.
- It is opt-in per key: a party uses ML-DSA-65 because it was onboarded with an ML-DSA-65 key.
- It is generally available from Canton 3.7.7 on the 3.7 line and from 3.8.1 on the 3.8 line, with no
  `crypto.enable-experimental` setting on the participant. It is not compatible with the experimental
  ML-DSA-65 of earlier versions, so every participant, sequencer and mediator of the synchronizer must
  run Canton 3.7.7 or later on the 3.7 line, or 3.8.1 or later on the 3.8 line, before any party signs
  with it.
- A new synchronizer created with Canton 3.7.7's defaults requires every one of its nodes to support
  ML-DSA-65. An existing synchronizer keeps its parameters.

## What it costs on the wire

ML-DSA-65 signatures and public keys are much larger than elliptic-curve ones. On a synchronizer with
traffic control that costs traffic: a submission signed by an ML-DSA-65 party carries a 3309-byte
signature where a P-384 party carries at most 104 bytes, and the topology transactions that onboard the party
carry the 1974-byte key. `PreparedSubmission.CostEstimate` is the participant's estimate for a
prepared submission, or `null` when it sent none; read it before you sign.

## How Canton takes the key

- **Key format.** Canton accepts an ML-DSA-65 external-party key only as an X.509
  `SubjectPublicKeyInfo`, `PublicKeyFormat.DerX509SubjectPublicKeyInfo`; the `Raw` and `Der` formats
  are rejected with `INVALID_ARGUMENT` and `KeyParseAndValidateError(Invalid format for public key:
  Raw)`. A P-384 key goes in as SPKI, and a raw
  uncompressed point under `Raw` is rejected with the same error. Send every external-party key as SPKI.
- **Fingerprint.** The party id ends in the key's fingerprint, the SHA-256 multihash (`1220` followed
  by the 32-byte digest in hex) of the SPKI bytes exactly as you gave them. Only an Ed25519 key is
  unwrapped to the raw 32-byte key before hashing. The clients recompute the fingerprint and refuse a
  participant answer that disagrees with it, so you do not compute it yourself.
- **Signature format.** An ML-DSA-65 signature is sent as `SignatureFormat.Concat`, the FIPS 204
  signature encoding as it stands, with no ASN.1 wrapper. An ECDSA signature (P-256 or P-384) is sent
  as `SignatureFormat.Der`, the ASN.1 encoding of `r` and `s`. An Ed25519 signature is sent as
  `Concat`.

## Signing the hashes

The SDK calls take the signature as bytes, so the signing library is yours. This sketch onboards a
party and then executes a prepared submission, with `sign` standing for whatever holds your key: an
HSM, a KMS or an in-process library.

```csharp
using Canton.Ledger.Abstractions;
using Daml.Runtime.Commands;
using Daml.Runtime.Data;

async Task<Party> OnboardAsync(
    IAdminClient adminClient,
    SynchronizerId synchronizerId,
    ReadOnlyMemory<byte> publicKeySpki,
    Func<ReadOnlyMemory<byte>, byte[]> sign)
{
    var key = new SigningPublicKey(
        PublicKeyFormat.DerX509SubjectPublicKeyInfo, publicKeySpki, SigningKeySpec.MlDsa65);
    var topology = await adminClient.GenerateExternalPartyTopologyAsync(
        new ExternalPartyTopologyRequest(synchronizerId, "alice", key));

    var multiHashSignature = new LedgerSignature(
        SignatureFormat.Concat, sign(topology.MultiHash), topology.PublicKeyFingerprint, SigningAlgorithm.MlDsa65);

    return await adminClient.AllocateExternalPartyAsync(new ExternalPartyAllocation(
        synchronizerId,
        [.. topology.TopologyTransactions.Select(transaction => new SignedTopologyTransaction(transaction, []))],
        [multiHashSignature]));
}

async Task<ExecutedSubmission> SubmitAsync(
    ICantonLedgerClient ledgerClient,
    CommandsSubmission submission,
    Party party,
    string fingerprint,
    Func<ReadOnlyMemory<byte>, byte[]> sign)
{
    var prepared = await ledgerClient.PrepareSubmissionAsync(submission);

    var signature = new LedgerSignature(
        SignatureFormat.Concat, sign(prepared.Hash), fingerprint, SigningAlgorithm.MlDsa65);

    return await ledgerClient.ExecuteSubmissionAndWaitAsync(new SignedSubmission(
        prepared,
        [new PartySignatures(party, [signature])],
        Guid.NewGuid().ToString()));
}
```

`PrepareSubmissionAsync` checks that the hash is the hash of the transaction the participant returned,
not that the transaction is the one you asked for. Decode `PreparedSubmission.PreparedTransaction` and
check its commands before you sign the hash.

For a P-384 key, use `SigningKeySpec.EcP384` and `SigningAlgorithm.EcDsaSha384` in the same calls,
and sign with `SignatureFormat.Der`: in .NET, `ECDsa.SignData` with
`DSASignatureFormat.Rfc3279DerSequence` produces it.

## Signing with ML-DSA-65 on .NET

`System.Security.Cryptography.MLDsa` is the platform implementation, and it is not available
everywhere:

- Microsoft documents that the algorithm is available "on systems where the system cryptographic
  libraries are OpenSSL 3.5 (or newer) or Windows CNG with PQC support"
  ([What's new in .NET 10 libraries](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-10/libraries)).
- That page also marks `MLDsa` as `[Experimental]` under diagnostic `SYSLIB5006` in .NET 10. Measured
  on .NET SDK 10.0.404, a call to `MLDsa.ExportSubjectPublicKeyInfo` on net10.0 fails to compile with
  `SYSLIB5006` until you suppress it; the same call compiled without it on net11.0 (SDK 11.0.100).
- Measured on macOS with .NET SDK 11.0.100 on Apple silicon, `MLDsa.IsSupported` returns `false`.

Check `MLDsa.IsSupported` at startup and fail early. Where it is `false`, sign with a managed library
such as BouncyCastle, or keep the key in an HSM or KMS that signs for you. Whichever you use, hand the
SDK the public key as a 1974-byte SPKI and the signature as the 3309-byte FIPS 204 encoding.

The SDK's own tests sign ML-DSA-65 with BouncyCastle for this reason; no SDK package depends on it.
