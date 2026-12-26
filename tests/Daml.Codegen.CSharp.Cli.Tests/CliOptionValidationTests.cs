// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Xunit;

namespace Daml.Codegen.CSharp.Cli.Tests;

/// <summary>
/// A blank value for an option that feeds generated project metadata is rejected at the CLI
/// boundary even when every other argument is valid, so the failure is reported up front
/// instead of surfacing as a broken <c>.csproj</c> later.
/// </summary>
[Collection("ConsoleRedirection")]
public class CliOptionValidationTests : IDisposable
{
    private const string FixtureSnapshotName = "splice-api-token-holding-v1";
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), $"cli-validation-{Guid.NewGuid():N}");

    public CliOptionValidationTests()
    {
        Directory.CreateDirectory(_workspace);
    }

    public void Dispose()
    {
        Directory.Delete(_workspace, recursive: true);
        GC.SuppressFinalize(this);
    }

    private static string FixtureIntermediate() =>
        Path.Combine(AppContext.BaseDirectory, "Snapshots", FixtureSnapshotName, "intermediate.binpb");

    [Theory]
    [InlineData("--target-framework", "")]
    [InlineData("--target-framework", "   ")]
    [InlineData("--runtime-version", "")]
    [InlineData("--runtime-version", "   ")]
    [InlineData("--package-license", "")]
    [InlineData("--package-license", "   ")]
    [InlineData("--repository-url", "")]
    [InlineData("--repository-url", "   ")]
    public async Task CliOptionValidation_blank_value_is_rejected_when_the_other_arguments_are_valid(string option, string blankValue)
    {
        var exit = await Program.Main(
            ["--intermediate", FixtureIntermediate(), "-o", _workspace, option, blankValue]);

        exit.Should().NotBe(0, $"{option} must be a non-empty value, so a blank one fails before any file is generated");
        Directory.GetFiles(_workspace, "*.cs", SearchOption.AllDirectories).Should().BeEmpty(
            "validation fails before generation starts");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1Acme")]
    [InlineData("Acme Corp")]
    [InlineData("Acme.")]
    [InlineData(".Acme")]
    [InlineData("Acme..Ledger")]
    [InlineData("Acme.class")]
    [InlineData("Acme-Ledger")]
    [InlineData("Acme.@")]
    [InlineData("@class.Acme")]
    public async Task CliOptionValidation_namespace_that_is_not_a_dotted_csharp_identifier_is_rejected(string prefix)
    {
        var exit = await Program.Main(["--intermediate", FixtureIntermediate(), "-o", _workspace, "--namespace", prefix]);

        exit.Should().NotBe(0, "a namespace prefix that is not a dotted C# identifier would emit a namespace declaration that does not compile");
        Directory.GetFiles(_workspace, "*.cs", SearchOption.AllDirectories).Should().BeEmpty(
            "validation fails before generation starts");
    }

    [Theory]
    [InlineData("Acme.Ledger", "Acme/Ledger/Splice/Api/Token/HoldingV1/IHolding.cs")]
    [InlineData("_Acme", "_Acme/Splice/Api/Token/HoldingV1/IHolding.cs")]
    [InlineData("Société", "Société/Splice/Api/Token/HoldingV1/IHolding.cs")]
    public async Task CliOptionValidation_namespace_that_is_a_dotted_csharp_identifier_prefixes_the_main_package(string prefix, string interfacePath)
    {
        var exit = await Program.Main(
            ["--intermediate", FixtureIntermediate(), "-o", _workspace, "--namespace", prefix, "--root", @"^Splice\.Api\.Token\.HoldingV1:Holding$"]);

        exit.Should().Be(0);
        File.Exists(Path.Combine(_workspace, interfacePath)).Should().BeTrue(
            "the --namespace value prefixes each module namespace and the --root value filters, never the other way round");
    }

    [Theory]
    [InlineData("0.8.0")]
    [InlineData("0.8.3")]
    [InlineData("0.8.3-preview.1")]
    [InlineData("0.8")]
    [InlineData("0.9.0")]
    [InlineData("1.8.4")]
    public async Task CliOptionValidation_runtime_version_the_bindings_cannot_compile_against_is_rejected(string runtimeVersion)
    {
        var originalError = Console.Error;
        using var stderr = new StringWriter();
        Console.SetError(stderr);
        int exit;
        try
        {
            exit = await Program.Main(
                ["--intermediate", FixtureIntermediate(), "-o", _workspace, "--generate-project", "--runtime-version", runtimeVersion]);
        }
        finally
        {
            Console.SetError(originalError);
        }

        exit.Should().Be(1);
        stderr.ToString().Should().Contain($"--runtime-version '{runtimeVersion}'").And.Contain("0.8.4 or later in the 0.8 line");
        Directory.GetFileSystemEntries(_workspace).Should().BeEmpty("validation fails before anything is written");
    }

    [Theory]
    [InlineData("0.8.4")]
    [InlineData("0.8.4-preview.1")]
    [InlineData("0.8.9")]
    [InlineData("0.8.*")]
    public async Task CliOptionValidation_runtime_version_the_floor_does_not_exclude_is_written_to_the_project(string runtimeVersion)
    {
        var exit = await Program.Main(
            ["--intermediate", FixtureIntermediate(), "-o", _workspace, "--generate-project", "--runtime-version", runtimeVersion]);

        exit.Should().Be(0);
        var project = Directory.GetFiles(_workspace, "*.csproj").Should().ContainSingle().Which;
        (await File.ReadAllTextAsync(project, TestContext.Current.CancellationToken)).Should().Contain(
            $"<PackageReference Include=\"Daml.Runtime\" Version=\"{runtimeVersion}\"");
    }
}
