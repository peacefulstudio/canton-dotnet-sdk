// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Xunit;

namespace Canton.Ledger.Client.Parity.Tests;

/// <summary>
/// Behavioral parity suite over <see cref="ICantonLedgerClient.ConvertRecordTimeToOffsetAsync"/>, run against
/// the gRPC and REST clients through one shared set of test bodies. A synchronizer on which the participant has
/// no update yet refuses every conversion as not initialised, so each body commits one externally signed
/// transaction first and converts against the synchronizer that transaction's completion reports.
/// </summary>
public abstract class LedgerRecordTimeConversionParityTests
{
    /// <summary>Opens a lane over this transport's external-signing capability for one scenario.</summary>
    protected abstract Task<CapabilityLane<ExternalSigningCapability>> OpenExternalSigningAsync(
        ExternalSigningScenario scenario, CancellationToken cancellationToken);

    [Fact]
    public async Task ConvertRecordTimeToOffsetAsync_refuses_a_record_time_ten_years_ahead_as_not_observed_yet_and_not_committed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var scenario = ExternalSigningScenario.CreateUnique();
        await using var lane = await OpenExternalSigningAsync(scenario, cancellationToken);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (generated, party) = await ExternalSigningSteps.OnboardAsync(lane.Capability, scenario, key, cancellationToken);
        await lane.Capability.GrantActAsAsync(party, cancellationToken);
        var client = lane.Capability.Client;
        var signed = await LedgerExternalSigningParityTests.PrepareAndSignAsync(
            client, party, key, generated, scenario, cancellationToken);
        await client.ExecuteSubmissionAndWaitAsync(signed, cancellationToken: cancellationToken);
        var completion = await client.GetCompletionByHashAsync(signed.Prepared.Hash, cancellationToken: cancellationToken);
        var synchronizer = new SynchronizerId(completion.Accepted!.Completion.SynchronizerTime.SynchronizerId);

        var act = () => client.ConvertRecordTimeToOffsetAsync(
            DateTimeOffset.UtcNow.AddYears(10), synchronizer, cancellationToken: cancellationToken);

        var refusal = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        refusal.ErrorId.Should().Be("RECORD_TIME_NOT_OBSERVED_YET");
        refusal.Category.Should().Be(DamlErrorCategory.InvalidGivenCurrentSystemStateSeekAfterEnd);
        refusal.CommitState.Should().Be(CommitState.NotCommitted);
    }
}
