// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using System.Xml.Linq;
using AwesomeAssertions;
using Xunit;

namespace Daml.Codegen.CSharp.Tests;

/// <summary>
/// Guards the per-TargetFramework bands of <c>Microsoft.Extensions.*</c> and
/// <c>Microsoft.AspNetCore.*</c> in <c>Directory.Packages.props</c> and
/// <c>tests/Directory.Packages.props</c>: every package in one band must share one version, because
/// a band that Dependabot moved package by package restores with NU1109 on that framework while PR CI,
/// which only restores net11.0, stays green.
/// </summary>
public class FrameworkAlignedPackageBandTests
{
    private const string SplitNet10Band = """
        <Project>
          <ItemGroup Condition="'$(TargetFramework)' == 'net10.0'">
            <PackageVersion Include="Microsoft.Extensions.Options" Version="10.0.15" />
            <PackageVersion Include="Microsoft.Extensions.Logging" Version="10.0.16" />
          </ItemGroup>
          <ItemGroup Condition="'$(TargetFramework)' == 'net11.0'">
            <PackageVersion Include="Microsoft.Extensions.Options" Version="11.0.0" />
            <PackageVersion Include="Microsoft.Extensions.Logging" Version="11.0.0" />
          </ItemGroup>
        </Project>
        """;

    private const string RootNet10Band = """
        <Project>
          <ItemGroup Condition="'$(TargetFramework)' == 'net10.0'">
            <PackageVersion Include="Microsoft.Extensions.Options" Version="10.0.16" />
          </ItemGroup>
        </Project>
        """;

    private const string TestsNet10BandBehindRoot = """
        <Project>
          <ItemGroup Condition="'$(TargetFramework)' == 'net10.0'">
            <PackageVersion Include="Microsoft.AspNetCore.TestHost" Version="10.0.15" />
          </ItemGroup>
        </Project>
        """;

    private const string CoherentBandsWithUnbandedPackage = """
        <Project>
          <ItemGroup>
            <PackageVersion Include="Microsoft.Extensions.TimeProvider.Testing" Version="10.11.1" />
            <PackageVersion Include="Refit" Version="18.1.0" />
          </ItemGroup>
          <ItemGroup Condition="'$(TargetFramework)' == 'net10.0'">
            <PackageVersion Include="Microsoft.Extensions.Options" Version="10.0.16" />
            <PackageVersion Include="Microsoft.AspNetCore.OpenApi" Version="10.0.16" />
          </ItemGroup>
        </Project>
        """;

    [Fact]
    public void A_band_whose_packages_carry_two_versions_is_reported_with_both_versions()
    {
        var splitBands = FrameworkAlignedPackageBands.FindSplitBands(SplitNet10Band);

        splitBands.Should().Equal("net10.0: 10.0.15 (Microsoft.Extensions.Options), 10.0.16 (Microsoft.Extensions.Logging)");
    }

    [Fact]
    public void A_band_split_across_the_root_and_tests_props_files_is_reported()
    {
        var splitBands = FrameworkAlignedPackageBands.FindSplitBands(RootNet10Band, TestsNet10BandBehindRoot);

        splitBands.Should().Equal("net10.0: 10.0.16 (Microsoft.Extensions.Options), 10.0.15 (Microsoft.AspNetCore.TestHost)");
    }

    [Fact]
    public void Coherent_bands_and_packages_outside_any_band_are_not_reported()
    {
        FrameworkAlignedPackageBands.FindSplitBands(CoherentBandsWithUnbandedPackage).Should().BeEmpty();
    }

    [Fact]
    public void The_committed_props_files_declare_one_version_per_band()
    {
        var repoRoot = LocateRepoRoot();

        var splitBands = FrameworkAlignedPackageBands.FindSplitBands(
            File.ReadAllText(Path.Combine(repoRoot, "Directory.Packages.props")),
            File.ReadAllText(Path.Combine(repoRoot, "tests", "Directory.Packages.props")));

        splitBands.Should().BeEmpty("Dependabot must not move a band package by package; move each band by hand");
    }

    [Fact]
    public void The_committed_props_files_declare_the_net10_and_net11_bands()
    {
        var repoRoot = LocateRepoRoot();

        var bandNames = FrameworkAlignedPackageBands.BandNames(
            File.ReadAllText(Path.Combine(repoRoot, "Directory.Packages.props")),
            File.ReadAllText(Path.Combine(repoRoot, "tests", "Directory.Packages.props")));

        bandNames.Should().BeEquivalentTo("net10.0", "net11.0");
    }

    private static string LocateRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Daml.Codegen.CSharp.slnx"))
                && File.Exists(Path.Combine(current.FullName, "Directory.Packages.props")))
            {
                return current.FullName;
            }
            current = current.Parent;
        }
        throw new InvalidOperationException(
            $"Cannot locate repo root from {AppContext.BaseDirectory}. " +
            "Expected Daml.Codegen.CSharp.slnx alongside Directory.Packages.props.");
    }
}

internal static class FrameworkAlignedPackageBands
{
    private static readonly Regex TargetFrameworkCondition =
        new(@"'\$\(TargetFramework\)'\s*==\s*'(?<tfm>[^']+)'", RegexOptions.CultureInvariant);

    internal static IReadOnlyList<string> BandNames(params string[] propsXml) =>
        BandsOf(propsXml).Select(band => band.Key).ToList();

    internal static IReadOnlyList<string> FindSplitBands(params string[] propsXml) =>
        BandsOf(propsXml)
            .Select(band => (band.Key, Versions: band.ToList()))
            .Where(band => band.Versions.Select(package => package.Version).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(band => $"{band.Key}: " + string.Join(", ", band.Versions.Select(package => $"{package.Version} ({package.Id})")))
            .ToList();

    private static IEnumerable<IGrouping<string, (string Id, string Version)>> BandsOf(string[] propsXml) =>
        propsXml
            .SelectMany(xml => XDocument.Parse(xml).Descendants("ItemGroup"))
            .SelectMany(BandPackages)
            .GroupBy(package => package.Tfm, package => (package.Id, package.Version), StringComparer.Ordinal);

    private static IEnumerable<(string Tfm, string Id, string Version)> BandPackages(XElement itemGroup)
    {
        var match = TargetFrameworkCondition.Match((string?)itemGroup.Attribute("Condition") ?? string.Empty);
        if (!match.Success)
        {
            yield break;
        }
        foreach (var package in itemGroup.Elements("PackageVersion"))
        {
            var id = (string?)package.Attribute("Include") ?? string.Empty;
            if (id.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
                || id.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal))
            {
                yield return (match.Groups["tfm"].Value, id, (string?)package.Attribute("Version") ?? string.Empty);
            }
        }
    }
}
