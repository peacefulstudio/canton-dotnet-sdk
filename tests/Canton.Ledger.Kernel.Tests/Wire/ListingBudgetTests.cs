// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Wire;
using Xunit;

namespace Canton.Ledger.Kernel.Tests.Wire;

public class ListingBudgetTests
{
    private static ListingBudget BudgetOf(long bytes) => new("ListUsers", "MaxMessageSize", bytes);

    [Fact]
    public void Receive_accepts_pages_that_sum_to_exactly_the_budget()
    {
        var budget = BudgetOf(100);

        budget.Receive(60, "page-2");
        var act = () => budget.Receive(40, string.Empty);

        act.Should().NotThrow();
    }

    [Fact]
    public void Receive_rejects_the_page_that_takes_the_sum_one_byte_over_the_budget()
    {
        var budget = BudgetOf(100);
        budget.Receive(60, "page-2");

        var act = () => budget.Receive(41, "page-3");

        act.Should().Throw<ResponseTooLargeException>().WithMessage(
            "The pages of ListUsers are larger together than the configured MaxMessageSize of 100 bytes.");
    }

    [Fact]
    public void Receive_rejects_a_single_page_over_the_budget()
    {
        var act = () => BudgetOf(100).Receive(101, string.Empty);

        act.Should().Throw<ResponseTooLargeException>();
    }

    [Fact]
    public void Receive_rejects_a_token_it_has_already_seen_without_quoting_the_token()
    {
        var budget = BudgetOf(1_000);
        budget.Receive(10, "secret-token");

        var act = () => budget.Receive(10, "secret-token");

        var thrown = act.Should().Throw<MalformedResponseException>().Which;
        thrown.Message.Should().Be(
            "Malformed response from ledger: ListUsers pagination is not progressing: the server returned a "
            + "page token of 12 characters that was already used earlier in this call.");
    }

    [Fact]
    public void Receive_accepts_two_different_tokens()
    {
        var budget = BudgetOf(1_000);
        budget.Receive(10, "token-a");

        var act = () => budget.Receive(10, "token-b");

        act.Should().NotThrow();
    }

    [Fact]
    public void Receive_accepts_the_10000th_page_when_it_carries_no_token()
    {
        var budget = BudgetOf(1_000_000);
        for (var page = 1; page < 10_000; page++)
        {
            budget.Receive(1, $"token-{page}");
        }

        var act = () => budget.Receive(1, string.Empty);

        act.Should().NotThrow();
    }

    [Fact]
    public void Receive_rejects_a_10000th_page_that_still_names_a_next_page()
    {
        var budget = BudgetOf(1_000_000);
        for (var page = 1; page < 10_000; page++)
        {
            budget.Receive(1, $"token-{page}");
        }

        var act = () => budget.Receive(1, "token-10000");

        act.Should().Throw<MalformedResponseException>().WithMessage(
            "Malformed response from ledger: ListUsers pagination did not complete after 10000 pages; "
            + "aborting instead of following an unbounded page-token stream.");
    }

    [Fact]
    public void Receive_reports_the_budget_before_a_repeated_token_when_both_apply()
    {
        var budget = BudgetOf(100);
        budget.Receive(60, "page-2");

        var act = () => budget.Receive(41, "page-2");

        act.Should().Throw<ResponseTooLargeException>();
    }
}
