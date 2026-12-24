// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Codegen.MSBuild.TestSupport;
using AwesomeAssertions;
using Xunit;

namespace Daml.Codegen.CSharp.MSBuild.Tests;

public class MsBuildProcessRunnerSingleNodeTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"msbuild-single-node-{Guid.NewGuid():N}");

    public MsBuildProcessRunnerSingleNodeTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); }
        catch (IOException ex) { Console.Error.WriteLine($"[MSBuild test cleanup] Could not delete temp dir {_tempDir}: {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { Console.Error.WriteLine($"[MSBuild test cleanup] Could not delete temp dir {_tempDir}: {ex.Message}"); }
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void SingleNodeStart_dotnet_build_gains_node_reuse_off_and_one_node()
    {
        var start = MsBuildProcessRunner.SingleNodeStart("dotnet", "build Probe.csproj -c Release", null);

        start.Arguments.Should().Be("build Probe.csproj -c Release -nodeReuse:false -maxcpucount:1");
    }

    [Fact]
    public void SingleNodeStart_dotnet_build_carries_the_node_reuse_kill_switch_in_the_environment()
    {
        var start = MsBuildProcessRunner.SingleNodeStart("dotnet", "build Probe.csproj", null);

        start.Environment.Should().Contain("MSBUILDDISABLENODEREUSE", "1");
    }

    [Theory]
    [InlineData("dotnet", "new console -o App")]
    [InlineData("dotnet", "run --project App --no-build")]
    [InlineData("dotnet", "nuget list source")]
    [InlineData("/bin/sh", "-c \"dotnet build\"")]
    [InlineData("/tmp/tools/dpm", "build")]
    public void SingleNodeStart_a_command_that_is_not_msbuild_family_is_started_as_given(string exe, string args)
    {
        var environment = new Dictionary<string, string?> { ["PATH"] = "/usr/bin" };

        var start = MsBuildProcessRunner.SingleNodeStart(exe, args, environment);

        start.Arguments.Should().Be(args);
        start.Environment.Should().BeEquivalentTo(environment);
    }

    [Fact]
    public void SingleNodeStart_a_command_that_is_not_msbuild_family_keeps_a_null_environment_null()
    {
        var start = MsBuildProcessRunner.SingleNodeStart("dotnet", "new console", null);

        start.Environment.Should().BeNull();
    }

    [Theory]
    [InlineData("pack")]
    [InlineData("publish")]
    [InlineData("msbuild")]
    [InlineData("clean")]
    [InlineData("restore")]
    public void SingleNodeStart_every_msbuild_family_verb_gains_the_switches(string verb)
    {
        var start = MsBuildProcessRunner.SingleNodeStart("dotnet", $"{verb} Probe.csproj", null);

        start.Arguments.Should().Be($"{verb} Probe.csproj -nodeReuse:false -maxcpucount:1");
    }

    [Theory]
    [InlineData("dotnet")]
    [InlineData("/usr/local/share/dotnet/dotnet")]
    [InlineData("C:\\Program Files\\dotnet\\dotnet.exe")]
    public void SingleNodeStart_recognises_the_dotnet_host_by_file_name(string exe)
    {
        var start = MsBuildProcessRunner.SingleNodeStart(exe, "build", null);

        start.Arguments.Should().Be("build -nodeReuse:false -maxcpucount:1");
    }

    [Theory]
    [InlineData("-nodeReuse:false")]
    [InlineData("-nodeReuse:true")]
    [InlineData("-nodereuse:false")]
    [InlineData("--nodeReuse:false")]
    [InlineData("-nr:false")]
    public void SingleNodeStart_a_caller_node_reuse_switch_is_kept_without_a_duplicate(string callerSwitch)
    {
        var start = MsBuildProcessRunner.SingleNodeStart("dotnet", $"msbuild Probe.csproj {callerSwitch} -t:Clean", null);

        start.Arguments.Should().Be($"msbuild Probe.csproj {callerSwitch} -t:Clean -maxcpucount:1");
    }

    [Theory]
    [InlineData("-m")]
    [InlineData("-m:4")]
    [InlineData("-maxcpucount")]
    [InlineData("-maxcpucount:2")]
    [InlineData("-MaxCpuCount:1")]
    [InlineData("--maxcpucount:2")]
    public void SingleNodeStart_a_caller_cpu_count_switch_is_kept_without_a_duplicate(string callerSwitch)
    {
        var start = MsBuildProcessRunner.SingleNodeStart("dotnet", $"build App --disable-build-servers {callerSwitch}", null);

        start.Arguments.Should().Be($"build App --disable-build-servers {callerSwitch} -nodeReuse:false");
    }

    [Fact]
    public void SingleNodeStart_a_caller_that_sets_both_switches_gets_its_arguments_back_unchanged()
    {
        var start = MsBuildProcessRunner.SingleNodeStart("dotnet", "build -m:3 -nodeReuse:true", null);

        start.Arguments.Should().Be("build -m:3 -nodeReuse:true");
    }

    [Fact]
    public void SingleNodeStart_a_switch_lookalike_inside_another_argument_does_not_count_as_the_caller_switch()
    {
        var start = MsBuildProcessRunner.SingleNodeStart("dotnet", "build -p:Tag=-m:4 --artifacts-path /tmp/-nodeReuse:true", null);

        start.Arguments.Should().Be("build -p:Tag=-m:4 --artifacts-path /tmp/-nodeReuse:true -nodeReuse:false -maxcpucount:1");
    }

    [Theory]
    [InlineData("0")]
    [InlineData(null)]
    public void SingleNodeStart_a_caller_setting_of_the_kill_switch_variable_is_kept(string? callerValue)
    {
        var environment = new Dictionary<string, string?> { ["MSBUILDDISABLENODEREUSE"] = callerValue };

        var start = MsBuildProcessRunner.SingleNodeStart("dotnet", "build", environment);

        start.Environment.Should().BeEquivalentTo(environment);
    }

    [Fact]
    public void SingleNodeStart_keeps_the_callers_other_variables_beside_the_kill_switch()
    {
        var environment = new Dictionary<string, string?> { ["PATH"] = "/usr/bin", ["DOTNET_NOLOGO"] = null };

        var start = MsBuildProcessRunner.SingleNodeStart("dotnet", "pack", environment);

        start.Environment.Should().BeEquivalentTo(new Dictionary<string, string?>
        {
            ["PATH"] = "/usr/bin",
            ["DOTNET_NOLOGO"] = null,
            ["MSBUILDDISABLENODEREUSE"] = "1",
        });
    }

    [Fact]
    public async Task RunProcessAsync_starts_a_nested_dotnet_build_with_one_node_and_node_reuse_disabled()
    {
        File.WriteAllText(Path.Combine(_tempDir, "probe.proj"),
            """
            <Project>
              <Target Name="Report">
                <Message Importance="high" Text="nodes=$(MSBuildNodeCount) killswitch=$(MSBUILDDISABLENODEREUSE)" />
              </Target>
            </Project>
            """);

        var (exit, stdout, stderr) = await MsBuildProcessRunner.RunProcessAsync(
            "dotnet", "msbuild probe.proj -t:Report -nologo", _tempDir);

        exit.Should().Be(0, $"STDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        stdout.Should().Contain("nodes=1 killswitch=1");
    }
}
