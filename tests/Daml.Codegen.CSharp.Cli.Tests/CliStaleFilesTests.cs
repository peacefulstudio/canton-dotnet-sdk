// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Google.Protobuf;
using Daml.Codegen.Intermediate;
using Xunit;

namespace Daml.Codegen.CSharp.Cli.Tests;

/// <summary>
/// Regenerating into an output directory from a DAR that dropped a type must not leave the
/// old binding behind, because the MSBuild adapters and the bundle compile and pack every
/// <c>.cs</c> file under that directory.
/// </summary>
[Collection("ConsoleRedirection")]
public class CliStaleFilesTests : IDisposable
{
    private const string FixtureSnapshotName = "splice-api-token-holding-v1";
    private const string DroppedTypeName = "Lock";
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), $"cli-stale-{Guid.NewGuid():N}");

    public CliStaleFilesTests()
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

    private string WriteIntermediateWithoutDroppedType()
    {
        var dar = IntermediateDar.Parser.ParseFrom(File.ReadAllBytes(FixtureIntermediate()));
        foreach (var module in dar.Main.Modules)
        {
            var dropped = module.DataTypes.Where(dt => dt.Name == DroppedTypeName).ToList();
            foreach (var dataType in dropped)
            {
                module.DataTypes.Remove(dataType);
            }
        }
        var path = Path.Combine(_workspace, "smaller.binpb");
        File.WriteAllBytes(path, dar.ToByteArray());
        return path;
    }

    [Fact]
    public async Task CliStaleFiles_regenerating_from_a_smaller_dar_removes_the_binding_of_the_dropped_type()
    {
        var output = Path.Combine(_workspace, "out");
        (await Program.Main(["--intermediate", FixtureIntermediate(), "-o", output])).Should().Be(0);
        var droppedFile = Directory.GetFiles(output, $"{DroppedTypeName}.cs", SearchOption.AllDirectories);
        droppedFile.Should().HaveCount(1, "the full fixture emits a binding for the type the smaller DAR drops");
        var keptFiles = Directory.GetFiles(output, "*.cs", SearchOption.AllDirectories).Length - 1;

        (await Program.Main(["--intermediate", WriteIntermediateWithoutDroppedType(), "-o", output])).Should().Be(0);

        File.Exists(droppedFile[0]).Should().BeFalse("the dropped type's binding must not survive regeneration");
        Directory.GetFiles(output, "*.cs", SearchOption.AllDirectories).Should().HaveCount(keptFiles);
    }

    [Fact]
    public async Task CliStaleFiles_a_run_for_another_package_exits_1_naming_both_packages_and_touches_nothing()
    {
        var output = Path.Combine(_workspace, "out");
        (await Program.Main(["--intermediate", FixtureIntermediate(), "-o", output])).Should().Be(0);
        var filesBefore = Directory.GetFiles(output, "*", SearchOption.AllDirectories).Order().ToList();
        var manifestBefore = File.ReadAllText(Path.Combine(output, ".codegen-manifest"));

        var (exit, stderr) = await RunCapturingStdErr(() => Program.Main(
            ["--intermediate", WriteIntermediateRenamedTo("another-package"), "-o", output]));

        exit.Should().Be(1);
        stderr.Should().Contain("already holds the generated output of package 'splice-api-token-holding-v1'");
        stderr.Should().Contain("this run generates package 'another-package'");
        stderr.Should().Contain("Give each DAR its own output directory.");
        stderr.Should().Contain("If this directory holds an earlier build of the same project, run 'dotnet clean' or delete the directory.");
        Directory.GetFiles(output, "*", SearchOption.AllDirectories).Order().Should().Equal(filesBefore);
        File.ReadAllText(Path.Combine(output, ".codegen-manifest")).Should().Be(manifestBefore);
    }

    [Fact]
    public async Task CliStaleFiles_regenerating_over_a_0_8_3_output_folder_replaces_the_package_id_registration_file()
    {
        var output = Path.Combine(_workspace, "out");
        const string holdingNamespaceFolder = "Splice/Api/Token/HoldingV1";
        const string oldRegistrationFile = holdingNamespaceFolder + "/PackageRegistration_718a0f77e505a8de22f188bd4c87fe74101274e9d4cb1bfac7d09aec7158d35b.cs";
        string[] version083Files =
        [
            holdingNamespaceFolder + "/HoldingView.cs",
            holdingNamespaceFolder + "/IHolding.cs",
            holdingNamespaceFolder + "/InstrumentId.cs",
            holdingNamespaceFolder + "/Lock.cs",
            oldRegistrationFile,
        ];
        foreach (var relativePath in version083Files)
        {
            var path = Path.Combine(output, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, "// written by 0.8.3", TestContext.Current.CancellationToken);
        }
        await File.WriteAllLinesAsync(
            Path.Combine(output, ".codegen-manifest"),
            ["# package: splice-api-token-holding-v1", .. version083Files],
            TestContext.Current.CancellationToken);

        (await Program.Main(["--intermediate", FixtureIntermediate(), "-o", output])).Should().Be(0);

        File.Exists(Path.Combine(output, oldRegistrationFile)).Should().BeFalse("the previous run's manifest lists the registration file named after the package id");
        File.ReadAllText(Path.Combine(output, holdingNamespaceFolder, "PackageRegistration.cs")).Should().Contain("internal static class PackageRegistration_718a0f77e505a8de22f188bd4c87fe74101274e9d4cb1bfac7d09aec7158d35b");
        Directory.GetFiles(output, "PackageRegistration*.cs", SearchOption.AllDirectories).Should().HaveCount(1);
    }

    private string WriteIntermediateRenamedTo(string packageName)
    {
        var dar = IntermediateDar.Parser.ParseFrom(File.ReadAllBytes(FixtureIntermediate()));
        dar.Main.PackageName = packageName;
        var path = Path.Combine(_workspace, "renamed.binpb");
        File.WriteAllBytes(path, dar.ToByteArray());
        return path;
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
