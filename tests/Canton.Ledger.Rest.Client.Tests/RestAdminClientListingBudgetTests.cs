// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Wire;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Outcomes;
using Microsoft.Extensions.Options;
using Xunit;

namespace Canton.Ledger.Rest.Client.Tests;

public sealed class RestAdminClientListingBudgetTests : IDisposable
{
    private readonly List<StubHttpClientFactory> _factories = [];

    public void Dispose()
    {
        foreach (var factory in _factories)
        {
            factory.Dispose();
        }
    }

    public static TheoryData<string> PaginatedListings() => ["ListKnownParties", "ListUsers", "ListVettedPackages"];

    private static string ItemsKey(string listing) => listing switch
    {
        "ListKnownParties" => "partyDetails",
        "ListUsers" => "users",
        "ListVettedPackages" => "vettedPackages",
        _ => throw new ArgumentOutOfRangeException(nameof(listing), listing, "Unknown listing."),
    };

    private static string PageBody(string listing, string nextPageToken, int totalBytes)
    {
        var compact = $$"""{"{{ItemsKey(listing)}}":[],"nextPageToken":"{{nextPageToken}}"}""";
        return compact.PadRight(totalBytes);
    }

    private static string TokenOfLength(int length, int index) =>
        index.ToString("D" + length, System.Globalization.CultureInfo.InvariantCulture);

    private RestAdminClient ClientOver(HttpMessageHandler handler, long maxResponseBodyBytes)
    {
        var factory = new StubHttpClientFactory(handler);
        _factories.Add(factory);
        return new RestAdminClient(
            factory,
            logger: null,
            Options.Create(new RestLedgerClientOptions
            {
                HttpAddress = "http://localhost:7575",
                MaxResponseBodyBytes = maxResponseBodyBytes,
            }));
    }

    private static Task ListAsync(RestAdminClient client, string listing) => listing switch
    {
        "ListKnownParties" => client.ListKnownPartiesAsync(TestContext.Current.CancellationToken),
        "ListUsers" => client.ListUsersAsync(TestContext.Current.CancellationToken),
        "ListVettedPackages" => client.ListVettedPackagesAsync(cancellationToken: TestContext.Current.CancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(listing), listing, "Unknown listing."),
    };

