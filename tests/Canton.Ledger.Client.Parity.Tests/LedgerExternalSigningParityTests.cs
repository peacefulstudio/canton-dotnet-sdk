// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text.Json;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Testing.Helpers;
using Daml.Codegen.Testing.Conformance.RichTypes;
using Daml.Runtime;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Xunit;

namespace Canton.Ledger.Client.Parity.Tests;

/// <summary>The ids one external-signing parity test uses, unique per test.</summary>
/// <param name="PartyHint">The hint the external party is onboarded under.</param>
/// <param name="SubmissionId">The submission id the signed submission is executed under.</param>
public sealed record ExternalSigningScenario(string PartyHint, string SubmissionId)
{
    /// <summary>Creates a scenario whose ids are unique to this call.</summary>
    public static ExternalSigningScenario CreateUnique()
    {
        var suffix = Guid.NewGuid().ToString("N");
        return new ExternalSigningScenario($"ext-signing-{suffix}", $"ext-signing-submission-{suffix}");
    }
}

/// <summary>
/// The admin and ledger clients of one provider, plus the hook that gives the lane's ledger user
/// act-as rights over a freshly onboarded external party.
/// </summary>
/// <param name="Admin">The provider's admin client.</param>
/// <param name="Client">The provider's ledger client.</param>
/// <param name="GrantActAsAsync">Grants the lane's ledger user act-as rights over the party.</param>
public sealed record ExternalSigningCapability(
    IAdminClient Admin,
    ICantonLedgerClient Client,
    Func<Party, CancellationToken, Task> GrantActAsAsync);

/// <summary>
/// Behavioral parity suite over the external-signing flow — generate topology, allocate an external
/// party, prepare, execute — run through one shared set of bodies. The suite holds the private key
/// itself, as an external signer does; a Fake lane cannot verify signatures, so on it the bodies
/// assert only what the contract promises, while the live lanes have the participant verify every
/// signature.
/// </summary>
/// <remarks>
/// Keys are ECDSA P-256. Per the Canton external-signing tutorials the signature covers the hash
/// bytes as data under ECDSA with SHA-256 (the hash is hashed again), encoded as an ASN.1 DER
/// sequence, and <see cref="LedgerSignature.SignedBy"/> is the key fingerprint returned by
/// <see cref="IAdminClient.GenerateExternalPartyTopologyAsync"/>.
/// </remarks>
public abstract class LedgerExternalSigningParityTests
{
    private static readonly TimeSpan CompletionBudget = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StaleAuthorizationBackoff = TimeSpan.FromSeconds(2);
    private const int CompletionOpenAttempts = 4;

    /// <summary>Opens a lane over this provider's external-signing capability for one scenario.</summary>
    protected abstract Task<CapabilityLane<ExternalSigningCapability>> OpenExternalSigningAsync(
        ExternalSigningScenario scenario, CancellationToken cancellationToken);

    [Fact]
    public async Task AllocateExternalPartyAsync_allocates_the_generated_party_and_lists_it()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var scenario = ExternalSigningScenario.CreateUnique();
        await using var lane = await OpenExternalSigningAsync(scenario, cancellationToken);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var (generated, allocated) = await ExternalSigningSteps.OnboardAsync(lane.Capability, scenario, key, cancellationToken);
        var known = await lane.Capability.Admin.ListKnownPartiesAsync(cancellationToken);

