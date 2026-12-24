// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Xunit;

namespace Daml.Codegen.CSharp.BundleEntrypoint.Tests;

/// <summary>
/// Pins the behaviour the POSIX <c>dpm-codegen-cs</c> entrypoint and <c>dpm-codegen-cs.cmd</c>
/// share, over stub tools. Each case runs the entrypoint of the platform the tests run on, so the
/// same assertions bind both scripts: the POSIX script on Linux and macOS, the <c>.cmd</c> on
/// Windows.
/// </summary>
public sealed class BundleEntrypointParityTests
{
    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    public void Help_prints_the_usage_on_stdout_and_exits_zero(string flag)
    {
        using var bundle = EntrypointBundle.Create();

        var result = bundle.RunRaw(flag);

        result.ExitCode.Should().Be(0, because: result.StdErr);
        result.StdOut.Should().Contain("Usage: dpm-codegen-cs --dar <path-to-dar> --out <output-dir>");
    }

    [Fact]
    public void Missing_dar_and_out_print_the_usage_on_stderr_and_exit_two()
    {
        using var bundle = EntrypointBundle.Create();

        var result = bundle.RunRaw();

        result.ExitCode.Should().Be(2);
        result.StdErr.Should().Contain("Usage: dpm-codegen-cs --dar <path-to-dar> --out <output-dir>");
    }

    [Theory]
    [InlineData("--dar")]
    [InlineData("--out")]
    [InlineData("--nuget-config")]
    [InlineData("--nuget-source")]
    public void Option_without_a_value_exits_two_and_names_the_option(string option)
    {
        using var bundle = EntrypointBundle.Create();

        var result = bundle.RunRaw(option);

        result.ExitCode.Should().Be(2, because: result.StdErr);
        result.StdErr.Should().Contain($"dpm-codegen-cs: {option} requires a value");
    }

    [Fact]
    public void RuntimeVersion_given_with_an_equals_sign_is_forwarded_to_the_emitter()
    {
        using var bundle = EntrypointBundle.Create();

        var result = bundle.RunWithInputs("--publish-nuget", "--runtime-version=1.2.3");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        bundle.EmitterLog.Should().EndWith("--runtime-version=1.2.3 --generate-project\n");
    }

    [Fact]
    public void RuntimeVersion_given_as_a_separate_argument_is_forwarded_to_the_emitter()
    {
        using var bundle = EntrypointBundle.Create();

        var result = bundle.RunWithInputs("--publish-nuget", "--runtime-version", "1.2.3");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        bundle.EmitterLog.Should().EndWith("--runtime-version 1.2.3 --generate-project\n");
    }

    [Fact]
    public void RuntimeVersion_missing_under_publish_nuget_prints_nothing_on_stderr()
    {
        using var bundle = EntrypointBundle.Create();

        var result = bundle.RunWithInputs("--publish-nuget");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        result.StdErr.Should().BeEmpty();
    }

    [Fact]
    public void EmitterArgs_keep_exclamation_marks()
    {
        using var bundle = EntrypointBundle.Create();

        var result = bundle.RunWithInputs("--namespace=Bang!Name!", "Plain!");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        bundle.EmitterLog.Should().EndWith("--namespace=Bang!Name! Plain!\n");
    }

    [Fact]
    public void EmitterArgs_after_the_double_dash_are_forwarded_verbatim()
    {
        using var bundle = EntrypointBundle.Create();

        var result = bundle.RunWithInputs("--", "--dar", "-h", "--out=x");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        bundle.EmitterLog.Should().EndWith("--dar -h --out=x\n");
    }

    [Fact]
    public void EmitterArgs_with_wildcards_are_not_matched_against_the_working_directory()
    {
        using var bundle = EntrypointBundle.Create();
        File.WriteAllText(Path.Combine(bundle.WorkingDirectory, "--generate-project"), string.Empty);

        var result = bundle.RunWithInputs("--publish-nuget", "--gen*");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        bundle.EmitterLog.Should().EndWith("--gen* --generate-project\n");
    }

    [Fact]
    public void PublishNuget_pushes_the_packed_nupkg()
    {
        using var bundle = EntrypointBundle.Create();

        var result = bundle.RunWithInputs("--publish-nuget");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        bundle.DotnetLog.Should().Contain("nuget push " + bundle.NupkgPath + " --configfile NuGet.config --source internal-feed --skip-duplicate");
    }

    [Fact]
    public void PublishNuget_does_not_push_the_symbols_package()
    {
        using var bundle = EntrypointBundle.Create();
        bundle.PackedNupkgs = [EntrypointBundle.DefaultNupkg, "Generated.1.0.0.symbols.nupkg"];

        var result = bundle.RunWithInputs("--publish-nuget");

        result.ExitCode.Should().Be(0, because: result.StdErr);
        bundle.DotnetLog.Should().Contain("nuget push " + bundle.NupkgPath + " ");
        bundle.DotnetLog.Should().NotContain("symbols");
    }

    [Fact]
    public void PublishNuget_refuses_to_guess_between_two_nupkgs()
    {
        using var bundle = EntrypointBundle.Create();
        bundle.PackedNupkgs = [EntrypointBundle.DefaultNupkg, "Other.2.0.0.nupkg"];

        var result = bundle.RunWithInputs("--publish-nuget");

        result.ExitCode.Should().Be(1);
        result.StdErr.Should().Contain("dpm-codegen-cs: multiple .nupkg files found under");
        bundle.DotnetLog.Should().NotContain("nuget push");
    }

    [Fact]
    public void PublishNuget_fails_when_no_nupkg_was_packed()
    {
        using var bundle = EntrypointBundle.Create();
        bundle.PackedNupkgs = [];

        var result = bundle.RunWithInputs("--publish-nuget");

        result.ExitCode.Should().Be(1);
        result.StdErr.Should().Contain("dpm-codegen-cs: no .nupkg produced");
    }
}
