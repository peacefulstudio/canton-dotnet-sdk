// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Daml.Codegen.CSharp.CodeGen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Daml.Codegen.CSharp.Cli.Tests;

public sealed class GeneratedOutputWriterTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), $"writer-{Guid.NewGuid():N}");
    private readonly DirectoryInfo _output;

    public GeneratedOutputWriterTests()
    {
        _output = Directory.CreateDirectory(Path.Combine(_workspace, "out"));
    }

    public void Dispose()
    {
        Directory.Delete(_workspace, recursive: true);
        GC.SuppressFinalize(this);
    }

    private Task Write(params GeneratedFile[] files) => WriteAs("richtypes", files);

    private Task WriteAs(string packageName, params GeneratedFile[] files) =>
        GeneratedOutputWriter.WriteAsync(files, packageName, _output, NullLogger.Instance, TestContext.Current.CancellationToken);

    private string InOutput(string relativePath) => Path.Combine(_output.FullName, relativePath);

    [Fact]
    public async Task GeneratedOutputWriter_records_every_written_file_in_the_manifest()
    {
        await Write(
            GeneratedFile.Text("Pkg/Mod/Payload.cs", "payload"),
            GeneratedFile.Text("Pkg.csproj", "<Project/>"));

        File.ReadAllLines(InOutput(".codegen-manifest")).Should().Equal("# package: richtypes", "# runtime: 0.8.4", "Pkg.csproj", "Pkg/Mod/Payload.cs");
    }

    [Fact]
    public async Task GeneratedOutputWriter_deletes_files_the_previous_run_wrote_and_this_run_did_not()
    {
        await Write(
            GeneratedFile.Text("Pkg/Kept.cs", "kept"),
            GeneratedFile.Text("Pkg/Removed.cs", "removed"));

        await Write(GeneratedFile.Text("Pkg/Kept.cs", "kept again"));

        File.Exists(InOutput("Pkg/Removed.cs")).Should().BeFalse();
        File.ReadAllText(InOutput("Pkg/Kept.cs")).Should().Be("kept again");
        File.ReadAllLines(InOutput(".codegen-manifest")).Should().Equal("# package: richtypes", "# runtime: 0.8.4", "Pkg/Kept.cs");
    }

    [Fact]
    public async Task GeneratedOutputWriter_removes_directories_left_empty_by_a_deleted_file()
    {
        await Write(
            GeneratedFile.Text("Pkg/Kept.cs", "kept"),
            GeneratedFile.Text("Pkg/Gone/Deep/Removed.cs", "removed"));

        await Write(GeneratedFile.Text("Pkg/Kept.cs", "kept"));

        Directory.Exists(InOutput("Pkg/Gone")).Should().BeFalse();
        Directory.Exists(InOutput("Pkg")).Should().BeTrue();
        _output.Exists.Should().BeTrue();
    }

    [Fact]
    public async Task GeneratedOutputWriter_keeps_files_it_never_wrote()
    {
        await File.WriteAllTextAsync(InOutput("HandWritten.cs"), "mine", TestContext.Current.CancellationToken);
        await Write(GeneratedFile.Text("Pkg/Old.cs", "old"));

        await Write(GeneratedFile.Text("Pkg/New.cs", "new"));

        File.ReadAllText(InOutput("HandWritten.cs")).Should().Be("mine");
        File.Exists(InOutput("Pkg/Old.cs")).Should().BeFalse();
    }

    [Fact]
    public async Task GeneratedOutputWriter_deletes_nothing_on_the_first_run_without_a_manifest()
    {
        await File.WriteAllTextAsync(InOutput("Legacy.cs"), "from an older emitter", TestContext.Current.CancellationToken);

        await Write(GeneratedFile.Text("Pkg/New.cs", "new"));

        File.Exists(InOutput("Legacy.cs")).Should().BeTrue();
    }

    [Theory]
    [InlineData("/Escaped.cs")]
    [InlineData("../Escaped.cs")]
    [InlineData("Pkg/../../Escaped.cs")]
    public async Task GeneratedOutputWriter_rejects_a_path_that_leaves_the_output_directory_before_writing_anything(string relativePath)
    {
        var act = () => Write(
            GeneratedFile.Text("Pkg/Fine.cs", "fine"),
            GeneratedFile.Text(relativePath, "escaped"));

        await act.Should().ThrowAsync<InvalidDataException>().WithMessage("*outside the output directory*");
        File.Exists(InOutput("Pkg/Fine.cs")).Should().BeFalse();
        File.Exists(Path.Combine(_workspace, "Escaped.cs")).Should().BeFalse();
        File.Exists("/Escaped.cs").Should().BeFalse();
    }

    [Fact]
    public async Task GeneratedOutputWriter_never_deletes_outside_the_output_directory_for_a_manifest_entry_that_climbs_out()
    {
        var victim = Path.Combine(_workspace, "Victim.cs");
        await File.WriteAllTextAsync(victim, "precious", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(InOutput(".codegen-manifest"), "../Victim.cs\n/etc/hosts\n", TestContext.Current.CancellationToken);

        await Write(GeneratedFile.Text("Pkg/New.cs", "new"));

        File.ReadAllText(victim).Should().Be("precious");
        File.ReadAllLines(InOutput(".codegen-manifest")).Should().Equal("# package: richtypes", "# runtime: 0.8.4", "Pkg/New.cs");
    }

    [Fact]
    public async Task GeneratedOutputWriter_never_deletes_through_a_directory_symlink_inside_the_output_directory()
    {
        var outside = Directory.CreateDirectory(Path.Combine(_workspace, "outside"));
        var victim = Path.Combine(outside.FullName, "Victim.cs");
        await File.WriteAllTextAsync(victim, "precious", TestContext.Current.CancellationToken);
        Directory.CreateSymbolicLink(InOutput("Pkg"), outside.FullName);
        await File.WriteAllTextAsync(InOutput(".codegen-manifest"), "Pkg/Victim.cs\n", TestContext.Current.CancellationToken);

        await Write(GeneratedFile.Text("Other/New.cs", "new"));

        File.ReadAllText(victim).Should().Be("precious");
    }

    [Fact]
    public async Task GeneratedOutputWriter_deletes_stale_files_when_the_output_path_has_a_trailing_separator_under_a_symlinked_ancestor()
    {
        var realParent = Directory.CreateDirectory(Path.Combine(_workspace, "real-parent"));
        var linkedParent = Path.Combine(_workspace, "linked-parent");
        Directory.CreateSymbolicLink(linkedParent, realParent.FullName);
        var output = new DirectoryInfo(Path.Combine(linkedParent, "Generated") + Path.DirectorySeparatorChar);
        Directory.CreateDirectory(output.FullName);

        await GeneratedOutputWriter.WriteAsync(
            [GeneratedFile.Text("Pkg/A.cs", "a"), GeneratedFile.Text("Pkg/B.cs", "b")],
            "richtypes", output, NullLogger.Instance, TestContext.Current.CancellationToken);
        await GeneratedOutputWriter.WriteAsync(
            [GeneratedFile.Text("Pkg/A.cs", "a")],
            "richtypes", output, NullLogger.Instance, TestContext.Current.CancellationToken);

        File.Exists(Path.Combine(output.FullName, "Pkg/B.cs")).Should().BeFalse();
        File.Exists(Path.Combine(output.FullName, "Pkg/A.cs")).Should().BeTrue();
    }

    [Fact]
    public async Task GeneratedOutputWriter_writes_binary_files_and_lists_them_in_the_manifest()
    {
        await Write(GeneratedFile.Binary("icon.png", [1, 2, 3]));

        File.ReadAllBytes(InOutput("icon.png")).Should().Equal(1, 2, 3);
        File.ReadAllLines(InOutput(".codegen-manifest")).Should().Equal("# package: richtypes", "# runtime: 0.8.4", "icon.png");
    }

    [Fact]
    public async Task GeneratedOutputWriter_refuses_a_run_for_another_package_and_deletes_and_writes_nothing()
    {
        await WriteAs("richtypes", GeneratedFile.Text("Richtypes/Payload.cs", "payload"));
        var manifestBefore = File.ReadAllText(InOutput(".codegen-manifest"));

        var act = () => WriteAs("contractkeys", GeneratedFile.Text("Contractkeys/Keyed.cs", "keyed"));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage(
            "The output directory '*' already holds the generated output of package 'richtypes', "
            + "and this run generates package 'contractkeys'. Generating a second package into it would delete the first one's files. "
            + "Give each DAR its own output directory. "
            + "If this directory holds an earlier build of the same project, run 'dotnet clean' or delete the directory.");
        File.ReadAllText(InOutput("Richtypes/Payload.cs")).Should().Be("payload");
        File.Exists(InOutput("Contractkeys/Keyed.cs")).Should().BeFalse();
        File.ReadAllText(InOutput(".codegen-manifest")).Should().Be(manifestBefore);
    }

    [Fact]
    public async Task GeneratedOutputWriter_regenerates_the_same_package_after_its_package_id_changed()
    {
        await WriteAs("richtypes", GeneratedFile.Text("Pkg/Old.cs", "old"));

        await WriteAs("richtypes", GeneratedFile.Text("Pkg/New.cs", "new"));

        File.Exists(InOutput("Pkg/Old.cs")).Should().BeFalse();
        File.ReadAllLines(InOutput(".codegen-manifest")).Should().Equal("# package: richtypes", "# runtime: 0.8.4", "Pkg/New.cs");
    }

    [Fact]
    public async Task GeneratedOutputWriter_cleans_up_a_legacy_manifest_without_an_owner_and_rewrites_it_with_the_owner()
    {
        await File.WriteAllTextAsync(InOutput("Pkg.cs"), "legacy", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(InOutput(".codegen-manifest"), "Pkg.cs\n", TestContext.Current.CancellationToken);

        await WriteAs("contractkeys", GeneratedFile.Text("Pkg/New.cs", "new"));

        File.Exists(InOutput("Pkg.cs")).Should().BeFalse();
        File.ReadAllLines(InOutput(".codegen-manifest")).Should().Equal("# package: contractkeys", "# runtime: 0.8.4", "Pkg/New.cs");
    }

    [Fact]
    public async Task GeneratedOutputWriter_never_treats_the_owner_line_as_a_file_to_delete()
    {
        await File.WriteAllTextAsync(InOutput("# package: richtypes"), "mine", TestContext.Current.CancellationToken);
        await Write(GeneratedFile.Text("Pkg/Old.cs", "old"));

        await Write(GeneratedFile.Text("Pkg/New.cs", "new"));

        File.ReadAllText(InOutput("# package: richtypes")).Should().Be("mine");
    }

    [Fact]
    public async Task GeneratedOutputWriter_states_the_runtime_floor_on_the_second_line_of_the_manifest()
    {
        await Write(GeneratedFile.Text("Pkg/Mod/Payload.cs", "payload"));

        File.ReadLines(InOutput(".codegen-manifest")).Take(2).Should().Equal("# package: richtypes", "# runtime: 0.8.4");
    }

    [Fact]
    public async Task GeneratedOutputWriter_never_treats_the_runtime_line_as_a_file_to_delete()
    {
        await File.WriteAllTextAsync(InOutput("# runtime: 0.8.4"), "mine", TestContext.Current.CancellationToken);
        await Write(GeneratedFile.Text("Pkg/Old.cs", "old"));

        await Write(GeneratedFile.Text("Pkg/New.cs", "new"));

        File.ReadAllText(InOutput("# runtime: 0.8.4")).Should().Be("mine");
    }

    [Fact]
    public async Task GeneratedOutputWriter_cancelled_mid_write_leaves_no_file_the_manifest_does_not_name()
    {
        await Write(GeneratedFile.Text("Pkg/Old.cs", "old"));
        using var cancellation = new CancellationTokenSource();
        var logger = new CancelAfterFirstGeneratedFileLogger(cancellation);

        var interrupted = () => GeneratedOutputWriter.WriteAsync(
            [
                GeneratedFile.Text("Pkg/First.cs", "first"),
                GeneratedFile.Text("Pkg/Second.cs", "second"),
                GeneratedFile.Text("Pkg/Third.cs", "third"),
            ],
            "richtypes", _output, logger, cancellation.Token);

        await interrupted.Should().ThrowAsync<OperationCanceledException>();
        File.Exists(InOutput("Pkg/First.cs")).Should().BeTrue();
        File.Exists(InOutput("Pkg/Second.cs")).Should().BeFalse();
        var manifest = File.ReadAllLines(InOutput(".codegen-manifest"));
        manifest.Should().Contain("Pkg/First.cs");

        await Write(GeneratedFile.Text("Pkg/Narrower.cs", "narrower"));

        Directory.GetFiles(InOutput("Pkg")).Select(Path.GetFileName).Should().Equal("Narrower.cs");
    }

    private sealed class CancelAfterFirstGeneratedFileLogger(CancellationTokenSource cancellation) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (eventId.Id == 2012)
            {
                cancellation.Cancel();
            }
        }
    }
}
