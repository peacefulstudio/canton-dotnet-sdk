// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Canton.Ledger.Testing.Helpers;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace Canton.Ledger.Client.Parity.Tests;

/// <summary>
/// An ML-DSA-65 key, generated and signed with through BouncyCastle because the in-box
/// <c>System.Security.Cryptography.MLDsa</c> is unsupported on macOS. The participant takes the public key as
/// an X.509 <c>SubjectPublicKeyInfo</c> and the FIPS 204 signature as it is, in the concat format.
/// </summary>
internal sealed class MlDsa65PartySigner : IExternalPartySigner
{
    private readonly MLDsaPrivateKeyParameters _privateKey;

    internal MlDsa65PartySigner()
    {
        var generator = new MLDsaKeyPairGenerator();
        generator.Init(new MLDsaKeyGenerationParameters(new SecureRandom(), MLDsaParameters.ml_dsa_65));
        var pair = generator.GenerateKeyPair();
        _privateKey = (MLDsaPrivateKeyParameters)pair.Private;
        PublicKey = new SigningPublicKey(
            PublicKeyFormat.DerX509SubjectPublicKeyInfo,
            SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(pair.Public).GetDerEncoded(),
            SigningKeySpec.MlDsa65);
    }

    public SigningPublicKey PublicKey { get; }

    public LedgerSignature Sign(ReadOnlyMemory<byte> hash, string fingerprint)
    {
        var signer = new MLDsaSigner(MLDsaParameters.ml_dsa_65, deterministic: false);
        signer.Init(true, _privateKey);
        signer.BlockUpdate(hash.Span);
        return new LedgerSignature(SignatureFormat.Concat, signer.GenerateSignature(), fingerprint, SigningAlgorithm.MlDsa65);
    }

    public void Dispose()
    {
    }
}

internal static class ExternalPartySigners
{
    internal static IExternalPartySigner Create(string schemeName) => schemeName switch
    {
        "ML-DSA-65" => new MlDsa65PartySigner(),
        "P-384" => EcdsaPartySigner.P384(),
        _ => throw new ArgumentOutOfRangeException(nameof(schemeName), schemeName, "Unknown key scheme."),
    };
}
