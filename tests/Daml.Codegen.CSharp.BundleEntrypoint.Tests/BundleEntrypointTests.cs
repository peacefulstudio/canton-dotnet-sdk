// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using AwesomeAssertions;
using Daml.Codegen.Tests.Shared;
using Xunit;

namespace Daml.Codegen.CSharp.BundleEntrypoint.Tests;

/// <summary>
/// Runs the <c>dpm-codegen-cs</c> bundle entrypoint over stub tools (a fake
/// emitter and a fake <c>dotnet</c>). macOS ships bash 3.2 as <c>/bin/bash</c>, the shell a
/// <c>dpm codegen-cs</c> consumer there runs the entrypoint with, so the bash 3.2 cases run only
/// where <c>/bin/bash</c> is that version.
/// </summary>
public sealed class BundleEntrypointTests
{
    private const string SystemBash = "/bin/bash";

    [Fact]
    public void PublishNuget_pushes_the_packed_nupkg_when_no_emitter_args_are_given_under_bash_3()
    {
        var bash = RequireBash3();
        using var bundle = PosixBundle.Create();

        var result = bundle.Run(bash, "--publish-nuget");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        bundle.DotnetLog.Should().Contain("nuget push " + bundle.NupkgPath);
    }

    [Fact]
    public void PublishNuget_pushes_the_packed_nupkg_when_emitter_args_are_given_under_bash_3()
    {
        var bash = RequireBash3();
        using var bundle = PosixBundle.Create();

        var result = bundle.Run(bash, "--publish-nuget", "--runtime-version", "1.2.3");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        bundle.DotnetLog.Should().Contain("nuget push " + bundle.NupkgPath);
    }

    [Fact]
    public void PublishNuget_pushes_the_packed_nupkg_under_the_default_bash()
    {
        using var bundle = PosixBundle.Create();

        var result = bundle.Run(BashExecutable.Path, "--publish-nuget");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        bundle.DotnetLog.Should().Contain("nuget push " + bundle.NupkgPath);
    }

    [Fact]
    public void PublishNuget_adds_generate_project_to_the_emitter_args_under_bash_3()
    {
        var bash = RequireBash3();
        using var bundle = PosixBundle.Create();

        var result = bundle.Run(bash, "--publish-nuget", "--runtime-version", "1.2.3");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        bundle.EmitterLog.Should().EndWith("--runtime-version 1.2.3 --generate-project\n");
    }

    [Fact]
    public void PublishNuget_fails_when_no_nupkg_was_packed_under_bash_3()
    {
        var bash = RequireBash3();
        using var bundle = PosixBundle.Create();
        bundle.PackedNupkgs = [];

        var result = bundle.Run(bash, "--publish-nuget");

        result.ExitCode.Should().Be(1);
        result.StdErr.Should().Contain("dpm-codegen-cs: no .nupkg produced");
    }

    [Fact]
    public void Emission_without_publish_forwards_no_emitter_args_under_bash_3()
    {
        var bash = RequireBash3();
        using var bundle = PosixBundle.Create();

        var result = bundle.Run(bash);

        result.ExitCode.Should().Be(0, because: result.StdErr);
        bundle.EmitterLog.Should().EndWith("-o " + bundle.OutDir + "\n");
    }

    private static string RequireBash3()
    {
        Assert.SkipUnless(File.Exists(SystemBash), $"{SystemBash} does not exist on this platform.");
        Assert.SkipUnless(MajorVersionOf(SystemBash) == 3, $"{SystemBash} is not bash 3.x.");
        return SystemBash;
    }

    private static int MajorVersionOf(string bash)
    {
        var psi = new ProcessStartInfo(bash)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("echo ${BASH_VERSINFO[0]}");
        using var proc = Process.Start(psi)!;
        var output = proc.StandardOutput.ReadToEnd().Trim();
        proc.WaitForExit();
        return int.Parse(output, System.Globalization.CultureInfo.InvariantCulture);
    }
}
