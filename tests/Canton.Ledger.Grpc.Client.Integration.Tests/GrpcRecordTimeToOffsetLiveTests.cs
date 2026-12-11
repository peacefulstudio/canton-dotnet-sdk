// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Grpc.Client.Raw;
using Canton.Ledger.Testing.Helpers;
using Canton.Ledger.Testing.Localnet;
using Com.Daml.Ledger.Api.V2;
using Daml.Codegen.Testing.Conformance.RichTypes;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Microsoft.Extensions.DependencyInjection;
using Peaceful.Canton.Localnet.Testing;
using Xunit;
using RuntimeCommands = Daml.Runtime.Commands;

namespace Canton.Ledger.Grpc.Client.Integration.Tests;

/// <summary>
/// LocalNet coverage for <c>ICantonLedgerClient.ConvertRecordTimeToOffsetAsync</c> over gRPC: a record time
/// the synchronizer has not delivered yet is refused with <c>RECORD_TIME_NOT_OBSERVED_YET</c>. A synchronizer
/// the participant has no update on refuses every conversion as not initialised, so the test commits one
/// transaction first and converts against the synchronizer that transaction reports.
/// </summary>
[Trait("Category", "Integration")]
public class GrpcRecordTimeToOffsetLiveTests
{
    private const string SkipMessage =
        "Skipping: set CANTON_LOCALNET_A_VALIDATOR_1_GRPC_URL, _CLIENT_ID, _CLIENT_SECRET "
        + "(or the legacy un-namespaced CANTON_LOCALNET_* globals) and bring up the localnet "
        + "(canton-localnet up && canton-localnet wait-ready) to run this integration test.";

    [Fact]
    public async Task ConvertRecordTimeToOffsetAsync_refuses_a_record_time_the_synchronizer_has_not_delivered_yet()
    {
        if (!EndpointDiscovery.IsLocalnetAvailable())
        {
            Assert.Skip(SkipMessage);
        }

        await using var fixture = LocalnetFixture.FromEnvironment();
        var darOutcome = await fixture.UploadDarAsync(RichTypesDar.Path, TestContext.Current.CancellationToken);
        Assert.True(
            darOutcome is DarUploadOutcome.Uploaded or DarUploadOutcome.AlreadyKnown,
            $"Unexpected DAR upload outcome: {darOutcome}");
        var party = await fixture.AllocatePartyAsync("record-time", cancellationToken: TestContext.Current.CancellationToken);
        var owner = new Party(party.PartyId);
        await using var actAsRights = ActAsRightsLease.ForValidator(fixture);
        await actAsRights.GrantAsync(party.PartyId, TestContext.Current.CancellationToken);
        await using var services = LocalnetLedgerServices.ForValidator(fixture, fixture.ValidatorUserId);
        var client = services.GetRequiredService<ICantonLedgerClient>();
        var committed = ExerciseOutcomeAssert.IsOne(await client.TrySubmitAndWaitForTransactionAsync(
            RuntimeCommands.CommandsSubmission.Single(RuntimeCommands.CreateCommand.For(new Marker(owner))).WithActAs(owner),
            owner,
            cancellationToken: TestContext.Current.CancellationToken)).Result;
        var updates = new UpdateService.UpdateServiceClient(
            services.GetRequiredService<IGrpcCallInvokerFactory>().CreateCallInvoker());
        var served = await updates.GetUpdateByIdAsync(
            new GetUpdateByIdRequest
            {
                UpdateId = committed.UpdateId,
                UpdateFormat = GrpcSubscribeRequestBuilder.BuildTransactionUpdateFormat(new RuntimeCommands.SubmitterInfo(owner)),
            },
            cancellationToken: TestContext.Current.CancellationToken);
        var synchronizer = new SynchronizerId(served.Transaction.SynchronizerId);

        var act = () => client.ConvertRecordTimeToOffsetAsync(
            DateTimeOffset.UtcNow.AddYears(10), synchronizer, cancellationToken: TestContext.Current.CancellationToken);

        var refusal = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        refusal.ErrorId.Should().Be("RECORD_TIME_NOT_OBSERVED_YET");
        refusal.CommitState.Should().Be(CommitState.NotCommitted);
    }
}
