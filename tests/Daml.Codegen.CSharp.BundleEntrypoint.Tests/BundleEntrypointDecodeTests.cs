// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using AwesomeAssertions;
using Daml.Codegen.Tests.Shared;
using Xunit;

namespace Daml.Codegen.CSharp.BundleEntrypoint.Tests;

/// <summary>
/// The <c>dpm codegen-cs</c> entrypoint over the real emitter and fake <c>java</c> executables:
/// the emitter starts Java and reads the proto from its stdout, so no intermediate file exists.
/// Each case runs the entrypoint of the platform the tests run on, so on Windows these are the
/// <c>dpm-codegen-cs.cmd</c> cases and only a Windows runner covers them.
/// </summary>
public sealed class BundleEntrypointDecodeTests
{
    [Fact]
    public async Task Two_runs_on_two_dars_sharing_temp_and_random_each_emit_their_own_package()
    {
        using var bundle = DecodingBundle.Create();
        bundle.PathJavaDirectory = Path.GetDirectoryName(bundle.InstallJava(Path.Combine(bundle.Root, "jdk", "bin")));
        bundle.Environment["RANDOM"] = "4242";
        var richTypesOut = Path.Combine(bundle.Root, "out-richtypes");
        var contractKeysOut = Path.Combine(bundle.Root, "out-contractkeys");

        var results = await Task.WhenAll(
            bundle.RunAsync(bundle.WriteDar("richtypes.binpb"), richTypesOut),
            bundle.RunAsync(bundle.WriteDar("contractkeys.binpb"), contractKeysOut));

        results.Should().AllSatisfy(result => result.ExitCode.Should().Be(0, because: result.StdErr));
        File.ReadLines(Path.Combine(richTypesOut, ".codegen-manifest")).First().Should().StartWith("# package: richtypes-h");
        File.ReadLines(Path.Combine(contractKeysOut, ".codegen-manifest")).First().Should().StartWith("# package: contractkeys-h");
    }

    [Fact]
    public async Task Tree_kill_after_the_proto_is_produced_leaves_the_temp_root_empty()
    {
        using var bundle = DecodingBundle.Create();
        bundle.PathJavaDirectory = Path.GetDirectoryName(bundle.InstallJava(Path.Combine(bundle.Root, "jdk", "bin")));
        var protoWritten = Path.Combine(bundle.Root, "proto-written");
        bundle.Environment["STUB_JAVA_HANG_MARKER"] = protoWritten;
        using var process = Process.Start(bundle.StartInfo(bundle.WriteDar("richtypes.binpb"), Path.Combine(bundle.Root, "out")))!;
        _ = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        _ = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);

        await WaitForFile(protoWritten, process);
        await ProcessTree.KillAndWaitForExitAsync(process, TestContext.Current.CancellationToken);

