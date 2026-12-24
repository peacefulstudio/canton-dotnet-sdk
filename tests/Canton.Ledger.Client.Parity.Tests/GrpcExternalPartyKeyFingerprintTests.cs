// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Wire;
using Canton.Ledger.Testing.Helpers;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Data;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using Xunit;

namespace Canton.Ledger.Client.Parity.Tests;

/// <summary>
/// Measures, on a live participant, which key encodings <c>GenerateExternalPartyTopology</c> accepts for the
/// key specs whose fingerprint rule differs from Ed25519, and that the fingerprint it returns is the one
/// <see cref="ExternalPartyIdentity.FingerprintOf"/> computes. A key pair is generated per test, so these
/// tests pin no fingerprint; the pinned vectors live in the Kernel unit tests.
/// </summary>
[Trait("Category", "Integration")]
public sealed class GrpcExternalPartyKeyFingerprintTests
{
    [Fact]
    public async Task GenerateExternalPartyTopologyAsync_fingerprints_an_ML_DSA_65_SubjectPublicKeyInfo_as_FingerprintOf_does()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var participant = await ParticipantSession.OpenAsync(cancellationToken);
        var key = new SigningPublicKey(
            PublicKeyFormat.DerX509SubjectPublicKeyInfo, MlDsa65SubjectPublicKeyInfo(), SigningKeySpec.MlDsa65);

        var generated = await participant.GenerateAsync(key, cancellationToken);

        generated.PublicKeyFingerprint.Should().Be(ExternalPartyIdentity.FingerprintOf(key));
        generated.Party.Value.Should().EndWith("::" + generated.PublicKeyFingerprint);
    }

    [Fact]
    public async Task GenerateExternalPartyTopologyAsync_rejects_a_raw_ML_DSA_65_key()
    {
        var key = new SigningPublicKey(PublicKeyFormat.Raw, MlDsa65RawPublicKey(), SigningKeySpec.MlDsa65);

        await AssertRejectedAsync(key, "Invalid format for public key: Raw");
    }

    [Fact]
    public async Task GenerateExternalPartyTopologyAsync_fingerprints_a_P384_SubjectPublicKeyInfo_as_FingerprintOf_does()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var participant = await ParticipantSession.OpenAsync(cancellationToken);
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var key = new SigningPublicKey(
            PublicKeyFormat.DerX509SubjectPublicKeyInfo, ecdsa.ExportSubjectPublicKeyInfo(), SigningKeySpec.EcP384);

        var generated = await participant.GenerateAsync(key, cancellationToken);

        generated.PublicKeyFingerprint.Should().Be(ExternalPartyIdentity.FingerprintOf(key));
        generated.Party.Value.Should().EndWith("::" + generated.PublicKeyFingerprint);
    }

    [Fact]
    public async Task GenerateExternalPartyTopologyAsync_rejects_a_raw_P384_point()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var point = ecdsa.ExportParameters(false).Q;
        var key = new SigningPublicKey(PublicKeyFormat.Raw, new byte[] { 0x04 }.Concat(point.X!).Concat(point.Y!).ToArray(), SigningKeySpec.EcP384);

        await AssertRejectedAsync(key, "Invalid format for public key: Raw");
    }

    [Fact]
    public async Task GenerateExternalPartyTopologyAsync_accepts_a_P384_SubjectPublicKeyInfo_sent_as_Der_and_fingerprints_it_like_the_SubjectPublicKeyInfo_format()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var participant = await ParticipantSession.OpenAsync(cancellationToken);
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var spki = ecdsa.ExportSubjectPublicKeyInfo();
        var asDer = new SigningPublicKey(PublicKeyFormat.Der, spki, SigningKeySpec.EcP384);
        var asSpki = new SigningPublicKey(PublicKeyFormat.DerX509SubjectPublicKeyInfo, spki, SigningKeySpec.EcP384);

        var generated = await participant.GenerateAsync(asDer, cancellationToken);

        generated.PublicKeyFingerprint.Should().Be(ExternalPartyIdentity.FingerprintOf(asSpki));
        generated.PublicKeyFingerprint.Should().Be(ExternalPartyIdentity.FingerprintOf(asDer));
    }

    private static async Task AssertRejectedAsync(SigningPublicKey key, string expectedDetail)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var participant = await ParticipantSession.OpenAsync(cancellationToken);

        var act = () => participant.GenerateAsync(key, cancellationToken);

        var message = (await act.Should().ThrowAsync<LedgerOperationException>()).Which.Message;
        message.Should().Contain("INVALID_ARGUMENT").And.Contain(expectedDetail);
    }

    private sealed class ParticipantSession(
        CapabilityLane<ExternalSigningCapability> lane, SynchronizerId synchronizer) : IAsyncDisposable
    {
        internal static async Task<ParticipantSession> OpenAsync(CancellationToken cancellationToken)
        {
            var lane = await LiveTransports.OpenExternalSigningAsync(LiveTransports.Grpc, cancellationToken);
            try
            {
                var synchronizer = await ExternalSigningFlow.ResolveSynchronizerAsync(lane.Capability.Client, cancellationToken);
                return new ParticipantSession(lane, synchronizer);
            }
            catch
            {
                await lane.DisposeAsync();
                throw;
            }
        }

        internal Task<ExternalPartyTopology> GenerateAsync(SigningPublicKey key, CancellationToken cancellationToken) =>
            lane.Capability.Admin.GenerateExternalPartyTopologyAsync(
                new ExternalPartyTopologyRequest(synchronizer, "key-fingerprint-" + Guid.NewGuid().ToString("N"), key),
                cancellationToken);

        public ValueTask DisposeAsync() => lane.DisposeAsync();
    }

    private static byte[] MlDsa65SubjectPublicKeyInfo() =>
        SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(MlDsa65PublicKey()).GetDerEncoded();

    private static byte[] MlDsa65RawPublicKey() => MlDsa65PublicKey().GetEncoded();

    private static MLDsaPublicKeyParameters MlDsa65PublicKey()
    {
        var generator = new MLDsaKeyPairGenerator();
        generator.Init(new MLDsaKeyGenerationParameters(new SecureRandom(), MLDsaParameters.ml_dsa_65));
        return (MLDsaPublicKeyParameters)generator.GenerateKeyPair().Public;
    }
}
