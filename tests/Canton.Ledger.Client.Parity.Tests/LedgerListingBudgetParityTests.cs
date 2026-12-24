// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Grpc.Client;
using Canton.Ledger.Kernel.Wire;
using Canton.Ledger.Rest.Client;
using Com.Daml.Ledger.Api.V2;
using Com.Daml.Ledger.Api.V2.Admin;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Outcomes;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using RestClientRegistration = Canton.Ledger.Rest.Client.ServiceCollectionExtensions;

namespace Canton.Ledger.Client.Parity.Tests;

/// <summary>
/// The three ways a paginated administrative listing can fail inside its loop, pinned on both
/// transports through the production <see cref="IAdminClient"/> resolved from a container, against
/// a participant that never stops paging.
/// </summary>
public sealed class LedgerListingBudgetParityTests
{
    private const string Grpc = "gRPC";
    private const string Rest = "REST";
    private const string ParticipantAddress = "http://127.0.0.1:1";
    private const int ExceedsTheBudgetAfterThreePages = 250;
    private const int AmpleBudget = 100_000_000;
    private const int NinetyCharacterToken = 90;

    public enum Failure
    {
        BudgetExceeded,
        PageTokenRepeated,
        PageCapReached,
    }

    public static TheoryData<string, string, Failure> Rows()
    {
        TheoryData<string, string, Failure> rows = [];
        foreach (var transport in new[] { Grpc, Rest })
        {
            foreach (var listing in new[] { "ListKnownParties", "ListUsers", "ListVettedPackages" })
            {
                foreach (var failure in System.Enum.GetValues<Failure>())
                {
                    rows.Add(transport, listing, failure);
                }
            }
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task A_listing_fails_inside_the_ledger_failure_contract_on_every_transport(
        string transport, string listing, Failure failure)
    {
        var pages = PagesOf(failure);
        using var provider = ProviderFor(transport, listing, pages, BudgetOf(failure));
        var admin = provider.GetRequiredService<IAdminClient>();

        var thrown = (await ((Func<Task>)(() => ListAsync(admin, listing))).Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.Status.Should().BeOfType<TransportStatus.UndecodableBody>();
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException.Should().BeOfType(InnerExceptionOf(failure));
        thrown.Message.Should().NotContain("never-quote-this-token");
    }

    private static int BudgetOf(Failure failure) =>
        failure == Failure.PageCapReached ? AmpleBudget : ExceedsTheBudgetAfterThreePages;

    private static Type InnerExceptionOf(Failure failure) =>
        failure == Failure.BudgetExceeded ? typeof(ResponseTooLargeException) : typeof(MalformedResponseException);

    private static Func<int, string> PagesOf(Failure failure) => failure switch
    {
        Failure.BudgetExceeded => page => page.ToString("D" + NinetyCharacterToken, System.Globalization.CultureInfo.InvariantCulture),
        Failure.PageTokenRepeated => _ => "never-quote-this-token",
        Failure.PageCapReached => page => $"t{page}",
        _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, "Unknown failure."),
    };

    private static Task ListAsync(IAdminClient admin, string listing) => listing switch
    {
        "ListKnownParties" => admin.ListKnownPartiesAsync(TestContext.Current.CancellationToken),
        "ListUsers" => admin.ListUsersAsync(TestContext.Current.CancellationToken),
        "ListVettedPackages" => admin.ListVettedPackagesAsync(cancellationToken: TestContext.Current.CancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(listing), listing, "Unknown listing."),
    };

    private static ServiceProvider ProviderFor(string transport, string listing, Func<int, string> tokenOfPage, int budget)
    {
        var services = new ServiceCollection();
        switch (transport)
        {
            case Grpc:
                services.AddAdminClient(options =>
                {
                    options.GrpcAddress = ParticipantAddress;
                    options.MaxMessageSize = budget;
                    options.ConfigureChannel = channel =>
                        channel.HttpHandler = new NeverEndingListing(listing, tokenOfPage, GrpcPage);
                });
                break;
            case Rest:
                services.AddRestLedgerClient(options =>
                {
                    options.HttpAddress = ParticipantAddress;
                    options.MaxResponseBodyBytes = budget;
                });
                services.AddHttpClient(RestClientRegistration.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => new NeverEndingListing(listing, tokenOfPage, RestPage));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(transport), transport, "Unknown transport.");
        }

        return services.BuildServiceProvider();
    }

    private static HttpResponseMessage GrpcPage(string listing, string nextPageToken)
    {
        IMessage page = listing switch
        {
            "ListKnownParties" => new ListKnownPartiesResponse { NextPageToken = nextPageToken },
            "ListUsers" => new ListUsersResponse { NextPageToken = nextPageToken },
            "ListVettedPackages" => new ListVettedPackagesResponse { NextPageToken = nextPageToken },
            _ => throw new ArgumentOutOfRangeException(nameof(listing), listing, "Unknown listing."),
        };
        var message = page.ToByteArray();
        var frame = new byte[5 + message.Length];
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(1, 4), (uint)message.Length);
        message.CopyTo(frame, 5);

        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Version = HttpVersion.Version20,
            Content = new ByteArrayContent(frame),
        };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");
        response.TrailingHeaders.TryAddWithoutValidation("grpc-status", "0");
        return response;
    }

    private static HttpResponseMessage RestPage(string listing, string nextPageToken)
    {
        var itemsKey = listing switch
        {
            "ListKnownParties" => "partyDetails",
            "ListUsers" => "users",
            "ListVettedPackages" => "vettedPackages",
            _ => throw new ArgumentOutOfRangeException(nameof(listing), listing, "Unknown listing."),
        };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"{{itemsKey}}":[],"nextPageToken":"{{nextPageToken}}"}""", Encoding.UTF8, "application/json"),
        };
    }

    private sealed class NeverEndingListing(
        string listing, Func<int, string> tokenOfPage, Func<string, string, HttpResponseMessage> page) : HttpMessageHandler
    {
        private int _requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = page(listing, tokenOfPage(Interlocked.Increment(ref _requests)));
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }
}
