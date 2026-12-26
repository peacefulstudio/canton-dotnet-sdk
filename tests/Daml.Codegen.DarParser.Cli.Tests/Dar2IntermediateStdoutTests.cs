// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Reflection;
using AwesomeAssertions;
using Daml.Codegen.Intermediate;
using Xunit;

namespace Daml.Codegen.DarParser.Cli.Tests;

/// <summary>
/// Runs <c>dar2intermediate --stdout</c> as a child process, the way <c>Daml.Codegen.CSharp.Cli --dar</c>
/// starts it, so the bytes on its real stdout are what the test reads.
/// </summary>
public sealed class Dar2IntermediateStdoutTests : IDisposable
{
    private const string FixtureSnapshotName = "splice-api-token-holding-v1";

    private readonly string _workspace = Path.Combine(Path.GetTempPath(), $"dar2intermediate-stdout-{Guid.NewGuid():N}");

    public Dar2IntermediateStdoutTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        if (Directory.Exists(_workspace)) Directory.Delete(_workspace, recursive: true);
    }

    private static string DarParserCliOutputDirectory =>
        typeof(Dar2IntermediateStdoutTests).Assembly
            .GetCustomAttributes(typeof(AssemblyMetadataAttribute), inherit: false)
            .Cast<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "DarParserCliOutputDirectory")
            .Value!;

    private static string FixtureDar =>
        Path.Combine(AppContext.BaseDirectory, "Snapshots", FixtureSnapshotName, $"{FixtureSnapshotName}.dar");

    [Fact]
    public async Task Dar2Intermediate_stdout_writes_the_same_bytes_as_o_and_every_log_line_to_stderr()
    {
        var file = Path.Combine(_workspace, "intermediate.binpb");
        (await RunDecoder("dar2intermediate", FixtureDar, "-o", file)).ExitCode.Should().Be(0);

        var result = await RunDecoder("dar2intermediate", FixtureDar, "--stdout", "-v", "3");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        result.StdOut.Should().Equal(await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken));
        IntermediateDar.Parser.ParseFrom(result.StdOut).Main.PackageName.Should().Be("splice-api-token-holding-v1");
        result.StdErr.Should().Contain("INFO: Reading DAR: splice-api-token-holding-v1.dar");
        result.StdErr.Should().Contain("DEBUG:   Dependencies:");
        Directory.EnumerateFileSystemEntries(_workspace).Should().Equal(file);
    }

    [Fact]
    public async Task Dar2Intermediate_stdout_together_with_o_is_refused()
    {
        var file = Path.Combine(_workspace, "intermediate.binpb");

        var result = await RunDecoder("dar2intermediate", FixtureDar, "--stdout", "-o", file);

        result.ExitCode.Should().NotBe(0);
        result.StdErr.Should().Contain("--stdout and -o are mutually exclusive");
        File.Exists(file).Should().BeFalse();
    }

    [Fact]
    public async Task Dar2Intermediate_without_o_or_stdout_is_refused()
    {
        var result = await RunDecoder("dar2intermediate", FixtureDar);

        result.ExitCode.Should().NotBe(0);
        result.StdErr.Should().Contain("Give -o <path> or --stdout");
    }

    private static async Task<(int ExitCode, byte[] StdOut, string StdErr)> RunDecoder(params string[] arguments)
    {
        var psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(Path.Combine(DarParserCliOutputDirectory, "Daml.Codegen.DarParser.Cli.dll"));
        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        using var process = Process.Start(psi)!;
        using var stdout = new MemoryStream();
        var cancellationToken = TestContext.Current.CancellationToken;
        var stdoutPump = process.StandardOutput.BaseStream.CopyToAsync(stdout, cancellationToken);
        var stderrPump = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        await stdoutPump;
        return (process.ExitCode, stdout.ToArray(), await stderrPump);
    }
}
