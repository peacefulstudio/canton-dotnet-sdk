// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Grpc.Client;
using Canton.Ledger.Rest.Client;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Outcomes;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using RestClientRegistration = Canton.Ledger.Rest.Client.ServiceCollectionExtensions;

namespace Canton.Ledger.Client.Parity.Tests;

public sealed class LedgerOversizedAnswerParityTests
{
    private const string ParticipantAddress = "http://127.0.0.1:1";

    [Theory]
    [InlineData("gRPC")]
    [InlineData("REST")]
    public async Task A_read_answered_over_the_cap_fails_the_same_way_on_every_transport(string transport)
    {
        using var provider = ProviderWithACapOf1024Bytes(transport);
        var reader = provider.GetRequiredService<ILedgerReader>();

        var act = () => reader.GetLedgerEndAsync(cancellationToken: TestContext.Current.CancellationToken);

        var thrown = (await act.Should().ThrowAsync<LedgerOperationException>()).Which;
        thrown.Status.Should().Be(new TransportStatus.UndecodableBody());
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException.Should().BeOfType<ResponseTooLargeException>();
    }

    private static ServiceProvider ProviderWithACapOf1024Bytes(string transport)
    {
        var services = new ServiceCollection();
        switch (transport)
        {
            case "gRPC":
                services.AddLedgerClient(options =>
                {
                    options.GrpcAddress = ParticipantAddress;
                    options.MaxMessageSize = 1024;
                    options.ConfigureChannel = channel => channel.HttpHandler = new AnsweringWith(GrpcMessageOf2048Bytes);
                });
                break;
            case "REST":
                services.AddRestLedgerClient(options =>
                {
                    options.HttpAddress = ParticipantAddress;
                    options.MaxResponseBodyBytes = 1024;
                });
                services.AddHttpClient(RestClientRegistration.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => new AnsweringWith(JsonBodyOf2048Bytes));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(transport), transport, "Unknown transport.");
        }

        return services.BuildServiceProvider();
    }

    private static HttpResponseMessage GrpcMessageOf2048Bytes()
    {
        var frame = new byte[5 + 2048];
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(1, 4), 2048);
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Version = HttpVersion.Version20,
            Content = new ByteArrayContent(frame),
        };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");
        response.TrailingHeaders.TryAddWithoutValidation("grpc-status", "0");
        return response;
    }

    private static HttpResponseMessage JsonBodyOf2048Bytes() =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "{\"offset\":1,\"padding\":\"" + new string('x', 2048 - 25) + "\"}", Encoding.UTF8, "application/json"),
        };

    private sealed class AnsweringWith(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = answer();
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }
}
