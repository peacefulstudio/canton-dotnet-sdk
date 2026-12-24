// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Xunit;

namespace Daml.Codegen.CSharp.Cli.Tests;

/// <summary>
/// The input options of the emitter CLI: exactly one of <c>--dar</c> and <c>--intermediate</c>,
/// and the error <c>--dar</c> gives when no decoder ships beside the emitter.
/// </summary>
[Collection("ConsoleRedirection")]
public class CliDarInputTests : IDisposable
{
    private const string FixtureSnapshotName = "splice-api-token-holding-v1";
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), $"cli-dar-input-{Guid.NewGuid():N}");

    public CliDarInputTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        if (Directory.Exists(_workspace)) Directory.Delete(_workspace, recursive: true);
        GC.SuppressFinalize(this);
    }

    private static string FixtureIntermediate =>
        Path.Combine(AppContext.BaseDirectory, "Snapshots", FixtureSnapshotName, "intermediate.binpb");

    private string WriteDar()
    {
        var dar = Path.Combine(_workspace, "input.dar");
        File.WriteAllText(dar, "not read");
        return dar;
    }

    [Fact]
    public async Task Main_refuses_dar_together_with_intermediate()
    {
        var output = Path.Combine(_workspace, "out");

        var (exit, stderr) = await RunCapturingStdErr(() => Program.Main(
            ["--dar", WriteDar(), "--intermediate", FixtureIntermediate, "-o", output]));

        exit.Should().NotBe(0);
        stderr.Should().Contain("--dar and --intermediate are mutually exclusive");
        Directory.Exists(output).Should().BeFalse();
    }

    [Fact]
    public async Task Main_refuses_a_run_with_neither_dar_nor_intermediate()
    {
        var output = Path.Combine(_workspace, "out");

        var (exit, stderr) = await RunCapturingStdErr(() => Program.Main(["-o", output]));

        exit.Should().NotBe(0);
        stderr.Should().Contain("Give --dar <file.dar> or --intermediate <file.binpb>");
        Directory.Exists(output).Should().BeFalse();
    }

    [Fact]
    public async Task Main_refuses_jvm_helper_without_dar()
    {
        var (exit, stderr) = await RunCapturingStdErr(() => Program.Main(
            ["--intermediate", FixtureIntermediate, "--jvm-helper", FixtureIntermediate, "-o", _workspace]));

        exit.Should().NotBe(0);
        stderr.Should().Contain("--jvm-helper needs --dar");
    }

    [Fact]
    public async Task RunCodegen_dar_without_a_decoder_beside_the_emitter_names_dpm_codegen_cs_and_the_msbuild_package()
    {
        var emitterDirectory = Directory.CreateDirectory(Path.Combine(_workspace, "bundle-bin")).FullName;
        var output = new DirectoryInfo(Path.Combine(_workspace, "out"));
        var args = new CodegenArgs(
            IntermediateFile: null,
            output,
            NamespacePrefix: null,
            Verbosity: 1,
            RootFilter: null,
            EnableNullable: true,
            GenerateProjectFile: false,
            IncludeDependencies: false,
            TargetFramework: "net10.0",
            RuntimePackageVersion: null,
            EmitterCounter: 0,
            ReleaseCountersFile: null,
            CodegenVersion: null,
            PackageLicenseExpression: "Apache-2.0",
            VersionSuffix: null,
            RepositoryUrl: null,
            DarFile: new FileInfo(WriteDar()),
            EmitterDirectory: emitterDirectory);

        var (exit, stderr) = await RunCapturingStdErr(() => Program.RunCodegen(args, TestContext.Current.CancellationToken));

        exit.Should().Be(1);
        stderr.Should().Contain(Path.Combine(emitterDirectory, "Daml.Codegen.DarParser.Cli.dll"));
        stderr.Should().Contain("dpm codegen-cs");
        stderr.Should().Contain("Daml.Codegen.CSharp.MSBuild");
        Directory.GetFiles(output.FullName, "*.cs", SearchOption.AllDirectories).Should().BeEmpty();
    }

    private static async Task<(int Exit, string StdErr)> RunCapturingStdErr(Func<Task<int>> run)
    {
        var originalError = Console.Error;
        using var capture = new StringWriter();
        Console.SetError(capture);
        try
        {
            var exit = await run();
            return (exit, capture.ToString());
        }
        finally
        {
            Console.SetError(originalError);
        }
    }
}
