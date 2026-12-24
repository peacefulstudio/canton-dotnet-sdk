// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Ledger.Abstractions;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Grpc.Core;
using Xunit;

namespace Canton.Ledger.Grpc.Client.Tests;

public sealed class GrpcStreamFaultErrorIdParityTests : StreamFaultErrorIdParityTests
{
    private static readonly Party Alice = new("party::alice");

    private static readonly LedgerOffset SnapshotOffset = LedgerOffset.At(1);

    private static readonly ViewDescriptor<InterfaceMarker, InterfaceMarkerView> View = new();

    protected override Task<ObservedStreamFault> TerminalFaultAsync(StreamFaultArm arm, ParticipantFault fault)
    {
        var client = GrpcClientHarness.CreateClients(new FailingStreamCallInvoker(WireFault(fault))).Ledger;
        var cancellationToken = TestContext.Current.CancellationToken;

        return arm switch
        {
            StreamFaultArm.UpdateStream => TerminalFaultOfAsync(
                client.SubscribeAsync<TemplateMarker>(Alice, SnapshotOffset, cancellationToken: cancellationToken)),
            StreamFaultArm.InterfaceUpdateStream => TerminalFaultOfAsync(
                client.SubscribeAsync(View, Alice, SnapshotOffset, cancellationToken: cancellationToken)),
            StreamFaultArm.ActiveContracts => TerminalFaultOfAsync(
                client.SubscribeActiveAsync<TemplateMarker>(Alice, SnapshotOffset, cancellationToken: cancellationToken)),
            StreamFaultArm.InterfaceActiveContracts => TerminalFaultOfAsync(
                client.SubscribeActiveAsync(View, Alice, SnapshotOffset, cancellationToken: cancellationToken)),
            StreamFaultArm.CompletionStream => TerminalFaultOfAsync(
                client.CompletionStreamAsync(Alice, cancellationToken: cancellationToken)),
            _ => throw new ArgumentOutOfRangeException(nameof(arm), arm, null),
        };
    }

    private static RpcException WireFault(ParticipantFault fault) =>
        fault.ErrorId is null
            ? new RpcException(new Status(StatusCode.Unavailable, "transient down"))
            : CategorisedRpcException.WithCategory(StatusCode.Aborted, fault.ErrorId, "the participant refused the stream", "2");
}
