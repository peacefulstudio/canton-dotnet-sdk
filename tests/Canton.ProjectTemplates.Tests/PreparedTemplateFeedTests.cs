// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Xunit;

namespace Canton.ProjectTemplates.Tests;

public sealed class PreparedTemplateFeedTests : IDisposable
{
    private readonly string _feed = Path.Combine(Path.GetTempPath(), $"prepared-template-feed-tests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_feed))
        {
            Directory.Delete(_feed, recursive: true);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void DirectoryFrom_returns_null_when_no_feed_is_named(string? variableValue)
    {
        PreparedTemplateFeed.DirectoryFrom(variableValue).Should().BeNull();
    }

    [Fact]
    public void DirectoryFrom_returns_an_absolute_feed_directory_unchanged()
    {
        PreparedTemplateFeed.DirectoryFrom(_feed).Should().Be(_feed);
    }

    [Fact]
    public void DirectoryFrom_resolves_a_relative_feed_directory_against_the_working_directory()
    {
        PreparedTemplateFeed.DirectoryFrom("packed-feed")
            .Should().Be(Path.Combine(Directory.GetCurrentDirectory(), "packed-feed"));
    }

    [Fact]
    public void RequireComplete_accepts_a_feed_holding_every_package_at_the_version()
    {
        HoldPackages("Daml.Runtime.1.4.0.nupkg", "Canton.Ledger.Grpc.Client.1.4.0.nupkg");

        var verify = () => PreparedTemplateFeed.RequireComplete(_feed, ["Daml.Runtime", "Canton.Ledger.Grpc.Client"], "1.4.0");

        verify.Should().NotThrow();
    }

    [Fact]
    public void RequireComplete_names_every_package_the_feed_lacks_at_the_version()
    {
        HoldPackages(
            "Daml.Runtime.1.4.0.nupkg",
            "Canton.Ledger.Grpc.Client.1.3.9.nupkg",
            "Canton.ProjectTemplates.1.4.0-preview.nupkg");

        var verify = () => PreparedTemplateFeed.RequireComplete(
            _feed, ["Daml.Runtime", "Canton.Ledger.Grpc.Client", "Canton.ProjectTemplates"], "1.4.0");

        var failure = verify.Should().Throw<InvalidOperationException>().Which;
        failure.Message.Should().Contain("CANTON_PROJECT_TEMPLATES_PACKED_FEED")
            .And.Contain(_feed)
            .And.Contain("Canton.Ledger.Grpc.Client.1.4.0.nupkg")
            .And.Contain("Canton.ProjectTemplates.1.4.0.nupkg")
            .And.NotContain("Daml.Runtime.1.4.0.nupkg");
    }

    [Fact]
    public void RequireComplete_names_the_feed_directory_when_it_does_not_exist()
    {
        var verify = () => PreparedTemplateFeed.RequireComplete(_feed, ["Daml.Runtime"], "1.4.0");

        verify.Should().Throw<InvalidOperationException>()
            .WithMessage($"*CANTON_PROJECT_TEMPLATES_PACKED_FEED*{_feed}*does not exist*");
    }

    private void HoldPackages(params string[] fileNames)
    {
        Directory.CreateDirectory(_feed);
        foreach (var fileName in fileNames)
        {
            File.WriteAllBytes(Path.Combine(_feed, fileName), []);
        }
    }
}
