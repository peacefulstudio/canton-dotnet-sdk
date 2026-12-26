// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using Daml.Codegen.MSBuild.TestSupport;
using Daml.Codegen.Tests.Shared;

namespace Daml.Codegen.CSharp.BundleEntrypoint.Tests;

/// <summary>
/// Runs <c>dpm-codegen-cs.cmd</c> over stub tools. A batch file's parameters are split at spaces,
/// tabs, <c>=</c>, <c>,</c> and <c>;</c> unless quoted, so an argument containing one of them is
/// quoted the way a caller has to quote it.
/// </summary>
internal sealed class CmdBundle : IEntrypointBundle
{
    private static readonly string FakeToolExecutable = OperatingSystem.IsWindows() ? "fake-bundle-tool.exe" : "fake-bundle-tool";

    private static readonly Lazy<string> FakeToolOutput = new(BuildFakeTool);

    private readonly BashScriptRunner.TempDirectory _temp = new();

    private CmdBundle()
    {
    }

    public string OutDir => Path.Combine(_temp.Path, "out");

    public string NupkgPath => Path.Combine(OutDir, "bin", "Release", EntrypointBundle.DefaultNupkg);

    public string DotnetLog => ReadOrEmpty("dotnet.log");

    public string EmitterLog => ReadOrEmpty("emitter.log");

    public string WorkingDirectory => Path.Combine(_temp.Path, "cwd");

    public IReadOnlyList<string> PackedNupkgs { get; set; } = [EntrypointBundle.DefaultNupkg];

    private string BundleRoot => Path.Combine(_temp.Path, "bundle");

    private string StubBin => Path.Combine(_temp.Path, "stub-bin");

    public static CmdBundle Create()
    {
        var bundle = new CmdBundle();
        bundle.Install();
        return bundle;
    }

    public (int ExitCode, string StdOut, string StdErr) RunWithInputs(params string[] extraArguments)
    {
        var arguments = new List<string>
        {
            "--dar", Path.Combine(_temp.Path, "input.dar"),
            "--out", OutDir,
        };
        if (extraArguments.Contains("--publish-nuget"))
        {
            arguments.AddRange(["--nuget-config", "NuGet.config", "--nuget-source", "internal-feed"]);
        }
        arguments.AddRange(extraArguments);
        return RunRaw([.. arguments]);
    }

    public (int ExitCode, string StdOut, string StdErr) RunRaw(params string[] arguments)
    {
        var script = Path.Combine(BundleRoot, "dpm-codegen-cs.cmd");
        var psi = new ProcessStartInfo("cmd.exe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = WorkingDirectory,
        };
        psi.Environment["PATH"] = StubBin + ";" + Environment.GetEnvironmentVariable("PATH");
        psi.Environment["STUB_LOG_DIR"] = _temp.Path;
        psi.Environment["STUB_NUPKGS"] = EntrypointBundle.StubNupkgsValue(PackedNupkgs);
        var scriptInvocation = string.Join(' ', arguments.Select(QuoteForBatchParameters).Prepend($"\"{script}\""));
        psi.Arguments = $"/s /c \"{scriptInvocation}\"";

        using var proc = Process.Start(psi)!;
        var stdOutTask = proc.StandardOutput.ReadToEndAsync();
        var stdErrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(BashScriptRunner.DefaultTimeout))
        {
            proc.Kill(entireProcessTree: true);
            throw new TimeoutException(
                $"dpm-codegen-cs.cmd did not exit within {BashScriptRunner.DefaultTimeout.TotalSeconds:0} seconds (args: {string.Join(' ', arguments)}).");
        }
        proc.WaitForExit();
        return (proc.ExitCode, stdOutTask.GetAwaiter().GetResult(), stdErrTask.GetAwaiter().GetResult());
    }

    public void Dispose() => _temp.Dispose();

    internal static string QuoteForBatchParameters(string argument) =>
        argument.IndexOfAny([' ', '\t', '=', ',', ';']) >= 0 ? "\"" + argument + "\"" : argument;

    private static string BuildFakeTool()
    {
        var project = Path.Combine(BashScriptRunner.RepoRoot, "tests", "Daml.Codegen.CSharp.BundleEntrypoint.Tests.Fakes");
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("build");
        psi.ArgumentList.Add(project);
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("Debug");
        using var proc = Process.Start(psi)!;
        var stdOutTask = proc.StandardOutput.ReadToEndAsync();
        var stdErrTask = proc.StandardError.ReadToEndAsync();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Failed to build the fake bundle tool.\nSTDOUT:\n{stdOutTask.GetAwaiter().GetResult()}\nSTDERR:\n{stdErrTask.GetAwaiter().GetResult()}");
        }
        return Path.Combine(project, "bin", "Debug", TestTargetFramework.Moniker);
    }

    private string ReadOrEmpty(string name)
    {
        var path = Path.Combine(_temp.Path, name);
        return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
    }

    private void Install()
    {
        Directory.CreateDirectory(Path.Combine(BundleRoot, "bin"));
        Directory.CreateDirectory(StubBin);
        Directory.CreateDirectory(WorkingDirectory);
        File.Copy(
            Path.Combine(BashScriptRunner.RepoRoot, "scripts", "bundle-entrypoint", "dpm-codegen-cs.cmd"),
            Path.Combine(BundleRoot, "dpm-codegen-cs.cmd"));
        File.WriteAllText(Path.Combine(_temp.Path, "input.dar"), "dar");
        File.WriteAllText(Path.Combine(BundleRoot, "bin", "daml-dar-to-proto.jar"), "jar");
        InstallFakeTool(Path.Combine(BundleRoot, "bin"), "Daml.Codegen.CSharp.Cli.exe");
        InstallFakeTool(StubBin, "dotnet.exe");
    }

    internal static void InstallFakeTool(string directory, string executableName)
    {
        foreach (var file in Directory.GetFiles(FakeToolOutput.Value))
        {
            File.Copy(file, Path.Combine(directory, Path.GetFileName(file)), overwrite: true);
        }
        File.Move(
            Path.Combine(directory, FakeToolExecutable),
            Path.Combine(directory, executableName),
            overwrite: true);
    }
}
