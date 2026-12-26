// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Wire;
using Com.Daml.Ledger.Api.V2;
using Com.Daml.Ledger.Api.V2.Admin;
using Daml.Ledger.Abstractions;
using Daml.Runtime.Outcomes;
using Grpc.Core;
using NSubstitute;
using Xunit;

namespace Canton.Ledger.Grpc.Client.Tests;

public sealed partial class AdminClientTests
{
    public static TheoryData<string> PaginatedListings() => ["ListKnownParties", "ListUsers", "ListVettedPackages"];

    private const int HundredByteToken = 98;

    private static string TokenOfLength(int length, int index) =>
        index.ToString("D" + length, System.Globalization.CultureInfo.InvariantCulture);

    private sealed class PagingParticipant
    {
        public int Requests { get; set; }
    }

    private (Func<Task> Call, PagingParticipant Participant) ParticipantPaging(
        string listing, Func<int, string> nextPageTokenOfPage)
    {
        var participant = new PagingParticipant();
        string NextToken() => nextPageTokenOfPage(++participant.Requests);

        switch (listing)
        {
            case "ListKnownParties":
                _partyService
                    .ListKnownPartiesAsync(
                        Arg.Any<ListKnownPartiesRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
                    .Returns(_ => UnaryResponse(new ListKnownPartiesResponse { NextPageToken = NextToken() }));
                return (() => CreateClient().ListKnownPartiesAsync(TestContext.Current.CancellationToken), participant);
            case "ListUsers":
                _userService
                    .ListUsersAsync(
                        Arg.Any<ListUsersRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
                    .Returns(_ => UnaryResponse(new ListUsersResponse { NextPageToken = NextToken() }));
                return (() => CreateClient().ListUsersAsync(TestContext.Current.CancellationToken), participant);
            case "ListVettedPackages":
                _packageService
                    .ListVettedPackagesAsync(
                        Arg.Any<ListVettedPackagesRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
                    .Returns(_ => UnaryResponse(new ListVettedPackagesResponse { NextPageToken = NextToken() }));
                return (() => CreateClient().ListVettedPackagesAsync(cancellationToken: TestContext.Current.CancellationToken), participant);
            default:
                throw new ArgumentOutOfRangeException(nameof(listing), listing, "Unknown listing.");
        }
    }

    [Fact]
    public void A_page_carrying_only_a_98_character_page_token_serializes_to_100_bytes()
    {
        new ListUsersResponse { NextPageToken = TokenOfLength(HundredByteToken, 1) }.CalculateSize().Should().Be(100);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_listing_of_a_participant_that_never_stops_paging_ends_at_the_budget(string listing)
    {
        _options.MaxMessageSize = 1_000;
        var (call, participant) = ParticipantPaging(listing, page => TokenOfLength(HundredByteToken, page));

        var thrown = (await call.Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.Status.Should().BeOfType<TransportStatus.UndecodableBody>();
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException.Should().BeOfType<ResponseTooLargeException>();
        thrown.Message.Should().Be(
            $"The pages of {listing} are larger together than the configured MaxMessageSize of 1000 bytes.");
        participant.Requests.Should().Be(11);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_listing_whose_pages_sum_to_exactly_the_budget_succeeds(string listing)
    {
        _options.MaxMessageSize = 200;
        var (call, participant) = ParticipantPaging(
            listing, page => page <= 2 ? TokenOfLength(HundredByteToken, page) : string.Empty);

        await call.Should().NotThrowAsync();

        participant.Requests.Should().Be(3);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_listing_whose_pages_sum_one_byte_over_the_budget_fails_without_requesting_another_page(string listing)
    {
        _options.MaxMessageSize = 199;
        var (call, participant) = ParticipantPaging(
            listing, page => page <= 2 ? TokenOfLength(HundredByteToken, page) : string.Empty);

        var thrown = (await call.Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.InnerException.Should().BeOfType<ResponseTooLargeException>();
        participant.Requests.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_single_page_with_one_very_large_page_token_counts_against_the_budget(string listing)
    {
        _options.MaxMessageSize = 1_002;
        var (call, participant) = ParticipantPaging(
            listing, page => page == 1 ? TokenOfLength(1_000, page) : string.Empty);

        var thrown = (await call.Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.InnerException.Should().BeOfType<ResponseTooLargeException>();
        participant.Requests.Should().Be(1);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_single_page_with_one_very_large_page_token_that_fits_the_budget_succeeds(string listing)
    {
        _options.MaxMessageSize = 1_003;
        var (call, participant) = ParticipantPaging(
            listing, page => page == 1 ? TokenOfLength(1_000, page) : string.Empty);

        await call.Should().NotThrowAsync();

        participant.Requests.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_listing_of_a_participant_repeating_a_page_token_fails_as_an_undecodable_body(string listing)
    {
        var (call, participant) = ParticipantPaging(listing, _ => "stuck");

        var thrown = (await call.Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.Status.Should().BeOfType<TransportStatus.UndecodableBody>();
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException.Should().BeOfType<MalformedResponseException>();
        thrown.Message.Should().Be(
            $"Malformed response from ledger: {listing} pagination is not progressing: the server returned a page "
            + "token of 5 characters that was already used earlier in this call.");
        participant.Requests.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(PaginatedListings))]
    public async Task A_listing_still_unfinished_after_10000_pages_fails_as_an_undecodable_body(string listing)
    {
        var (call, participant) = ParticipantPaging(listing, page => $"t{page}");

        var thrown = (await call.Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.Status.Should().BeOfType<TransportStatus.UndecodableBody>();
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException.Should().BeOfType<MalformedResponseException>();
        thrown.Message.Should().Be(
            $"Malformed response from ledger: {listing} pagination did not complete after 10000 pages; "
            + "aborting instead of following an unbounded page-token stream.");
        participant.Requests.Should().Be(10_000);
    }
}
