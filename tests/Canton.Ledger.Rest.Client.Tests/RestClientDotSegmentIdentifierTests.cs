// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Resilience;
using Daml.Runtime.Data;
using Microsoft.Extensions.Options;
using Xunit;

namespace Canton.Ledger.Rest.Client.Tests;

public sealed class RestClientDotSegmentIdentifierTests : IDisposable
{
    private static readonly Dictionary<string, (Func<RestAdminClient, string, Task> Call, string ParameterName)> AdminCalls = new()
    {
        ["GetUserAsync"] = ((c, id) => c.GetUserAsync(id), "userId"),
        ["GrantUserRightsAsync"] = ((c, id) => c.GrantUserRightsAsync(id, [new UserRight.ParticipantAdmin()]), "userId"),
        ["RevokeUserRightsAsync"] = ((c, id) => c.RevokeUserRightsAsync(id, [new UserRight.ParticipantAdmin()]), "userId"),
        ["ListUserRightsAsync"] = ((c, id) => c.ListUserRightsAsync(id), "userId"),
        ["UpdateUserAsync"] = ((c, id) => c.UpdateUserAsync(id, new UserUpdate { IsDeactivated = true }), "userId"),
        ["DeleteUserAsync"] = ((c, id) => c.DeleteUserAsync(id), "userId"),
        ["UpdateUserIdentityProviderIdAsync"] = ((c, id) => c.UpdateUserIdentityProviderIdAsync(id, "idp-a", "idp-b"), "userId"),
        ["GetPartiesAsync"] = ((c, id) => c.GetPartiesAsync([new Party(id)]), "parties"),
        ["UpdatePartyDetailsAsync"] = ((c, id) => c.UpdatePartyDetailsAsync(
            new Party(id), new PartyUpdate { Annotations = new Dictionary<string, string> { ["owner"] = "ops" } }), "party"),
        ["GetPackageAsync"] = ((c, id) => c.GetPackageAsync(id), "packageId"),
        ["GetPackageStatusAsync"] = ((c, id) => c.GetPackageStatusAsync(id), "packageId"),
        ["GetIdentityProviderConfigAsync"] = ((c, id) => c.GetIdentityProviderConfigAsync(id), "identityProviderId"),
        ["UpdateIdentityProviderConfigAsync"] = ((c, id) => c.UpdateIdentityProviderConfigAsync(
            id, new IdentityProviderConfigUpdate { IsDeactivated = true }), "identityProviderId"),
        ["DeleteIdentityProviderConfigAsync"] = ((c, id) => c.DeleteIdentityProviderConfigAsync(id), "identityProviderId"),
    };

    private readonly List<StubHttpClientFactory> _factories = [];

    public void Dispose()
    {
        foreach (var factory in _factories)
        {
            factory.Dispose();
        }
    }

    public static TheoryData<string, string> AdminCallsWithDotSegments()
    {
        var rows = new TheoryData<string, string>();
        foreach (var name in AdminCalls.Keys)
        {
            rows.Add(name, ".");
            rows.Add(name, "..");
        }

        return rows;
    }

    private RestAdminClient AdminClientWith(RecordingHttpHandler transport)
    {
        var retryHandler = new RestRetryHandler(Options.Create(new RestLedgerClientOptions
        {
            HttpAddress = "http://localhost:7575",
            Retry = new RetryOptions { Enabled = true, MaxRetryAttempts = 3, Delay = TimeSpan.Zero },
        }))
        {
            InnerHandler = transport,
        };
        var factory = new StubHttpClientFactory(retryHandler);
        _factories.Add(factory);
        return new RestAdminClient(factory);
    }

    private RestLedgerClient LedgerClientWith(RecordingHttpHandler transport)
    {
        var factory = new StubHttpClientFactory(transport);
        _factories.Add(factory);
        return new RestLedgerClient(
            factory,
            Options.Create(new RestLedgerClientOptions { HttpAddress = "http://localhost:7575" }));
    }

