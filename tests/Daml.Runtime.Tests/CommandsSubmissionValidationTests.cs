// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Daml.Runtime.Commands;
using Daml.Runtime.Data;
using Xunit;

namespace Daml.Runtime.Tests;

public class CommandsSubmissionValidationTests
{
    private static CreateCommand Create() =>
        new(new Identifier("pkg", "Module", "Template"), DamlRecord.Create());

    [Fact]
    public void Constructor_rejects_an_empty_command_list()
    {
        var act = () => new CommandsSubmission([]);

        act.Should().Throw<ArgumentException>().WithParameterName("Commands");
    }

    [Fact]
    public void Multiple_rejects_no_commands()
    {
        var act = () => CommandsSubmission.Multiple();

        act.Should().Throw<ArgumentException>().WithParameterName("Commands");
    }

    [Fact]
    public void With_expression_rejects_an_empty_command_list()
    {
        var submission = CommandsSubmission.Single(Create());

        var act = () => submission with { Commands = [] };

        act.Should().Throw<ArgumentException>().WithParameterName("Commands");
    }

    [Fact]
    public void WithActAs_rejects_an_empty_party_list()
    {
        var submission = CommandsSubmission.Single(Create());

        var act = () => submission.WithActAs();

        act.Should().Throw<ArgumentException>().WithParameterName("ActAs");
    }

    [Fact]
    public void WithActAs_rejects_a_default_party()
    {
        var submission = CommandsSubmission.Single(Create());

        var act = () => submission.WithActAs(new Party("alice"), default);

        act.Should().Throw<ArgumentException>().WithParameterName("ActAs");
    }

    [Fact]
    public void WithReadAs_rejects_a_default_party()
    {
        var submission = CommandsSubmission.Single(Create());

        var act = () => submission.WithReadAs(default(Party));

        act.Should().Throw<ArgumentException>().WithParameterName("ReadAs");
    }

    [Fact]
    public void WithReadAs_accepts_an_empty_party_list()
    {
        var submission = CommandsSubmission.Single(Create()).WithReadAs();

        submission.ReadAs.Should().BeEmpty();
    }

    [Fact]
    public void Single_leaves_ActAs_absent_when_no_party_is_given()
    {
        CommandsSubmission.Single(Create()).ActAs.Should().BeNull();
    }
}
