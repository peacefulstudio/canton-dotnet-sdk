// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text.Json;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Grpc.Client.Integration.Tests;
using Canton.Ledger.Rest.Client.Raw;
using Canton.Ledger.Testing.Helpers;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Data;
using Peaceful.Canton.Localnet.Testing;
using Xunit;

#pragma warning disable CANTONREST001

namespace Canton.Ledger.Rest.Client.Integration.Tests;

/// <summary>
/// LocalNet conformance coverage for <c>GET /v2/jose/jwks/synchronizer/{synchronizer}/party/{party}</c>: a
/// synchronizer the participant is not connected to is answered with <c>SYNCHRONIZER_NOT_FOUND</c> through the
/// typed client, and the signing keys of an externally onboarded party are served as JSON objects that
/// <see cref="WireJsonTextSites"/> reads as the JSON text of each key. The typed client's found path is also
/// covered by the parity suite <c>LedgerExternalSigningParityTests</c>.
/// </summary>
[Trait("Category", "Integration")]
public class RestJwksLiveTests
{
    private const string UnknownSynchronizer =
        "no-such-synchronizer::1220aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public async Task GetJwksAsync_answers_an_unknown_synchronizer_with_SYNCHRONIZER_NOT_FOUND()
    {
        await using var lane = await RestLiveLane.OpenAsync(TestContext.Current.CancellationToken);
        var party = await lane.Fixture.AllocatePartyAsync("rest-jwks", cancellationToken: TestContext.Current.CancellationToken);

        var act = () => lane.LedgerClient.GetJwksAsync(
            new SynchronizerId(UnknownSynchronizer),
            new Party(party.PartyId),
            cancellationToken: TestContext.Current.CancellationToken);

        var refusal = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        refusal.ErrorId.Should().Be("SYNCHRONIZER_NOT_FOUND");
        refusal.CommitState.Should().Be(CommitState.NotCommitted);
    }

    [Fact]
    [Trait("Retires", nameof(WireJsonTextSites))]
    public async Task GetJwks_serves_each_signing_key_of_an_externally_signed_party_as_a_JSON_object()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lane = await RestLiveLane.OpenAsync(cancellationToken);
        await lane.Fixture.UploadDarAsync(RichTypesDar.Path, cancellationToken);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var suffix = Guid.NewGuid().ToString("N");
        var (generated, party) = await ExternalSigningFlow.OnboardAsync(
            lane.Api<IAdminClient>(), lane.LedgerClient, $"rest-jwks-{suffix}", key, cancellationToken);
        await lane.GrantActAsAsync(party.Value, cancellationToken);
        var prepared = await ExternalSigningFlow.PrepareMarkerAsync(lane.LedgerClient, party, cancellationToken);
        await lane.LedgerClient.ExecuteSubmissionAndWaitAsync(
            ExternalSigningFlow.SignSubmission(prepared, party, key, generated, $"rest-jwks-submission-{suffix}"),
            cancellationToken: cancellationToken);
        var synchronizer = await ExternalSigningFlow.ResolveSynchronizerAsync(lane.LedgerClient, cancellationToken);

        var response = await lane.Api<IJoseServiceApi>().GetJwks(synchronizer.Value, party.Value, cancellationToken);
        using var wireClient = lane.CreateWireLevelClient();
        using var wireResponse = await wireClient.GetAsync(
            new Uri(
                $"/v2/jose/jwks/synchronizer/{Uri.EscapeDataString(synchronizer.Value)}/party/{Uri.EscapeDataString(party.Value)}",
                UriKind.Relative),
            cancellationToken);
        using var wireBody = JsonDocument.Parse(await wireResponse.Content.ReadAsStringAsync(cancellationToken));

        response.Keys.Should().NotBeEmpty("an external party is onboarded with the signing key its topology names");
        foreach (var jwk in response.Keys)
        {
            using var parsed = JsonDocument.Parse(jwk);
            parsed.RootElement.ValueKind.Should().Be(JsonValueKind.Object);
            parsed.RootElement.TryGetProperty("kty", out _).Should().BeTrue("RFC 7517 requires kty");
        }

        wireBody.RootElement.GetProperty("keys").EnumerateArray().Should().NotBeEmpty().And.OnlyContain(
            served => served.ValueKind == JsonValueKind.Object,
            "the vendored specification declares each key as a string, and WireJsonTextSites reads the object "
            + "the participant serves as its JSON text. A release that served the declared string form is what "
            + "would retire the transform");
    }
}