        bundle.TempRootEntriesOtherThanDotnetRuntimePipes().Should().BeEmpty();
    }

    [Fact]
    public async Task JavaHome_with_a_space_in_its_path_wins_over_a_failing_java_on_path()
    {
        using var bundle = DecodingBundle.Create();
        bundle.InstallJava(Path.Combine(bundle.Root, "jdk home", "bin"));
        bundle.JavaHome = Path.Combine(bundle.Root, "jdk home");
        bundle.PathJavaDirectory = Path.GetDirectoryName(bundle.InstallJava(Path.Combine(bundle.Root, "path-java"), exitCode: 1));
        var output = Path.Combine(bundle.Root, "out");

        var result = await bundle.RunAsync(bundle.WriteDar("richtypes.binpb"), output);

        result.ExitCode.Should().Be(0, because: result.StdErr);
        result.StdErr.Should().NotContain("JAVA_HOME");
        Directory.EnumerateFiles(output, "*.cs", SearchOption.AllDirectories).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Stale_JavaHome_falls_back_to_java_on_path_with_one_warning()
    {
        using var bundle = DecodingBundle.Create();
        var staleHome = Directory.CreateDirectory(Path.Combine(bundle.Root, "removed jdk")).FullName;
        bundle.JavaHome = staleHome;
        var pathJava = bundle.InstallJava(Path.Combine(bundle.Root, "path-java"));
        bundle.PathJavaDirectory = Path.GetDirectoryName(pathJava);
        var output = Path.Combine(bundle.Root, "out");

        var result = await bundle.RunAsync(bundle.WriteDar("richtypes.binpb"), output);

        result.ExitCode.Should().Be(0, because: result.StdErr);
        Lines(result.StdErr).Where(line => line.Contains("JAVA_HOME", StringComparison.Ordinal)).Should().ContainSingle()
            .Which.Should().Be(
                $"WARN: JAVA_HOME is '{staleHome}', which has no {Path.Combine("bin", DecodingBundle.JavaExecutableName)}; using '{pathJava}' from PATH instead.");
        Directory.EnumerateFiles(output, "*.cs", SearchOption.AllDirectories).Should().NotBeEmpty();
    }

    [Fact]
    public async Task No_java_anywhere_fails_with_one_error_naming_both_places_the_jdk_floor_and_the_jdk_free_mode()
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows() && File.Exists(Path.Combine(Environment.SystemDirectory, "java.exe")),
            "This Windows image installs java.exe into the system directory, which the entrypoint needs on PATH.");
        using var bundle = DecodingBundle.Create();
        var output = Path.Combine(bundle.Root, "out");

        var result = await bundle.RunAsync(bundle.WriteDar("richtypes.binpb"), output);

        result.ExitCode.Should().Be(1);
        Lines(result.StdErr).Where(line => line.StartsWith("ERROR:", StringComparison.Ordinal)).Should().ContainSingle()
            .Which.Should().Contain("JAVA_HOME is not set")
            .And.Contain($"PATH has no {DecodingBundle.JavaExecutableName}")
            .And.Contain("JDK 17 or later")
            .And.Contain("<DamlCodegenMode>Standalone</DamlCodegenMode>");
        (Directory.Exists(output) ? Directory.EnumerateFiles(output, "*.cs", SearchOption.AllDirectories) : []).Should().BeEmpty();
    }

    [Fact]
    public async Task JvmHelper_that_writes_a_complete_proto_and_exits_7_produces_no_csharp_and_exit_7()
    {
        using var bundle = DecodingBundle.Create();
        bundle.PathJavaDirectory = Path.GetDirectoryName(bundle.InstallJava(Path.Combine(bundle.Root, "jdk", "bin"), exitCode: 7));
        var output = Path.Combine(bundle.Root, "out");

        var result = await bundle.RunAsync(bundle.WriteDar("richtypes.binpb"), output);

        result.ExitCode.Should().Be(7, because: result.StdErr);
        result.StdErr.Should().Contain("the JVM helper exited with code 7; no C# was generated.");
        (Directory.Exists(output) ? Directory.EnumerateFiles(output, "*.cs", SearchOption.AllDirectories) : []).Should().BeEmpty();
    }

    [Fact]
    public async Task JvmHelper_failure_under_JavaHome_is_reported_and_not_retried_with_java_on_path()
    {
        using var bundle = DecodingBundle.Create();
        bundle.InstallJava(Path.Combine(bundle.Root, "jdk", "bin"), exitCode: 7);
        bundle.JavaHome = Path.Combine(bundle.Root, "jdk");
        bundle.PathJavaDirectory = Path.GetDirectoryName(bundle.InstallJava(Path.Combine(bundle.Root, "path-java")));
        var output = Path.Combine(bundle.Root, "out");

        var result = await bundle.RunAsync(bundle.WriteDar("richtypes.binpb"), output);

        result.ExitCode.Should().Be(7, because: result.StdErr);
        (Directory.Exists(output) ? Directory.EnumerateFiles(output, "*.cs", SearchOption.AllDirectories) : []).Should().BeEmpty();
    }

    [Fact]
    public async Task JvmHelper_logging_asked_for_through_JAVA_TOOL_OPTIONS_stays_off_the_proto_stream()
    {
        using var bundle = DecodingBundle.Create();
        bundle.PathJavaDirectory = Path.GetDirectoryName(bundle.InstallJava(Path.Combine(bundle.Root, "jdk", "bin")));
        bundle.Environment["JAVA_TOOL_OPTIONS"] = "-Xlog:gc -verbose:class";
        var output = Path.Combine(bundle.Root, "out");

        var result = await bundle.RunAsync(bundle.WriteDar("richtypes.binpb"), output);

        result.ExitCode.Should().Be(0, because: result.StdErr);
        Directory.EnumerateFiles(output, "*.cs", SearchOption.AllDirectories).Should().NotBeEmpty();
    }

    [Fact]
    public async Task JvmHelper_that_floods_stderr_before_the_proto_does_not_deadlock()
    {
        using var bundle = DecodingBundle.Create();
        bundle.PathJavaDirectory = Path.GetDirectoryName(bundle.InstallJava(Path.Combine(bundle.Root, "jdk", "bin")));
        bundle.Environment["STUB_JAVA_STDERR_BYTES"] = "1048576";
        var output = Path.Combine(bundle.Root, "out");

        var result = await bundle.RunAsync(bundle.WriteDar("richtypes.binpb"), output);

        result.ExitCode.Should().Be(0);
        result.StdErr.Length.Should().BeGreaterThanOrEqualTo(1048576);
        Directory.EnumerateFiles(output, "*.cs", SearchOption.AllDirectories).Should().NotBeEmpty();
    }

    private static string[] Lines(string text) => text.ReplaceLineEndings("\n").Split('\n');

    private static async Task WaitForFile(string path, Process process)
    {
        var deadline = DateTime.UtcNow + BashScriptRunner.DefaultTimeout;
        while (!File.Exists(path))
        {
            if (process.HasExited || DateTime.UtcNow > deadline)
            {
                throw new InvalidOperationException($"The fake java never wrote {path}; the entrypoint exited: {process.HasExited}.");
            }
            await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        }
    }
}
