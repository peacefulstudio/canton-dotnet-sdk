// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Net.Http.Headers;
using System.Text;
using AwesomeAssertions;
using Canton.Ledger.Rest.Client.Raw;
using Microsoft.Extensions.DependencyInjection;
using Refit;
using Xunit;

#pragma warning disable CANTONREST001

namespace Canton.Ledger.Rest.Client.Tests;

public class RawApiResponseLimitsTests
{
    private const int OneMiB = 1024 * 1024;
    private const string VersionBodyPrefix = "{\"version\":\"";
    private const string VersionBodySuffix = "\"}";

    private static ServiceProvider BuildProvider(
        HttpMessageHandler primaryHandler,
        TimeSpan? clientTimeout = null,
        long? maxResponseBodyBytes = null)
    {
        var services = new ServiceCollection();
        services.AddRestLedgerRawApis(options =>
        {
            options.HttpAddress = "http://ledger.example:7575";
            if (maxResponseBodyBytes is { } limit)
                options.MaxResponseBodyBytes = limit;
        });
        services.AddHttpClient(ServiceCollectionExtensions.HttpClientName)
            .ConfigureHttpClient(client =>
            {
                if (clientTimeout is { } timeout)
                    client.Timeout = timeout;
            })
            .ConfigurePrimaryHttpMessageHandler(() => primaryHandler);
        return services.BuildServiceProvider();
    }

    private static HttpContent JsonVersionBodyOf(int totalBytes)
    {
        var padding = new string('a', totalBytes - VersionBodyPrefix.Length - VersionBodySuffix.Length);
        var content = new StringContent(VersionBodyPrefix + padding + VersionBodySuffix, Encoding.UTF8);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return content;
    }

    [Fact]
    public async Task Raw_api_body_deadline_follows_the_named_client_timeout()
    {
        using var provider = BuildProvider(
            new ContentServingHandler(() => new NeverCompletingBodyContent()),
            clientTimeout: TimeSpan.FromMilliseconds(200));
        var api = provider.GetRequiredService<IVersionServiceApi>();

        var failure = await Assert.ThrowsAsync<TaskCanceledException>(
            () => api.GetLedgerApiVersion(TestContext.Current.CancellationToken));

        failure.InnerException.Should().BeOfType<TimeoutException>();
        failure.InnerException!.Message.Should().Contain("00:00:00.2000000");
    }

    [Fact]
    public void Raw_api_settings_mirror_the_client_timeout()
    {
        using var tenMinuteClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        using var infiniteClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

        ServiceCollectionExtensions.CreateRefitSettings(tenMinuteClient, 100L * OneMiB)
            .ResponseBodyTimeout.Should().Be(TimeSpan.FromMinutes(10));
        ServiceCollectionExtensions.CreateRefitSettings(infiniteClient, 100L * OneMiB)
            .ResponseBodyTimeout.Should().BeNull();
    }

    [Fact]
    public void Raw_api_settings_cap_the_response_at_MaxResponseBodyBytes_clamped_to_int_max()
    {
        using var client = new HttpClient();

        ServiceCollectionExtensions.CreateRefitSettings(client, 3L * OneMiB)
            .MaxResponseContentLength.Should().Be(3 * OneMiB);
        ServiceCollectionExtensions.CreateRefitSettings(client, long.MaxValue)
            .MaxResponseContentLength.Should().Be(int.MaxValue);
    }

    [Fact]
    public async Task Raw_api_reads_a_17_MiB_body_under_default_options()
    {
        using var provider = BuildProvider(new ContentServingHandler(() => JsonVersionBodyOf(17 * OneMiB)));
        var api = provider.GetRequiredService<IVersionServiceApi>();

        var response = await api.GetLedgerApiVersion(TestContext.Current.CancellationToken);

        response.Version.Length.Should().Be(17 * OneMiB - VersionBodyPrefix.Length - VersionBodySuffix.Length);
    }

    [Fact]
    public async Task Raw_api_rejects_a_body_over_MaxResponseBodyBytes()
    {
        using var provider = BuildProvider(
            new ContentServingHandler(() => JsonVersionBodyOf(2 * OneMiB)),
            maxResponseBodyBytes: OneMiB);
        var api = provider.GetRequiredService<IVersionServiceApi>();

        var failure = await Assert.ThrowsAsync<ApiException>(
            () => api.GetLedgerApiVersion(TestContext.Current.CancellationToken));

        failure.InnerException.Should().BeOfType<HttpRequestException>();
    }

    [Fact]
    public async Task Package_stream_over_16_MiB_is_not_capped()
    {
        var archive = new byte[17 * OneMiB];
        using var provider = BuildProvider(new ContentServingHandler(() => new ByteArrayContent(archive)));
        var api = provider.GetRequiredService<IPackageApi>();

        using var response = await api.GetPackage("e7b1a0f4c2", TestContext.Current.CancellationToken);
        using var received = new MemoryStream();
        await response.Content!.CopyToAsync(received, TestContext.Current.CancellationToken);

        received.Length.Should().Be(17 * OneMiB);
    }
}
