// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Rest.Client.Raw;
using Refit;
using Xunit;

#pragma warning disable CANTONREST001

namespace Canton.Ledger.Rest.Client.Tests;

public sealed class RawApiDotSegmentRouteTests : IDisposable
{
    private static readonly Dictionary<string, Func<HttpClient, string, Task>> RouteCalls = new()
    {
        ["IIdentityProviderConfigServiceApi.GetIdentityProviderConfig"] =
            (client, value) => Api<IIdentityProviderConfigServiceApi>(client).GetIdentityProviderConfig(value),
        ["IIdentityProviderConfigServiceApi.DeleteIdentityProviderConfig"] =
            (client, value) => Api<IIdentityProviderConfigServiceApi>(client).DeleteIdentityProviderConfig(value),
        ["IIdentityProviderConfigServiceApi.UpdateIdentityProviderConfig"] =
            (client, value) => Api<IIdentityProviderConfigServiceApi>(client).UpdateIdentityProviderConfig(value, new()),
        ["IJoseServiceApi.GetJwks.synchronizerId"] =
            (client, value) => Api<IJoseServiceApi>(client).GetJwks(value, "alice::1220"),
        ["IJoseServiceApi.GetJwks.partyId"] =
            (client, value) => Api<IJoseServiceApi>(client).GetJwks("sync::a", value),
        ["IPackageServiceApi.GetPackage"] =
            (client, value) => Api<IPackageServiceApi>(client).GetPackage(value),
        ["IPackageServiceApi.GetPackageStatus"] =
            (client, value) => Api<IPackageServiceApi>(client).GetPackageStatus(value),
        ["IPartyManagementServiceApi.UpdatePartyDetails"] =
            (client, value) => Api<IPartyManagementServiceApi>(client).UpdatePartyDetails(value, new()),
        ["IPartyManagementServiceApi.GetParties"] =
            (client, value) => Api<IPartyManagementServiceApi>(client).GetParties(value),
        ["IUserManagementServiceApi.UpdateUser"] =
            (client, value) => Api<IUserManagementServiceApi>(client).UpdateUser(value, new()),
        ["IUserManagementServiceApi.GetUser"] =
            (client, value) => Api<IUserManagementServiceApi>(client).GetUser(value),
        ["IUserManagementServiceApi.DeleteUser"] =
            (client, value) => Api<IUserManagementServiceApi>(client).DeleteUser(value),
        ["IUserManagementServiceApi.UpdateUserIdentityProviderId"] =
            (client, value) => Api<IUserManagementServiceApi>(client).UpdateUserIdentityProviderId(value, new()),
        ["IUserManagementServiceApi.ListUserRights"] =
            (client, value) => Api<IUserManagementServiceApi>(client).ListUserRights(value),
        ["IUserManagementServiceApi.GrantUserRights"] =
            (client, value) => Api<IUserManagementServiceApi>(client).GrantUserRights(value, new()),
        ["IUserManagementServiceApi.RevokeUserRights"] =
            (client, value) => Api<IUserManagementServiceApi>(client).RevokeUserRights(value, new()),
        ["IPackageApi.GetPackage"] =
            (client, value) => Api<IPackageApi>(client).GetPackage(value),
        ["IPartyManagementApi.GetParties"] =
            (client, value) => Api<IPartyManagementApi>(client).GetParties(value),
        ["IUserManagementApi.GetUser"] =
            (client, value) => Api<IUserManagementApi>(client).GetUser(value),
        ["IUserManagementApi.DeleteUser"] =
            (client, value) => Api<IUserManagementApi>(client).DeleteUser(value),
        ["IUserManagementApi.ListUserRights"] =
            (client, value) => Api<IUserManagementApi>(client).ListUserRights(value),
    };

    private readonly RecordingHttpHandler _transport = new();
    private readonly HttpClient _client;

    public RawApiDotSegmentRouteTests()
    {
        _client = new HttpClient(_transport) { BaseAddress = new Uri("http://localhost:7575") };
    }

    public void Dispose() => _client.Dispose();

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

    private static TApi Api<TApi>(HttpClient client) where TApi : class =>
        RestService.ForGenerated<TApi>(client, ServiceCollectionExtensions.CreateRefitSettings(client, 3L * 1024 * 1024));

    [Theory]
    [MemberData(nameof(RoutesWithDotSegments))]
    public void A_route_value_of_exactly_a_dot_segment_is_refused_by_Refit_and_nothing_is_sent(string route, string value)
    {
        var act = () => { _ = RouteCalls[route](_client, value); };

        var thrown = act.Should().Throw<ArgumentException>().Which;
        thrown.ParamName.Should().Be("value");
        thrown.Message.Should().Contain("Route parameter values cannot contain a dot segment.");
        _transport.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("a.b")]
    [InlineData("..a")]
    public async Task A_route_value_that_only_contains_dots_is_still_sent(string value)
    {
        var api = Api<IUserManagementServiceApi>(_client);

        await api.GetUser(value, cancellationToken: TestContext.Current.CancellationToken);

        _transport.Requests.Should().ContainSingle().Which.PathAndQuery.Should().Be($"/v2/users/{value}");
    }
}
