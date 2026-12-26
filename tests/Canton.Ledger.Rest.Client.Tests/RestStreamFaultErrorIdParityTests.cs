// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using Daml.Ledger.Abstractions;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Xunit;

namespace Canton.Ledger.Rest.Client.Tests;

public sealed class RestStreamFaultErrorIdParityTests : StreamFaultErrorIdParityTests, IDisposable
{
    private static readonly Party Alice = new("party::alice");

    private static readonly LedgerOffset From = LedgerOffset.At(5);

    private static readonly LedgerOffset To = LedgerOffset.At(11);

    private static readonly ViewDescriptor<InterfaceMarker, InterfaceMarkerView> View = new();

    private readonly List<StubHttpClientFactory> _factories = [];

    public void Dispose()
    {
        foreach (var factory in _factories)
        {
            factory.Dispose();
        }
    }

    protected override Task<ObservedStreamFault> TerminalFaultAsync(StreamFaultArm arm, ParticipantFault fault)
    {
        var factory = new StubHttpClientFactory(WireFault(fault));
        _factories.Add(factory);
        var client = new RestLedgerClient(factory);
        var cancellationToken = TestContext.Current.CancellationToken;

        return arm switch
        {
            StreamFaultArm.UpdateStream => TerminalFaultOfAsync(
                client.SubscribeAsync<TemplateMarker>(Alice, From, To, cancellationToken)),
            StreamFaultArm.InterfaceUpdateStream => TerminalFaultOfAsync(
                client.SubscribeAsync(View, Alice, From, To, cancellationToken)),
            StreamFaultArm.ActiveContracts => TerminalFaultOfAsync(
                client.SubscribeActiveAsync<TemplateMarker>(Alice, From, cancellationToken: cancellationToken)),
            StreamFaultArm.InterfaceActiveContracts => TerminalFaultOfAsync(
                client.SubscribeActiveAsync(View, Alice, From, cancellationToken: cancellationToken)),
            StreamFaultArm.CompletionStream => TerminalFaultOfAsync(
                client.CompletionStreamAsync(Alice, LedgerOffset.Begin, cancellationToken)),
            _ => throw new ArgumentOutOfRangeException(nameof(arm), arm, null),
        };
    }

    private static RecordingHttpHandler WireFault(ParticipantFault fault) =>
        new RecordingHttpHandler().WithResponse(
            fault.ErrorId is null ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Conflict,
            fault.ErrorId is null
                ? string.Empty
                : $$"""{"code": "{{fault.ErrorId}}", "cause": "the participant refused the stream", "errorCategory": 2}""");
}
