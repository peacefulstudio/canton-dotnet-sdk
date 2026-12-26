// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using Canton.Ledger.Abstractions;

namespace Canton.Ledger.Testing.Helpers;

/// <summary>
/// A key an external party is onboarded under and signs with, as an external signer holds it: the
/// public half the topology names, and a signature over a hash the participant returned.
/// </summary>
internal interface IExternalPartySigner : IDisposable
{
    SigningPublicKey PublicKey { get; }

    LedgerSignature Sign(ReadOnlyMemory<byte> hash, string fingerprint);
}

/// <summary>An ECDSA key whose signatures the participant expects as ASN.1 DER over the curve's SHA-2 hash.</summary>
internal sealed class EcdsaPartySigner : IExternalPartySigner
{
    private readonly ECDsa _key;
    private readonly HashAlgorithmName _hash;
    private readonly SigningAlgorithm _algorithm;

    private EcdsaPartySigner(ECDsa key, SigningKeySpec keySpec, HashAlgorithmName hash, SigningAlgorithm algorithm)
    {
        _key = key;
        _hash = hash;
        _algorithm = algorithm;
        PublicKey = new SigningPublicKey(PublicKeyFormat.DerX509SubjectPublicKeyInfo, key.ExportSubjectPublicKeyInfo(), keySpec);
    }

    public SigningPublicKey PublicKey { get; }

    internal static EcdsaPartySigner P384() => new(
        ECDsa.Create(ECCurve.NamedCurves.nistP384), SigningKeySpec.EcP384, HashAlgorithmName.SHA384, SigningAlgorithm.EcDsaSha384);

    public LedgerSignature Sign(ReadOnlyMemory<byte> hash, string fingerprint) => new(
        SignatureFormat.Der,
        _key.SignData(hash.Span, _hash, DSASignatureFormat.Rfc3279DerSequence),
        fingerprint,
        _algorithm);

    public void Dispose() => _key.Dispose();
}
