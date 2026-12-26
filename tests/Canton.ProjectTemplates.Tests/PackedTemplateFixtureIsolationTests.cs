// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Xunit;

namespace Canton.ProjectTemplates.Tests;

[Collection(PackedTemplateCollectionDefinition.Name)]
public sealed class PackedTemplateFixtureIsolationTests(PackedTemplateFixture fixture)
{
    [Fact]
    public void Packing_the_template_feed_publishes_the_codegen_tools_into_the_fixtures_own_artifacts_directory()
    {
        if (fixture.UnavailableReason is { } reason)
        {
            Assert.Skip(reason);
        }

        if (!fixture.PackedItsOwnFeed)
        {
            Assert.Skip("the feed was packed beforehand, outside the fixture's artifacts directory");
        }

        var publishedTools = Directory.GetFiles(Path.Combine(fixture.ArtifactsDirectory, "tools", "net10.0"), "*.Cli.dll")
            .Select(Path.GetFileName);

        publishedTools.Should().BeEquivalentTo("Daml.Codegen.CSharp.Cli.dll", "Daml.Codegen.DarParser.Cli.dll");
    }
}
