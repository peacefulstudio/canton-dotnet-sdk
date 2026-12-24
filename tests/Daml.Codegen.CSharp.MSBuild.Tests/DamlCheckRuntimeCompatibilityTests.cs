// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using AwesomeAssertions;
using Daml.Codegen.MSBuild.TestSupport;
using Xunit;

namespace Daml.Codegen.CSharp.MSBuild.Tests;

/// <summary>
/// Pins the single message a consumer gets when the resolved <c>Daml.Runtime</c> or
/// <c>Daml.Ledger.Abstractions</c> is older than the floor the bindings' <c>.codegen-manifest</c>
/// states: one <c>DAML0010</c> before compilation, in place of the pile of C# errors the
/// compiler would report.
/// </summary>
[Collection("MSBuild")]
public sealed partial class DamlCheckRuntimeCompatibilityTests : IDisposable
{
    private const string ExpectedMessage =
        "DAML0010: These bindings require Daml.Runtime and Daml.Ledger.Abstractions 0.8.4 or later in the 0.8 line. Resolved 0.7.1.";

    private readonly MsBuildIntegrationFixture _fx;
    private readonly string _projectDir = Path.Combine(Path.GetTempPath(), $"msbuild-runtime-check-{Guid.NewGuid():N}");

    public DamlCheckRuntimeCompatibilityTests(MsBuildIntegrationFixture fx)
    {
        _fx = fx;
        Directory.CreateDirectory(_projectDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_projectDir, recursive: true); }
        catch (IOException ex) { Console.Error.WriteLine($"[MSBuild test cleanup] Could not delete temp dir {_projectDir}: {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { Console.Error.WriteLine($"[MSBuild test cleanup] Could not delete temp dir {_projectDir}: {ex.Message}"); }
    }

    private string GeneratedDir => Path.Combine(_projectDir, "obj", "DamlGenerated") + Path.DirectorySeparatorChar;

    private static string PackageReferences(string version) =>
        $"""
            <PackageReference Include="Daml.Runtime" Version="[{version}]" />
            <PackageReference Include="Daml.Ledger.Abstractions" Version="[{version}]" />
        """;

    private string ProjectReferences() =>
        $"""
            <ProjectReference Include="{Path.Combine(_fx.RepoRoot, "src", "Daml.Runtime", "Daml.Runtime.csproj")}" />
            <ProjectReference Include="{Path.Combine(_fx.RepoRoot, "src", "Daml.Ledger.Abstractions", "Daml.Ledger.Abstractions.csproj")}" />
        """;

    private const string DropGeneratedSourcesFromCompilation =
        """
          <Target Name="ShipGeneratedSourcesWithoutCompilingThem" AfterTargets="DamlIncludeGeneratedFiles">
            <ItemGroup>
              <Compile Remove="$(DamlGeneratedDir)**/*.cs" />
            </ItemGroup>
          </Target>
        """;

    private void WriteConsumer(string references, string extraTargets = "") =>
        File.WriteAllText(Path.Combine(_projectDir, "TestConsumer.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <Import Project="{_fx.PropsFile}" />
              <PropertyGroup>
                <TargetFramework>{TestTargetFramework.Moniker}</TargetFramework>
                <OutputType>Library</OutputType>
                <Nullable>enable</Nullable>
                <DamlGeneratedDir>{GeneratedDir}</DamlGeneratedDir>
                <DamlCodegenMode>Standalone</DamlCodegenMode>
                <DamlIncludeDependencies>true</DamlIncludeDependencies>
                <NoWarn>$(NoWarn);NU1603;NU1608</NoWarn>
              </PropertyGroup>
              <ItemGroup>
                <DamlArchive Include="{_fx.FixtureDar}" />
            {references}
              </ItemGroup>
            {extraTargets}
              <Import Project="{_fx.TargetsFile}" />
            </Project>
            """);

    private (int ExitCode, string Output) Build()
    {
        var (exit, stdout, stderr) = MsBuildProcessRunner.RunDotnetBuild(_projectDir, "-clp:NoSummary --verbosity minimal");
        return (exit, stdout + stderr);
    }

    private static IReadOnlyList<string> DistinctErrorLines(string output, string code) =>
        output.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Contains($"error {code}", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    [GeneratedRegex(@"error CS\d{4}")]
    private static partial Regex CSharpError();

    [Fact]
    public void DamlCheckRuntimeCompatibility_runtime_0_7_1_fails_with_one_DAML0010_and_no_csharp_error()
    {
        WriteConsumer(PackageReferences("0.7.1"));

        var (exit, output) = Build();

        exit.Should().NotBe(0, output);
        DistinctErrorLines(output, "DAML0010").Should().ContainSingle(output)
            .Which.Should().Contain("error " + ExpectedMessage);
        CSharpError().IsMatch(output).Should().BeFalse($"the check runs before compilation and stops the build, so no C# error may follow it.\n{output}");
    }

    private static string ResolvedAs(string nugetPackageVersion) =>
        $"""
          <Target Name="ResolveTheRuntimeAs" AfterTargets="ResolveAssemblyReferences" BeforeTargets="DamlCheckRuntimeCompatibility">
            <ItemGroup>
              <ReferencePath Update="@(ReferencePath)" Condition="'%(Filename)' == 'Daml.Runtime' or '%(Filename)' == 'Daml.Ledger.Abstractions'" NuGetPackageVersion="{nugetPackageVersion}" />
            </ItemGroup>
          </Target>
        """;

    private void GenerateWithFloor(string floor)
    {
        var (exit, stdout, stderr) = MsBuildProcessRunner.RunDotnetBuild(_projectDir, "--target DamlGenerateBindings --verbosity minimal");
        exit.Should().Be(0, stdout + stderr);
        var manifest = Path.Combine(GeneratedDir, ".codegen-manifest");
        File.WriteAllLines(manifest, File.ReadAllLines(manifest)
            .Select(line => line.StartsWith("# runtime: ", StringComparison.Ordinal) ? $"# runtime: {floor}" : line));
    }

    [Fact]
    public void DamlCheckRuntimeCompatibility_a_prerelease_of_the_floor_builds_with_no_message()
    {
        WriteConsumer(PackageReferences("0.8.0"), ResolvedAs("0.8.4-preview.1") + DropGeneratedSourcesFromCompilation);
        GenerateWithFloor("0.8.4");

        var (exit, output) = Build();

        exit.Should().Be(0, $"our own previews of the floor release must pass, though NuGet sorts 0.8.4-preview.1 below 0.8.4.\n{output}");
        output.Should().NotContain("DAML0010");
    }

    [Fact]
    public void DamlCheckRuntimeCompatibility_a_prerelease_of_a_patch_below_the_floor_fails_with_one_DAML0010()
    {
        WriteConsumer(PackageReferences("0.8.0"), ResolvedAs("0.8.3-preview.1"));
        GenerateWithFloor("0.8.4");

        var (exit, output) = Build();

        exit.Should().NotBe(0, output);
        DistinctErrorLines(output, "DAML0010").Should().ContainSingle(output).Which.Should().Contain(
            "error DAML0010: These bindings require Daml.Runtime and Daml.Ledger.Abstractions 0.8.4 or later in the 0.8 line. Resolved 0.8.3-preview.1.");
        CSharpError().IsMatch(output).Should().BeFalse(output);
    }

    private string UnbuiltProjectReferences()
    {
        foreach (var name in new[] { "Daml.Runtime", "Daml.Ledger.Abstractions" })
        {
            var directory = Directory.CreateDirectory(Path.Combine(_projectDir, "unbuilt", name)).FullName;
            File.WriteAllText(Path.Combine(directory, $"{name}.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>{TestTargetFramework.Moniker}</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);
        }
        return $"""
                <ProjectReference Include="{Path.Combine(_projectDir, "unbuilt", "Daml.Runtime", "Daml.Runtime.csproj")}" />
                <ProjectReference Include="{Path.Combine(_projectDir, "unbuilt", "Daml.Ledger.Abstractions", "Daml.Ledger.Abstractions.csproj")}" />
            """;
    }

    private const string RuntimeResolvedToAnUnreadableFile =
        """
          <Target Name="ResolveTheRuntimeToAnUnreadableFile" AfterTargets="ResolveAssemblyReferences" BeforeTargets="DamlCheckRuntimeCompatibility">
            <ItemGroup>
              <ReferencePath Remove="@(ReferencePath)" Condition="'%(Filename)' == 'Daml.Runtime'" />
              <ReferencePath Include="$(MSBuildProjectDirectory)/unbuilt/Daml.Runtime.dll" />
            </ItemGroup>
          </Target>
        """;

    [Fact]
    public void DamlCheckRuntimeCompatibility_a_design_time_build_over_unbuilt_runtime_project_references_reaches_the_compile_step()
    {
        WriteConsumer(UnbuiltProjectReferences());
        var (generateExit, generateStdout, generateStderr) = MsBuildProcessRunner.RunDotnetBuild(
            _projectDir, "--target DamlGenerateBindings --verbosity minimal");
        generateExit.Should().Be(0, generateStdout + generateStderr);

        var (exit, stdout, stderr) = MsBuildProcessRunner.RunDotnet(
            "msbuild \"-t:ResolveAssemblyReferences;Compile\" -p:DesignTimeBuild=true -p:BuildProjectReferences=false "
            + "-p:SkipCompilerExecution=true -p:ProvideCommandLineArgs=true -getItem:CscCommandLineArgs",
            _projectDir);

        exit.Should().Be(0, $"an IDE's design-time build needs the compiler command line even before the runtime projects are built.\n{stdout}{stderr}");
        (stdout + stderr).Should().NotContain("DAML0010");
        stdout.Should().Contain("CscCommandLineArgs", "the design-time build must reach CoreCompile and hand back its command line");
    }

    [Fact]
    public void DamlCheckRuntimeCompatibility_an_unreadable_reference_beside_runtime_0_7_1_fails_with_one_DAML0010_naming_0_7_1_only()
    {
        WriteConsumer(PackageReferences("0.7.1"), RuntimeResolvedToAnUnreadableFile);

        var (exit, output) = Build();

        exit.Should().NotBe(0, output);
        DistinctErrorLines(output, "DAML0010").Should().ContainSingle(output).Which.Should().Contain("error " + ExpectedMessage);
        CSharpError().IsMatch(output).Should().BeFalse(output);
    }

    [Fact]
    public void DamlCheckRuntimeCompatibility_runtime_0_8_3_below_the_0_8_4_floor_fails_with_one_DAML0010()
    {
        WriteConsumer(PackageReferences("0.8.3"));

        var (exit, output) = Build();

        exit.Should().NotBe(0, output);
        DistinctErrorLines(output, "DAML0010").Should().ContainSingle(output).Which.Should().Contain(
            "error DAML0010: These bindings require Daml.Runtime and Daml.Ledger.Abstractions 0.8.4 or later in the 0.8 line. Resolved 0.8.3.");
        CSharpError().IsMatch(output).Should().BeFalse(output);
    }

    [Fact]
    public void DamlCheckRuntimeCompatibility_current_runtime_through_project_references_builds_with_no_message()
    {
        WriteConsumer(ProjectReferences());

        var (exit, output) = Build();

        exit.Should().Be(0, output);
        output.Should().NotContain("DAML0010");
    }

    [Fact]
    public void DamlCheckRuntimeCompatibility_a_project_that_only_generates_without_a_runtime_reference_builds()
    {
        WriteConsumer(references: string.Empty, extraTargets: DropGeneratedSourcesFromCompilation);

        var (exit, output) = Build();

        exit.Should().Be(0, output);
        output.Should().NotContain("DAML0010");
        Directory.GetFiles(GeneratedDir, "*.cs", SearchOption.AllDirectories).Should().NotBeEmpty();
    }

    [Fact]
    public void DamlCheckRuntimeCompatibility_stays_silent_for_a_manifest_without_a_runtime_line()
    {
        WriteConsumer(PackageReferences("0.7.1"));
        var (generateExit, generateStdout, generateStderr) = MsBuildProcessRunner.RunDotnetBuild(
            _projectDir, "--target DamlGenerateBindings --verbosity minimal");
        generateExit.Should().Be(0, generateStdout + generateStderr);
        var manifest = Path.Combine(GeneratedDir, ".codegen-manifest");
        File.WriteAllLines(manifest, File.ReadAllLines(manifest).Where(line => !line.StartsWith("# runtime: ", StringComparison.Ordinal)));

        var (exit, output) = Build();

        exit.Should().NotBe(0, "bindings stamped by no floor fall through to the compiler, which rejects them on 0.7.1");
        output.Should().NotContain("DAML0010");
        CSharpError().IsMatch(output).Should().BeTrue(output);
    }
}