    [Theory]
    [MemberData(nameof(AdminCallsWithDotSegments))]
    public void The_admin_client_refuses_a_dot_segment_identifier_at_the_call_and_sends_nothing(string method, string identifier)
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, "{}");
        var client = AdminClientWith(transport);
        var (call, parameterName) = AdminCalls[method];

        var act = () => { _ = call(client, identifier); };

        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be(parameterName);
        transport.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData(".", "synchronizerId")]
    [InlineData("..", "synchronizerId")]
    public void GetJwksAsync_refuses_a_dot_segment_synchronizer_at_the_call_and_sends_nothing(string identifier, string parameterName)
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"keys": []}""");
        var client = LedgerClientWith(transport);

        var act = () => { _ = client.GetJwksAsync(new SynchronizerId(identifier), new Party("alice::1220")); };

        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be(parameterName);
        transport.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    public void GetJwksAsync_refuses_a_dot_segment_party_at_the_call_and_sends_nothing(string identifier)
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"keys": []}""");
        var client = LedgerClientWith(transport);

        var act = () => { _ = client.GetJwksAsync(new SynchronizerId("sync::a"), new Party(identifier)); };

        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("party");
        transport.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("a.b", "/v2/users/a.b")]
    [InlineData("..a", "/v2/users/..a")]
    public async Task GetUserAsync_still_sends_an_identifier_that_only_contains_dots(string identifier, string expectedPath)
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"user": {"id": "x"}}""");

        await AdminClientWith(transport).GetUserAsync(identifier, TestContext.Current.CancellationToken);

        transport.Requests.Should().ContainSingle().Which.PathAndQuery.Should().Be(expectedPath);
    }

    [Theory]
    [InlineData("a.b", "/v2/users/a.b/rights")]
    [InlineData("..a", "/v2/users/..a/rights")]
    public async Task ListUserRightsAsync_still_sends_an_identifier_that_only_contains_dots(string identifier, string expectedPath)
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"rights": []}""");

        await AdminClientWith(transport).ListUserRightsAsync(identifier, TestContext.Current.CancellationToken);

        transport.Requests.Should().ContainSingle().Which.PathAndQuery.Should().Be(expectedPath);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    public async Task ListUserRightsAsync_for_the_authenticated_user_refuses_a_dot_segment_id_the_participant_returned(string authenticatedUserId)
    {
        var transport = new RecordingHttpHandler()
            .WithResponseForPath("/v2/authenticated-user", HttpStatusCode.OK, $$$"""{"user": {"id": "{{{authenticatedUserId}}}"}}""");

        var act = () => AdminClientWith(transport).ListUserRightsAsync("", TestContext.Current.CancellationToken);

        var thrown = await act.Should().ThrowAsync<NotSupportedException>();
        thrown.Which.Message.Should().Contain("cannot be addressed over the JSON Ledger API").And.Contain("gRPC IAdminClient");
        transport.Requests.Should().ContainSingle().Which.PathAndQuery.Should().Be("/v2/authenticated-user");
    }

    [Theory]
    [InlineData("a.b", "/v2/packages/a.b")]
    [InlineData("..a", "/v2/packages/..a")]
    public async Task GetPackageAsync_still_sends_an_identifier_that_only_contains_dots(string identifier, string expectedPath)
    {
        var transport = new RecordingHttpHandler().WithBinaryResponse(HttpStatusCode.OK, [1, 2, 3], "application/octet-stream")
            .WithResponseHeader("Canton-Package-Hash", "1220deadbeef");

        await AdminClientWith(transport).GetPackageAsync(identifier, TestContext.Current.CancellationToken);

        transport.Requests.Should().ContainSingle().Which.PathAndQuery.Should().Be(expectedPath);
    }

    [Theory]
    [InlineData("a.b", "/v2/packages/a.b/status")]
    [InlineData("..a", "/v2/packages/..a/status")]
    public async Task GetPackageStatusAsync_still_sends_an_identifier_that_only_contains_dots(string identifier, string expectedPath)
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"packageStatus": "PACKAGE_STATUS_REGISTERED"}""");

        await AdminClientWith(transport).GetPackageStatusAsync(identifier, TestContext.Current.CancellationToken);

        transport.Requests.Should().ContainSingle().Which.PathAndQuery.Should().Be(expectedPath);
    }

    [Theory]
    [InlineData("a.b", "/v2/parties/a.b")]
    [InlineData("..a", "/v2/parties/..a")]
    public async Task GetPartiesAsync_still_sends_a_party_that_only_contains_dots(string identifier, string expectedPath)
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"partyDetails": []}""");

        await AdminClientWith(transport).GetPartiesAsync([new Party(identifier)], TestContext.Current.CancellationToken);

        transport.Requests.Should().ContainSingle().Which.PathAndQuery.Should().Be(expectedPath);
    }

    [Theory]
    [InlineData("a.b", "/v2/idps/a.b")]
    [InlineData("..a", "/v2/idps/..a")]
    public async Task GetIdentityProviderConfigAsync_still_sends_an_identifier_that_only_contains_dots(string identifier, string expectedPath)
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"identityProviderConfig": {"identityProviderId": "x"}}""");

        await AdminClientWith(transport).GetIdentityProviderConfigAsync(identifier, TestContext.Current.CancellationToken);

        transport.Requests.Should().ContainSingle().Which.PathAndQuery.Should().Be(expectedPath);
    }

    [Theory]
    [InlineData("a.b", "..a", "/v2/jose/jwks/synchronizer/a.b/party/..a")]
    [InlineData("..a", "a..", "/v2/jose/jwks/synchronizer/..a/party/a..")]
    public async Task GetJwksAsync_still_sends_identifiers_that_only_contain_dots(string synchronizer, string party, string expectedPath)
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"keys": []}""");

        await LedgerClientWith(transport).GetJwksAsync(
            new SynchronizerId(synchronizer), new Party(party), cancellationToken: TestContext.Current.CancellationToken);

        transport.Requests.Should().ContainSingle().Which.PathAndQuery.Should().Be(expectedPath);
    }
}
