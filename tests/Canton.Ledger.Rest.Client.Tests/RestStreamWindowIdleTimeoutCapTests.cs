// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Net.Http;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

#pragma warning disable CANTONREST001

namespace Canton.Ledger.Rest.Client.Tests;

public sealed class RestStreamWindowIdleTimeoutCapTests
{
    private const string HttpClientName = "Canton.Ledger.Rest";

    private static ServiceProvider BuildProvider(
        TimeSpan streamWindowIdleTimeout, Action<IHttpClientBuilder>? configureNamedClient = null)
    {
        var services = new ServiceCollection();
        services.AddRestLedgerClient(options =>
        {
            options.HttpAddress = "http://ledger.example:7575";
            options.StreamWindowIdleTimeout = streamWindowIdleTimeout;
        });
        configureNamedClient?.Invoke(services.AddHttpClient(HttpClientName));
        return services.BuildServiceProvider();
    }

    private static HttpClient CreateNamedClient(ServiceProvider provider) =>
        provider.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName);

    private static string DefaultCapRefusal(string idleTimeout) =>
        $"RestLedgerClientOptions.StreamWindowIdleTimeout is {idleTimeout}, not below the 00:01:40 Timeout of the "
        + "HttpClient named 'Canton.Ledger.Rest', which ends every window before the participant answers it. "
        + "Set StreamWindowIdleTimeout below that Timeout, or raise that HttpClient's Timeout above it.";

    [Fact]
    public void An_idle_timeout_just_below_the_default_HttpClient_timeout_is_accepted()
    {
        using var provider = BuildProvider(TimeSpan.FromMilliseconds(99_999));

        using var client = CreateNamedClient(provider);

        client.Timeout.Should().Be(TimeSpan.FromSeconds(100));
    }

    [Fact]
    public void An_idle_timeout_equal_to_the_default_HttpClient_timeout_is_refused_naming_the_option_and_the_cap()
    {
        using var provider = BuildProvider(TimeSpan.FromSeconds(100));

        var act = () => CreateNamedClient(provider);

        act.Should().Throw<OptionsValidationException>().Which.Message.Should().Be(
            DefaultCapRefusal("00:01:40"));
    }

    [Fact]
    public void An_idle_timeout_above_the_default_HttpClient_timeout_is_refused_naming_the_option_and_the_cap()
    {
        using var provider = BuildProvider(TimeSpan.FromSeconds(101));

        var act = () => CreateNamedClient(provider);

        act.Should().Throw<OptionsValidationException>().Which.Message.Should().Be(
            DefaultCapRefusal("00:01:41"));
    }

    [Fact]
    public void An_idle_timeout_is_compared_with_the_Timeout_the_host_set_on_the_named_HttpClient()
    {
        using var provider = BuildProvider(
            TimeSpan.FromSeconds(120),
            named => named.ConfigureHttpClient(client => client.Timeout = TimeSpan.FromMinutes(5)));

        using var client = CreateNamedClient(provider);

        client.Timeout.Should().Be(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void An_idle_timeout_above_a_Timeout_the_host_lowered_on_the_named_HttpClient_is_refused()
    {
        using var provider = BuildProvider(
            TimeSpan.FromSeconds(3),
            named => named.ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(2)));

        var act = () => CreateNamedClient(provider);

        act.Should().Throw<OptionsValidationException>().Which.Message.Should()
            .Contain("is 00:00:03, not below the 00:00:02 Timeout of the HttpClient named 'Canton.Ledger.Rest'");
    }

    [Fact]
    public void An_idle_timeout_is_accepted_when_the_host_removed_the_Timeout_of_the_named_HttpClient()
    {
        using var provider = BuildProvider(
            TimeSpan.FromHours(1),
            named => named.ConfigureHttpClient(client => client.Timeout = Timeout.InfiniteTimeSpan));

        using var client = CreateNamedClient(provider);

        client.Timeout.Should().Be(Timeout.InfiniteTimeSpan);
    }

    [Fact]
    public void The_raw_apis_registration_streams_nothing_and_leaves_the_named_HttpClient_Timeout_unchecked()
    {
        var services = new ServiceCollection();
        services.AddRestLedgerRawApis(options => options.HttpAddress = "http://ledger.example:7575");
        services.AddHttpClient(HttpClientName).ConfigureHttpClient(client => client.Timeout = TimeSpan.FromMilliseconds(200));
        using var provider = services.BuildServiceProvider();

        using var client = CreateNamedClient(provider);

        client.Timeout.Should().Be(TimeSpan.FromMilliseconds(200));
    }
}
