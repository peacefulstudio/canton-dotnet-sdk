// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Net;
using System.Text;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Resilience;
using Canton.Ledger.Kernel.Telemetry;
using Canton.Ledger.Rest.Client.Raw;
using Canton.Ledger.Testing.Helpers;
using Daml.Ledger.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Refit;
using Xunit;

#pragma warning disable CANTONREST001

namespace Canton.Ledger.Rest.Client.Tests;

public sealed class RestActivityHandlerReasonPhrasePrivacyTests
{
    private const string SecretMarker = "reason-phrase-secret-3f9a";

    private static Func<Stream, CancellationToken, Task> Http11Answer(string statusLine) =>
        async (stream, token) =>
        {
            var response = $"{statusLine}\r\nContent-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{{}}";
            await stream.WriteAsync(Encoding.UTF8.GetBytes(response), token);
            await stream.FlushAsync(token);
        };

    private static ServiceProvider ProviderTalkingTo(ScriptedRejectionServer server, Action<RestLedgerClientOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddRestLedgerRawApis(options =>
        {
            options.HttpAddress = server.Address.ToString();
            configure?.Invoke(options);
        });
        services.AddHttpClient(ServiceCollectionExtensions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler());
        return services.BuildServiceProvider();
    }

    private static async Task<IReadOnlyList<Activity>> SpansOfFailedVersionCallAsync<TFailure>(
        string statusLine, Action<RestLedgerClientOptions>? configure = null, bool replayable = false)
        where TFailure : Exception
    {
        using var server = new ScriptedRejectionServer(Http11Answer(statusLine));
        using var provider = ProviderTalkingTo(server, configure);
        using var capture = ActivityCapture.Of(LedgerActivitySourceNames.RestLedgerClient);
        var api = provider.GetRequiredService<IVersionServiceApi>();

        using var replay = replayable ? RawCallReplay.Allow() : null;
        await Assert.ThrowsAsync<TFailure>(() => api.GetLedgerApiVersion(TestContext.Current.CancellationToken));

        return capture.Activities.ToList();
    }

    private static IEnumerable<string?> ExportedTextOf(Activity span) =>
        span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}")
            .Concat(span.Events.SelectMany(e => e.Tags.Select(tag => $"{tag.Key}={tag.Value}")))
            .Append(span.DisplayName)
            .Append(span.StatusDescription);

    private static void AssertNoSpanCarriesTheMarker(IEnumerable<Activity> spans, string leakedText = SecretMarker) =>
        spans.SelectMany(ExportedTextOf).Should()
            .NotContain(text => text != null && text.Contains(leakedText, StringComparison.Ordinal));

    [Fact]
    public async Task A_reason_phrase_from_the_server_stays_off_the_span_status_by_default()
    {
        var spans = await SpansOfFailedVersionCallAsync<ApiException>($"HTTP/1.1 400 {SecretMarker}");

        var span = spans.Should().ContainSingle().Subject;
        span.Status.Should().Be(ActivityStatusCode.Error);
        span.StatusDescription.Should().Be("400");
    }

    [Fact]
    public async Task A_reason_phrase_from_the_server_appears_nowhere_on_the_span()
    {
        var spans = await SpansOfFailedVersionCallAsync<ApiException>($"HTTP/1.1 400 {SecretMarker}");

        AssertNoSpanCarriesTheMarker(spans);
    }

    [Fact]
    public async Task The_numeric_status_and_error_type_stay_on_the_span()
    {
        var spans = await SpansOfFailedVersionCallAsync<ApiException>($"HTTP/1.1 403 {SecretMarker}");

        var span = spans.Should().ContainSingle().Subject;
        span.GetTagItem(RestActivityHandler.HttpResponseStatusCode).Should().Be(403);
        span.GetTagItem(RestActivityHandler.ErrorType).Should().Be("403");
    }

    [Theory]
    [InlineData("HTTP/1.1 400 reason-phrase-secret-3f9a\rX", "reason-phrase-secret-3f9a")]
    [InlineData("HTTP/1.1 4x0 reason-phrase-secret-3f9a", "4x0")]
    public async Task A_status_line_the_transport_rejects_keeps_its_text_off_the_span(string statusLine, string leakedText)
    {
        var spans = await SpansOfFailedVersionCallAsync<ApiRequestException>(statusLine);

        AssertNoSpanCarriesTheMarker(spans, leakedText);
        spans.Should().ContainSingle().Subject.StatusDescription.Should().Be(nameof(HttpRequestException));
    }

    [Theory]
    [InlineData("HTTP/1.1 400 reason-phrase-secret-3f9a\rX", "reason-phrase-secret-3f9a")]
    [InlineData("HTTP/1.1 4x0 reason-phrase-secret-3f9a", "4x0")]
    public async Task A_status_line_the_transport_rejects_keeps_its_text_off_the_retry_spans(string statusLine, string leakedText)
    {
        var spans = await SpansOfFailedVersionCallAsync<ApiRequestException>(
            statusLine,
            options => options.Retry = new RetryOptions { Enabled = true, MaxRetryAttempts = 2, Delay = TimeSpan.Zero },
            replayable: true);

        AssertNoSpanCarriesTheMarker(spans, leakedText);
        spans.Should().Contain(span => span.OperationName == RestRetryHandler.RetryAttemptActivityName);
        spans.Where(span => span.OperationName == RestRetryHandler.RetryAttemptActivityName)
            .Should().OnlyContain(span => span.StatusDescription == nameof(HttpRequestException));
    }

    [Fact]
    public async Task An_admin_call_the_transport_fails_keeps_the_exception_text_off_the_span_by_default()
    {
        var transport = new RecordingHttpHandler()
            .WithTransportException(new HttpRequestException($"Received an invalid status line: '{SecretMarker}'."));
        using var factory = new StubHttpClientFactory(transport);
        var client = new RestAdminClient(
            factory,
            NullLogger<RestAdminClient>.Instance,
            Options.Create(new RestLedgerClientOptions { HttpAddress = "http://localhost:7575" }));
        using var capture = ActivityCapture.Of(LedgerActivitySourceNames.RestAdminClient);

        await Assert.ThrowsAsync<LedgerOperationException>(
            () => client.GrantUserRightsAsync("carol-user", [new UserRight.ParticipantAdmin()], TestContext.Current.CancellationToken));

        var span = capture.Activities.Should().ContainSingle().Subject;
        span.StatusDescription.Should().Be("NoResponse");
        AssertNoSpanCarriesTheMarker(capture.Activities);
    }
}
