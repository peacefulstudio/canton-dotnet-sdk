// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Daml.Runtime.Streams;
using Xunit;

namespace Daml.Runtime.Tests;

public class UnclassifiedRawKindTests
{
    public static TheoryData<string> BlankDescriptors => new() { "", "   ", "\t", "\n" };

    [Theory]
    [MemberData(nameof(BlankDescriptors))]
    public void Validated_refuses_a_blank_raw_descriptor_for_Unknown(string blank)
    {
        var act = () => UnclassifiedRawKind.Validated(
            UnclassifiedKind.Unknown, blank, UnclassifiedRawKind.EventSubject, "kind", "rawKind");

        act.Should().Throw<ArgumentException>().WithParameterName("rawKind");
    }

    [Fact]
    public void Validated_refuses_an_undefined_Kind()
    {
        var act = () => UnclassifiedRawKind.Validated(
            (UnclassifiedKind)99, null, UnclassifiedRawKind.EventSubject, "kind", "rawKind");

        act.Should().Throw<ArgumentException>().WithParameterName("kind");
    }

    [Fact]
    public void Validated_returns_the_descriptor_for_Unknown()
    {
        UnclassifiedRawKind.Validated(UnclassifiedKind.Unknown, "EventCase.Foo", UnclassifiedRawKind.EventSubject, "kind", "rawKind")
            .Should().Be("EventCase.Foo");
    }

    [Fact]
    public void Validated_returns_null_for_an_enumerated_Kind_without_a_descriptor()
    {
        UnclassifiedRawKind.Validated(UnclassifiedKind.DecodeFailure, null, UnclassifiedRawKind.EventSubject, "kind", "rawKind")
            .Should().BeNull();
    }
}
