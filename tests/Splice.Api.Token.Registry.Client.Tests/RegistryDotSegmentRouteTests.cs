// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using AwesomeAssertions;
using Splice.Api.Token.Registry.Client.AllocationInstructionV2;
using Splice.Api.Token.Registry.Client.AllocationV1;
using Splice.Api.Token.Registry.Client.AllocationV2;
using Splice.Api.Token.Registry.Client.TokenMetadataV1;
using Splice.Api.Token.Registry.Client.TransferInstructionV1;
using Splice.Api.Token.Registry.Client.TransferInstructionV2;
using Xunit;

namespace Splice.Api.Token.Registry.Client.Tests;

public class RegistryDotSegmentRouteTests
{
    private static readonly Dictionary<string, Func<RegistryDotSegmentRouteTests, string, Task>> RouteCalls = new()
    {
        ["IAllocationV1Api.GetAllocationTransferContext"] =
            (test, value) => test.Api<IAllocationV1Api>().GetAllocationTransferContext(value, new()),
        ["IAllocationV1Api.GetAllocationWithdrawContext"] =
            (test, value) => test.Api<IAllocationV1Api>().GetAllocationWithdrawContext(value, new()),
        ["IAllocationV1Api.GetAllocationCancelContext"] =
            (test, value) => test.Api<IAllocationV1Api>().GetAllocationCancelContext(value, new()),
        ["IAllocationV2Api.GetAllocationWithdrawContext"] =
            (test, value) => test.Api<IAllocationV2Api>().GetAllocationWithdrawContext(value, new()),
        ["IAllocationV2Api.GetAllocationCancelContext"] =
            (test, value) => test.Api<IAllocationV2Api>().GetAllocationCancelContext(value, new()),
        ["IAllocationInstructionV2Api.GetAllocationInstructionAcceptContext"] =
            (test, value) => test.Api<IAllocationInstructionV2Api>().GetAllocationInstructionAcceptContext(value, new()),
        ["IAllocationInstructionV2Api.GetAllocationInstructionWithdrawContext"] =
            (test, value) => test.Api<IAllocationInstructionV2Api>().GetAllocationInstructionWithdrawContext(value, new()),
        ["ITransferInstructionV1Api.GetTransferInstructionAcceptContext"] =
            (test, value) => test.Api<ITransferInstructionV1Api>().GetTransferInstructionAcceptContext(value, new()),
        ["ITransferInstructionV1Api.GetTransferInstructionRejectContext"] =
            (test, value) => test.Api<ITransferInstructionV1Api>().GetTransferInstructionRejectContext(value, new()),
        ["ITransferInstructionV1Api.GetTransferInstructionWithdrawContext"] =
            (test, value) => test.Api<ITransferInstructionV1Api>().GetTransferInstructionWithdrawContext(value, new()),
        ["ITransferInstructionV2Api.GetTransferInstructionAcceptContext"] =
            (test, value) => test.Api<ITransferInstructionV2Api>().GetTransferInstructionAcceptContext(value, new()),
        ["ITransferInstructionV2Api.GetTransferInstructionRejectContext"] =
            (test, value) => test.Api<ITransferInstructionV2Api>().GetTransferInstructionRejectContext(value, new()),
        ["ITransferInstructionV2Api.GetTransferInstructionWithdrawContext"] =
            (test, value) => test.Api<ITransferInstructionV2Api>().GetTransferInstructionWithdrawContext(value, new()),
        ["ITokenMetadataV1Api.GetInstrument"] =
            (test, value) => test.Api<ITokenMetadataV1Api>().GetInstrument(value),
    };

    public static TheoryData<string, string> RoutesWithDotSegments()
    {
        var rows = new TheoryData<string, string>();
        foreach (var route in RouteCalls.Keys)
        {
            rows.Add(route, ".");
            rows.Add(route, "..");
        }

        return rows;
    }

    private RecordingHandler? _handler;

    private TApi Api<TApi>(string responseJson = "{}") where TApi : notnull
    {
        var (api, handler) = RegistryClientFixture.Resolve<TApi>(HttpStatusCode.OK, responseJson);
        _handler = handler;
        return api;
    }

    [Theory]
    [MemberData(nameof(RoutesWithDotSegments))]
    public void A_route_value_of_exactly_a_dot_segment_is_refused_by_Refit_and_nothing_is_sent(string route, string value)
    {
        var act = () => { _ = RouteCalls[route](this, value); };

        var thrown = act.Should().Throw<ArgumentException>().Which;
        thrown.ParamName.Should().Be("value");
        thrown.Message.Should().Contain("Route parameter values cannot contain a dot segment.");
        _handler!.RequestUri.Should().BeNull();
    }

    [Theory]
    [InlineData("a.b")]
    [InlineData("..a")]
    public async Task A_route_value_that_only_contains_dots_is_still_sent(string value)
    {
        var api = Api<ITokenMetadataV1Api>("""{"id":"Amulet","name":"Amulet","symbol":"AMT","decimals":10,"supportedApis":{}}""");

        await api.GetInstrument(value, TestContext.Current.CancellationToken);

        _handler!.RequestUri!.ToString().Should().Be($"https://registry.example/registry/metadata/v1/instruments/{value}");
    }
}