    [Fact]
    public void A_page_body_padded_to_100_bytes_is_100_bytes_long()
    {
        Encoding.UTF8.GetByteCount(PageBody("ListUsers", TokenOfLength(10, 1), totalBytes: 100)).Should().Be(100);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_listing_of_a_participant_that_never_stops_paging_ends_at_the_budget(string listing)
    {
        var participant = new PagingParticipant(request => PageBody(listing, TokenOfLength(10, request), totalBytes: 100));
        var client = ClientOver(participant, maxResponseBodyBytes: 1_000);

        var thrown = (await ((Func<Task>)(() => ListAsync(client, listing))).Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.Status.Should().BeOfType<TransportStatus.UndecodableBody>();
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException.Should().BeOfType<ResponseTooLargeException>();
        thrown.InnerException!.Message.Should().Be(
            $"The pages of {listing} are larger together than the configured MaxResponseBodyBytes of 1000 bytes.");
        participant.Requests.Should().Be(11);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_listing_whose_page_bodies_sum_to_exactly_the_budget_succeeds(string listing)
    {
        var participant = new PagingParticipant(
            request => PageBody(listing, request <= 2 ? TokenOfLength(10, request) : string.Empty, totalBytes: 100));
        var client = ClientOver(participant, maxResponseBodyBytes: 300);

        await ((Func<Task>)(() => ListAsync(client, listing))).Should().NotThrowAsync();

        participant.Requests.Should().Be(3);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_listing_whose_page_bodies_sum_one_byte_over_the_budget_fails_without_requesting_another_page(string listing)
    {
        var participant = new PagingParticipant(
            request => PageBody(listing, request <= 2 ? TokenOfLength(10, request) : string.Empty, totalBytes: 100));
        var client = ClientOver(participant, maxResponseBodyBytes: 299);

        var thrown = (await ((Func<Task>)(() => ListAsync(client, listing))).Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.Status.Should().BeOfType<TransportStatus.UndecodableBody>();
        thrown.InnerException.Should().BeOfType<ResponseTooLargeException>();
        participant.Requests.Should().Be(3);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_single_page_with_one_very_large_page_token_counts_against_the_budget(string listing)
    {
        var participant = new PagingParticipant(
            request => PageBody(
                listing,
                request == 1 ? TokenOfLength(1_000, request) : string.Empty,
                totalBytes: request == 1 ? 1_100 : 100));
        var client = ClientOver(participant, maxResponseBodyBytes: 1_199);

        var thrown = (await ((Func<Task>)(() => ListAsync(client, listing))).Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.InnerException.Should().BeOfType<ResponseTooLargeException>();
        participant.Requests.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_single_page_with_one_very_large_page_token_that_fits_the_budget_succeeds(string listing)
    {
        var participant = new PagingParticipant(
            request => PageBody(
                listing,
                request == 1 ? TokenOfLength(1_000, request) : string.Empty,
                totalBytes: request == 1 ? 1_100 : 100));
        var client = ClientOver(participant, maxResponseBodyBytes: 1_200);

        await ((Func<Task>)(() => ListAsync(client, listing))).Should().NotThrowAsync();

        participant.Requests.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_single_page_over_MaxResponseBodyBytes_still_fails_as_a_response_over_the_cap(string listing)
    {
        var participant = new PagingParticipant(request => PageBody(listing, string.Empty, totalBytes: 101));
        var client = ClientOver(participant, maxResponseBodyBytes: 100);

        var thrown = (await ((Func<Task>)(() => ListAsync(client, listing))).Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.Status.Should().BeOfType<TransportStatus.UndecodableBody>();
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException!.Message.Should().Be(
            "The response body is larger than the configured MaxResponseBodyBytes of 100 bytes.");
        participant.Requests.Should().Be(1);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_listing_of_a_participant_repeating_a_page_token_fails_as_an_undecodable_body(string listing)
    {
        var participant = new PagingParticipant(_ => PageBody(listing, "stuck", totalBytes: 0));
        var client = ClientOver(participant, maxResponseBodyBytes: 1_000_000);

        var thrown = (await ((Func<Task>)(() => ListAsync(client, listing))).Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.Status.Should().BeOfType<TransportStatus.UndecodableBody>();
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException.Should().BeOfType<MalformedResponseException>();
        thrown.InnerException!.Message.Should().Be(
            $"Malformed response from ledger: {listing} pagination is not progressing: the server returned a page "
            + "token of 5 characters that was already used earlier in this call.");
        thrown.Message.Should().NotContain("stuck");
        participant.Requests.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_listing_still_unfinished_after_10000_pages_fails_as_an_undecodable_body(string listing)
    {
        var participant = new PagingParticipant(request => PageBody(listing, $"t{request}", totalBytes: 0));
        var client = ClientOver(participant, maxResponseBodyBytes: 100_000_000);

        var thrown = (await ((Func<Task>)(() => ListAsync(client, listing))).Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.Status.Should().BeOfType<TransportStatus.UndecodableBody>();
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException.Should().BeOfType<MalformedResponseException>();
        thrown.InnerException!.Message.Should().Be(
            $"Malformed response from ledger: {listing} pagination did not complete after 10000 pages; "
            + "aborting instead of following an unbounded page-token stream.");
        participant.Requests.Should().Be(10_000);
    }

    private sealed class PagingParticipant(Func<int, string> bodyOfRequest) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(bodyOfRequest(Requests), Encoding.UTF8, "application/json"),
                RequestMessage = request,
            });
        }
    }
}
