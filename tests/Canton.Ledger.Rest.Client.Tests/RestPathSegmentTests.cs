// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Xunit;

namespace Canton.Ledger.Rest.Client.Tests;

public sealed class RestPathSegmentTests
{
    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    public void Of_refuses_a_dot_segment_and_names_the_parameter(string identifier)
    {
        var act = () => RestPathSegment.Of(identifier, "userId");

        var thrown = act.Should().Throw<ArgumentException>().Which;
        thrown.ParamName.Should().Be("userId");
        thrown.Message.Should().Contain("cannot be addressed over the JSON Ledger API");
        thrown.Message.Should().Contain("gRPC");
    }

    [Theory]
    [InlineData("a.b", "a.b")]
    [InlineData("..a", "..a")]
    [InlineData("...", "...")]
    [InlineData("a..", "a..")]
    [InlineData("%2e%2e", "%252e%252e")]
    [InlineData("a/b", "a%2Fb")]
    [InlineData("a?b", "a%3Fb")]
    [InlineData("a#b", "a%23b")]
    [InlineData("a b", "a%20b")]
    [InlineData("é", "%C3%A9")]
    public void Of_returns_the_identifier_escaped_as_one_literal_segment(string identifier, string expected)
    {
        RestPathSegment.Of(identifier, "userId").Should().Be(expected);
    }

    [Theory]
    [InlineData(".", true)]
    [InlineData("..", true)]
    [InlineData("...", false)]
    [InlineData("a.b", false)]
    [InlineData("", false)]
    public void IsDotSegment_is_true_only_for_exactly_one_or_two_dots(string identifier, bool expected)
    {
        RestPathSegment.IsDotSegment(identifier).Should().Be(expected);
    }
}
