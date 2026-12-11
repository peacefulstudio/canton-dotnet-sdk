// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Canton.Ledger.Testing;
using Daml.Codegen.Testing.Conformance.RichTypes;
using Daml.Runtime;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;

namespace Canton.Ledger.Client.Parity.Tests;

public sealed class FakeLedgerExternalSigningParityTests : LedgerExternalSigningParityTests
{
    protected override Task<CapabilityLane<ExternalSigningCapability>> OpenExternalSigningAsync(
        ExternalSigningScenario scenario, CancellationToken cancellationToken)
    {
        var party = new Party($"{scenario.PartyHint}::1220fake");
        var updateId = "fake-update-1";
        var admin = FakeAdminClient.Create()
            .WithExternalPartyTopology(new ExternalPartyTopology(
                party, "1220fake", [new byte[] { 1 }, new byte[] { 2 }], new byte[] { 3, 4 }))
            .WithAllocatedExternalParty(party)
            .WithParties(new PartyDetails(party, IsLocal: true))
            .Build();
        var createdMarker = new CreatedContract(
            "0", "fake-marker-cid", Marker.TemplateId, new Marker(party).ToRecord(), [party], [party], []);
        var transaction = new TransactionResult(
            updateId, LedgerOffset.At(6), [createdMarker], [], new CommandId("fake-command"));
        var preparedHash = Convert.FromHexString("b417b2c3ddfe7365d87143bb68dee13aa14c912f77db8d8e30627cac3744fb8c");
        var acceptedCompletion = new CompletionStreamEvent.CommandAccepted(
            new Completion(
                new CommandId("fake-command"),
                LedgerOffset.At(6),
                [party],
                new SynchronizerTime("fake-sync", DateTimeOffset.UnixEpoch),
                scenario.SubmissionId,
                UserId: null,
                DeduplicationPeriod: null,
                PaidTrafficCost: 0L,
                TraceContext: null),
            updateId);
        var client = FakeLedgerClient.Create()
            .WithLedgerEnd(LedgerOffset.At(5))
            .WithConnectedSynchronizers(new ConnectedSynchronizer("global", "fake-sync", SynchronizerPermissionLevel.Submission))
            .WithPreparedSubmission(new PreparedSubmission(
                Convert.FromHexString("120b2a0966616b652d75756964"),
                preparedHash,
                HashingSchemeVersion.V2,
                null,
                null))
            .WithExecutedSubmission(new ExecutedSubmission(updateId, LedgerOffset.At(6)))
            .WithExecutedTransaction(transaction)
            .WithUpdateById(updateId, transaction)
            .WithUpdateByHash(preparedHash, transaction)
            .WithCompletionByHash(preparedHash, new CompletionByHashResult(acceptedCompletion, []))
            .WithCompletionEvents(acceptedCompletion)
            .WithJwks(
                new SynchronizerId("fake-sync"),
                party,
                ["{\"kty\":\"EC\",\"crv\":\"P-256\",\"x\":\"f83OJ3D2xF1Bg8vub9tLe1gHMzV76e8Tus9uPHvRVEU\",\"y\":\"x_FEzRu9m36HLN_tue659LNpXW6pCyStikYjKIWI5a0\"}"])
            .Build();

        return Task.FromResult(new CapabilityLane<ExternalSigningCapability>(
            new ExternalSigningCapability(admin, client, (_, _) => Task.CompletedTask),
            client.DisposeAsync));
    }
}
