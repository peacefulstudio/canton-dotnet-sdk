// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Wire;
using Canton.Ledger.Testing.Helpers;
using Daml.Codegen.Testing.Conformance.RichTypes;
using Daml.Runtime.Commands;
using Daml.Runtime.Streams;
using Xunit;

namespace Canton.Ledger.Client.Parity.Tests;

/// <summary>
/// Proves, on a live participant and on each transport, that an external party onboarded under a key
/// scheme other than P-256 can have a submission prepared, verified, signed, executed and observed:
/// the participant verifies every signature the suite produces, topology and transaction alike.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ExternalPartyKeySchemeParityTests
{
    public static TheoryData<string, string> TransportsByScheme => new()
    {
        { "gRPC", "ML-DSA-65" },
        { "gRPC", "P-384" },
        { "JSON", "ML-DSA-65" },
        { "JSON", "P-384" },
    };

    [Theory]
    [MemberData(nameof(TransportsByScheme))]
    public async Task ExecuteSubmissionAndWaitForTransactionAsync_commits_a_Marker_for_a_party_onboarded_under_the_key_scheme(
        string transportName, string schemeName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var scenario = ExternalSigningScenario.CreateUnique();
        using var signer = ExternalPartySigners.Create(schemeName);
        await using var lane = await LiveTransports.OpenExternalSigningAsync(
            LiveTransports.ByName(transportName), cancellationToken);
        var client = lane.Capability.Client;

        var (generated, party) = await ExternalSigningFlow.OnboardAsync(
            lane.Capability.Admin, client, scenario.PartyHint, signer, cancellationToken);
        await lane.Capability.GrantActAsAsync(party, cancellationToken);
        var prepared = await ExternalSigningFlow.PrepareMarkerAsync(client, party, cancellationToken);
        var committed = await client.ExecuteSubmissionAndWaitForTransactionAsync(
            ExternalSigningFlow.SignSubmission(prepared, party, signer, generated, scenario.SubmissionId),
            new SubmitterInfo(party),
            cancellationToken: cancellationToken);
        var active = await client.GetActiveContractsPageAsync<Marker>(
            new SubmitterInfo(party), committed.CompletionOffset, cancellationToken: cancellationToken);

        generated.PublicKeyFingerprint.Should().Be(ExternalPartyIdentity.FingerprintOf(signer.PublicKey));
        generated.Party.Value.Should().EndWith("::" + generated.PublicKeyFingerprint);
        ExternalSigningSteps.RecomputedHashHex(prepared).Should().Be(Convert.ToHexStringLower(prepared.Hash.Span));
        committed.CreatedContracts.Select(created => created.TemplateId.EntityName).Should().Contain("Marker");
        active.Entries.OfType<AcsSnapshotEntry<Marker>.Created>().Select(created => created.ContractId.Value)
            .Should().Contain(committed.CreatedContracts.Single(created => created.TemplateId.EntityName == "Marker").ContractId);
    }
}
