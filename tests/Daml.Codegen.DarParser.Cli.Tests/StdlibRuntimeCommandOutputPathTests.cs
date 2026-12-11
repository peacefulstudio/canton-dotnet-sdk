// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Xunit;

namespace Daml.Codegen.DarParser.Cli.Tests;

public class StdlibRuntimeCommandOutputPathTests
{
    private static readonly string OutputRoot = Path.Combine(Path.GetTempPath(), "stdlib-runtime-out");

    [Fact]
    public void OutputPathFor_places_a_plain_file_name_inside_the_output_root()
    {
        StdlibRuntimeCommand.OutputPathFor(OutputRoot, "Either.cs")
            .Should().Be(Path.Combine(OutputRoot, "Either.cs"));
    }

    [Theory]
    [InlineData("../escape.cs")]
    [InlineData("nested/../../escape.cs")]
    [InlineData("../stdlib-runtime-out-sibling/escape.cs")]
    public void OutputPathFor_rejects_a_relative_path_that_climbs_out_of_the_output_root(string relativePath)
    {
        var act = () => StdlibRuntimeCommand.OutputPathFor(OutputRoot, relativePath);

        act.Should().Throw<InvalidOperationException>().WithMessage($"*'{relativePath}'*");
    }

    [Fact]
    public void OutputPathFor_rejects_a_rooted_path()
    {
        var rooted = Path.Combine(Path.GetTempPath(), "elsewhere", "escape.cs");

        var act = () => StdlibRuntimeCommand.OutputPathFor(OutputRoot, rooted);

        act.Should().Throw<InvalidOperationException>();
    }
}
