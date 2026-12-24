// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using AwesomeAssertions;
using Daml.Codegen.Tests.Shared;
using Xunit;

namespace Daml.Codegen.CSharp.Cli.Tests;

/// <summary>
/// The JDK-free one-command route, <c>Daml.Codegen.CSharp.Cli --dar</c>, run as a process from a
/// folder holding the emitter and the decoder side by side, with neither <c>java</c> nor
/// <c>dotnet</c> on PATH.
/// </summary>
public sealed class CliDarRouteTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    [Fact]
    public async Task Dar_writes_the_same_csharp_as_the_two_command_route_and_no_binpb_anywhere()
    {
        using var reference = AssembledTools.Create();
        var referenceProto = Path.Combine(reference.Root, "richtypes.binpb");
        var referenceOut = Path.Combine(reference.Root, "out");
        (await reference.RunAsync("Daml.Codegen.DarParser.Cli.dll", "dar2intermediate", Fixture("richtypes.dar"), "-o", referenceProto))
            .ExitCode.Should().Be(0);
        (await reference.RunEmitterAsync("--intermediate", referenceProto, "-o", referenceOut, "-n", "Acme.Contracts"))
            .ExitCode.Should().Be(0);
        using var tools = AssembledTools.Create();
        var output = Path.Combine(tools.Root, "out");

        var result = await tools.RunEmitterAsync("--dar", Fixture("richtypes.dar"), "-o", output, "-n", "Acme.Contracts");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        GeneratedTree(output).Should().BeEquivalentTo(GeneratedTree(referenceOut));
        GeneratedTree(output).Keys.Should().Contain(path => path.EndsWith(".cs", StringComparison.Ordinal));
        Directory.EnumerateFiles(tools.Root, "*.binpb", SearchOption.AllDirectories).Should().BeEmpty();
        Directory.EnumerateFileSystemEntries(tools.TempRoot).Should().BeEmpty();
    }

    [Fact]
    public async Task Dar_at_verbosity_2_writes_the_same_csharp_as_at_the_default_verbosity()
    {
        using var tools = AssembledTools.Create();
        var quiet = Path.Combine(tools.Root, "quiet");
        var verbose = Path.Combine(tools.Root, "verbose");
        (await tools.RunEmitterAsync("--dar", Fixture("richtypes.dar"), "-o", quiet)).ExitCode.Should().Be(0);

        var result = await tools.RunEmitterAsync("--dar", Fixture("richtypes.dar"), "-o", verbose, "-v", "2");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        result.StdErr.Should().Contain("INFO: Reading DAR: richtypes.dar");
        GeneratedTree(verbose).Should().BeEquivalentTo(GeneratedTree(quiet));
    }

    [Fact]
    public async Task Dar_on_a_malformed_dar_exits_non_zero_shows_the_decoder_message_and_writes_no_csharp()
    {
        using var tools = AssembledTools.Create();
        var dar = Path.Combine(tools.Root, "broken.dar");
        await File.WriteAllBytesAsync(dar, [0x50, 0x4B, 0x03, 0x04, 0x00, 0x01, 0x02], TestContext.Current.CancellationToken);
        var output = Path.Combine(tools.Root, "out");

        var result = await tools.RunEmitterAsync("--dar", dar, "-o", output);

        result.ExitCode.Should().NotBe(0);
        result.StdErr.Should().Contain("ERROR: dar2intermediate failed:");
        result.StdErr.Should().Contain("dar2intermediate exited with code 1; no C# was generated.");
        (Directory.Exists(output) ? Directory.EnumerateFiles(output, "*.cs", SearchOption.AllDirectories) : [])
            .Should().BeEmpty();
    }

    [Fact]
    public async Task Dar_killed_as_a_tree_while_decoding_leaves_no_intermediate_file()
    {
        using var tools = AssembledTools.Create();
        var output = Path.Combine(tools.Root, "out");
        using var process = Process.Start(tools.StartInfo(
            "Daml.Codegen.CSharp.Cli.dll", ["--dar", Fixture("splice-wallet-0.1.25.dar"), "-o", output, "-v", "2"]))!;
        _ = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);

        await WaitForLineContaining(process.StandardError, "INFO: Reading DAR: splice-wallet-0.1.25.dar");
        await ProcessTree.KillAndWaitForExitAsync(process, TestContext.Current.CancellationToken);

        Directory.EnumerateFiles(tools.Root, "*.binpb", SearchOption.AllDirectories).Should().BeEmpty();
        tools.TempRootEntriesOtherThanDotnetRuntimePipes().Should().BeEmpty();
    }

    private static async Task WaitForLineContaining(StreamReader reader, string marker)
    {
        while (await reader.ReadLineAsync(TestContext.Current.CancellationToken) is { } line)
        {
            if (line.Contains(marker, StringComparison.Ordinal))
            {
                return;
            }
        }
        throw new InvalidOperationException($"The process ended before writing '{marker}'.");
    }

    private static Dictionary<string, string> GeneratedTree(string directory) =>
        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .ToDictionary(
                file => Path.GetRelativePath(directory, file).Replace('\\', '/'),
                File.ReadAllText);
}
