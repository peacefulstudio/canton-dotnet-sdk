// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Daml.Runtime.Outcomes;
using Xunit;

namespace Daml.Runtime.Tests;

public class ExerciseOutcomeMessageValidationTests
{
    private static ExerciseOutcome<int>.DamlError NotFound() =>
        new(DamlErrorCategory.ContentionOnSharedResources, "CONTRACT_NOT_FOUND", "contract not found", new Dictionary<string, string>());

    private static ExerciseOutcome<int>.InfraError Unreachable() =>
        new(new TransportStatus.NoResponse(), "connection refused");

    private static ExerciseOutcome<int>.CommittedUndecodable Undecodable() =>
        new("update-1", "could not decode result");

    [Fact]
    public void DamlError_rejects_a_null_message_at_the_producer()
    {
        var act = () => new ExerciseOutcome<int>.DamlError(
            DamlErrorCategory.ContentionOnSharedResources, "CONTRACT_NOT_FOUND", null!, new Dictionary<string, string>());

        act.Should().Throw<ArgumentNullException>().WithParameterName("Message");
    }

    [Fact]
    public void DamlError_rejects_a_null_message_supplied_by_a_with_expression()
    {
        var outcome = NotFound();

        var act = () => outcome with { Message = null! };

        act.Should().Throw<ArgumentNullException>().WithParameterName("Message");
    }

    [Fact]
    public void DamlError_keeps_an_empty_message()
    {
        (NotFound() with { Message = "" }).Message.Should().BeEmpty();
    }

    [Fact]
    public void InfraError_rejects_a_null_message_at_the_producer()
    {
        var act = () => new ExerciseOutcome<int>.InfraError(new TransportStatus.NoResponse(), null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("Message");
    }

    [Fact]
    public void InfraError_rejects_a_null_message_supplied_by_a_with_expression()
    {
        var outcome = Unreachable();

        var act = () => outcome with { Message = null! };

        act.Should().Throw<ArgumentNullException>().WithParameterName("Message");
    }

    [Fact]
    public void InfraError_keeps_an_empty_message()
    {
        (Unreachable() with { Message = "" }).Message.Should().BeEmpty();
    }

    [Fact]
    public void CommittedUndecodable_rejects_a_null_message_at_the_producer()
    {
        var act = () => new ExerciseOutcome<int>.CommittedUndecodable("update-1", null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("Message");
    }

    [Fact]
    public void CommittedUndecodable_rejects_a_null_message_supplied_by_a_with_expression()
    {
        var outcome = Undecodable();

        var act = () => outcome with { Message = null! };

        act.Should().Throw<ArgumentNullException>().WithParameterName("Message");
    }
}