        allocated.Should().Be(generated.Party);
        generated.Party.Value.Should().StartWith(scenario.PartyHint + "::");
        generated.PublicKeyFingerprint.Should().NotBeNullOrWhiteSpace();
        generated.MultiHash.Length.Should().BeGreaterThan(0);
        known.Select(details => details.Party).Should().Contain(allocated);
    }

    [Fact]
    public async Task ExecuteSubmissionAndWaitAsync_commits_a_submission_signed_by_the_external_party()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var scenario = ExternalSigningScenario.CreateUnique();
        await using var lane = await OpenExternalSigningAsync(scenario, cancellationToken);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (generated, party) = await ExternalSigningSteps.OnboardAsync(lane.Capability, scenario, key, cancellationToken);
        await lane.Capability.GrantActAsAsync(party, cancellationToken);

        var signed = await PrepareAndSignAsync(lane.Capability.Client, party, key, generated, scenario, cancellationToken);
        var executed = await lane.Capability.Client.ExecuteSubmissionAndWaitAsync(
            signed, cancellationToken: cancellationToken);
        var transaction = await lane.Capability.Client.GetUpdateByIdAsync(
            executed.UpdateId, new SubmitterInfo(party), cancellationToken: cancellationToken);

        executed.UpdateId.Should().NotBeNullOrWhiteSpace();
        transaction.UpdateId.Should().Be(executed.UpdateId);
        transaction.CreatedContracts.Select(created => created.TemplateId.EntityName).Should().Contain("Marker");
    }

    [Fact]
    public async Task ExecuteSubmissionAndWaitForTransactionAsync_returns_the_created_marker()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var scenario = ExternalSigningScenario.CreateUnique();
        await using var lane = await OpenExternalSigningAsync(scenario, cancellationToken);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (generated, party) = await ExternalSigningSteps.OnboardAsync(lane.Capability, scenario, key, cancellationToken);
        await lane.Capability.GrantActAsAsync(party, cancellationToken);

        var signed = await PrepareAndSignAsync(lane.Capability.Client, party, key, generated, scenario, cancellationToken);
        var transaction = await lane.Capability.Client.ExecuteSubmissionAndWaitForTransactionAsync(
            signed, new SubmitterInfo(party), cancellationToken: cancellationToken);

        transaction.UpdateId.Should().NotBeNullOrWhiteSpace();
        transaction.CreatedContracts.Select(created => created.TemplateId.EntityName).Should().Contain("Marker");
    }

    [Fact]
    public async Task PrepareSubmissionAsync_returns_the_hash_of_an_exercise_it_prepared()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var scenario = ExternalSigningScenario.CreateUnique();
        await using var lane = await OpenExternalSigningAsync(scenario, cancellationToken);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (generated, party) = await ExternalSigningSteps.OnboardAsync(lane.Capability, scenario, key, cancellationToken);
        await lane.Capability.GrantActAsAsync(party, cancellationToken);
        var client = lane.Capability.Client;
        var markerCreate = await PrepareAndSignAsync(
            client, party, key, generated, scenario with { SubmissionId = scenario.SubmissionId + "-create" }, cancellationToken);
        var created = await client.ExecuteSubmissionAndWaitForTransactionAsync(
            markerCreate, new SubmitterInfo(party), cancellationToken: cancellationToken);
        var marker = created.CreatedContracts.First(contract => contract.TemplateId.EntityName == "Marker");

        var prepared = await client.PrepareSubmissionAsync(
            CommandsSubmission.Single(new ContractId<Marker>(marker.ContractId).ArchiveCommand())
                .WithActAs(party)
                .WithCommandId(new CommandId(Guid.NewGuid().ToString())),
            cancellationToken: cancellationToken);
        var executed = await client.ExecuteSubmissionAndWaitAsync(
            ExternalSigningFlow.SignSubmission(prepared, party, key, generated, scenario.SubmissionId), cancellationToken: cancellationToken);

        ExternalSigningSteps.RecomputedHashHex(prepared).Should().Be(Convert.ToHexStringLower(prepared.Hash.Span));
        executed.UpdateId.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task ExecuteSubmissionAsync_is_accepted_and_its_completion_reaches_the_stream()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var scenario = ExternalSigningScenario.CreateUnique();
        await using var lane = await OpenExternalSigningAsync(scenario, cancellationToken);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (generated, party) = await ExternalSigningSteps.OnboardAsync(lane.Capability, scenario, key, cancellationToken);
        await lane.Capability.GrantActAsAsync(party, cancellationToken);
        var client = lane.Capability.Client;
        var signed = await PrepareAndSignAsync(client, party, key, generated, scenario, cancellationToken);
        var endBeforeExecute = await client.GetLedgerEndAsync(cancellationToken: cancellationToken);

        await client.ExecuteSubmissionAsync(signed, cancellationToken: cancellationToken);
        var accepted = await FindAcceptedCompletionAsync(
            lane, party, endBeforeExecute, scenario.SubmissionId, cancellationToken);

        accepted.Should().NotBeNull(
            "the participant echoes the execution's submission id on its accepted completion");
        accepted!.UpdateId.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task GetUpdateByHashAsync_finds_the_transaction_an_executed_submission_committed_by_its_prepared_hash()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var scenario = ExternalSigningScenario.CreateUnique();
        await using var lane = await OpenExternalSigningAsync(scenario, cancellationToken);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (generated, party) = await ExternalSigningSteps.OnboardAsync(lane.Capability, scenario, key, cancellationToken);
        await lane.Capability.GrantActAsAsync(party, cancellationToken);
        var client = lane.Capability.Client;
        var signed = await PrepareAndSignAsync(client, party, key, generated, scenario, cancellationToken);
        var executed = await client.ExecuteSubmissionAndWaitAsync(signed, cancellationToken: cancellationToken);

        var transaction = await client.GetUpdateByHashAsync(
            signed.Prepared.Hash, new SubmitterInfo(party), cancellationToken: cancellationToken);

        transaction.UpdateId.Should().Be(executed.UpdateId);
        transaction.CreatedContracts.Select(created => created.TemplateId.EntityName).Should().Contain("Marker");
    }

    [Fact]
    public async Task GetCompletionByHashAsync_finds_the_accepted_completion_of_an_executed_submission_by_its_prepared_hash()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var scenario = ExternalSigningScenario.CreateUnique();
        await using var lane = await OpenExternalSigningAsync(scenario, cancellationToken);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (generated, party) = await ExternalSigningSteps.OnboardAsync(lane.Capability, scenario, key, cancellationToken);
        await lane.Capability.GrantActAsAsync(party, cancellationToken);
        var client = lane.Capability.Client;
        var signed = await PrepareAndSignAsync(client, party, key, generated, scenario, cancellationToken);
        var executed = await client.ExecuteSubmissionAndWaitAsync(signed, cancellationToken: cancellationToken);

        var completion = await client.GetCompletionByHashAsync(signed.Prepared.Hash, cancellationToken: cancellationToken);

        completion.Accepted.Should().NotBeNull();
        completion.Accepted!.UpdateId.Should().Be(executed.UpdateId);
        completion.Accepted.Completion.SubmissionId.Should().Be(scenario.SubmissionId);
        completion.LastRejected.Should().BeEmpty();
    }

    [Fact]
    public async Task GetJwksAsync_answers_the_signing_keys_of_the_onboarded_external_party_as_JSON_web_keys()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var scenario = ExternalSigningScenario.CreateUnique();
        await using var lane = await OpenExternalSigningAsync(scenario, cancellationToken);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (generated, party) = await ExternalSigningSteps.OnboardAsync(lane.Capability, scenario, key, cancellationToken);
        await lane.Capability.GrantActAsAsync(party, cancellationToken);
        var client = lane.Capability.Client;
        var signed = await PrepareAndSignAsync(client, party, key, generated, scenario, cancellationToken);
        await client.ExecuteSubmissionAndWaitAsync(signed, cancellationToken: cancellationToken);
        var synchronizer = await ExternalSigningFlow.ResolveSynchronizerAsync(client, cancellationToken);

        var keys = await client.GetJwksAsync(
            synchronizer, party, cancellationToken: cancellationToken);

        keys.Should().NotBeEmpty("an external party is onboarded with the signing key its topology names");
        foreach (var jwk in keys)
        {
            using var parsed = JsonDocument.Parse(jwk);
            parsed.RootElement.ValueKind.Should().Be(JsonValueKind.Object);
            parsed.RootElement.TryGetProperty("kty", out var keyType).Should().BeTrue("RFC 7517 requires kty");
            keyType.GetString().Should().NotBeNullOrWhiteSpace();
        }
    }

    internal static async Task<SignedSubmission> PrepareAndSignAsync(
        ICantonLedgerClient client,
        Party party,
        ECDsa key,
        ExternalPartyTopology generated,
        ExternalSigningScenario scenario,
        CancellationToken cancellationToken)
    {
        var prepared = await ExternalSigningFlow.PrepareMarkerAsync(client, party, cancellationToken);

        prepared.PreparedTransaction.Length.Should().BeGreaterThan(0);
        ExternalSigningSteps.RecomputedHashHex(prepared).Should().Be(Convert.ToHexStringLower(prepared.Hash.Span));

        return ExternalSigningFlow.SignSubmission(prepared, party, key, generated, scenario.SubmissionId);
    }

    private static async Task<CompletionStreamEvent.CommandAccepted?> FindAcceptedCompletionAsync(
        CapabilityLane<ExternalSigningCapability> lane,
        Party party,
        LedgerOffset beginExclusive,
        string submissionId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= CompletionOpenAttempts; attempt++)
        {
            var window = await DrainWindowAsync(lane, party, beginExclusive, submissionId, cancellationToken);
            if (window.Accepted is not null || !window.SawStreamError)
            {
                return window.Accepted;
            }

            await Task.Delay(StaleAuthorizationBackoff, cancellationToken);
        }

        return null;
    }

    private static async Task<(CompletionStreamEvent.CommandAccepted? Accepted, bool SawStreamError)> DrainWindowAsync(
        CapabilityLane<ExternalSigningCapability> lane,
        Party party,
        LedgerOffset beginExclusive,
        string submissionId,
        CancellationToken cancellationToken)
    {
        using var window = await lane.HoldStreamWithBudgetAsync(CompletionBudget, cancellationToken);
        try
        {
            await foreach (var streamEvent in lane.Capability.Client.CompletionStreamAsync(
                new SubmitterInfo(party), beginExclusive, window.Token))
            {
                switch (streamEvent)
                {
                    case CompletionStreamEvent.CommandAccepted accepted
                        when accepted.Completion.SubmissionId == submissionId:
                        return (accepted, false);
                    case CompletionStreamEvent.StreamError:
                        return (null, true);
                }
            }
        }
        catch (OperationCanceledException) when (window.Token.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
        }

        return (null, false);
    }
}
