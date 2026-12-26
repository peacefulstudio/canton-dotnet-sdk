// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Codegen.Tests.Shared;
using Xunit;

namespace Daml.Codegen.CSharp.BundleEntrypoint.Tests;

internal sealed class PosixBundle : IEntrypointBundle
{
    private readonly BashScriptRunner.TempDirectory _temp = new();

    private PosixBundle()
    {
    }

    public string OutDir => Posix("out");

    public string NupkgPath => OutDir + "/bin/Release/" + EntrypointBundle.DefaultNupkg;

    public string DotnetLog => ReadOrEmpty("dotnet.log");

    public string EmitterLog => ReadOrEmpty("emitter.log");

    public string WorkingDirectory => Path.Combine(_temp.Path, "cwd");

    public IReadOnlyList<string> PackedNupkgs { get; set; } = [EntrypointBundle.DefaultNupkg];

    private string BundleRoot => Path.Combine(_temp.Path, "bundle");

    private string StubBin => Path.Combine(_temp.Path, "stub-bin");

    public static PosixBundle Create()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The stub tools are found through a POSIX PATH.");
        var bundle = new PosixBundle();
        bundle.Install();
        return bundle;
    }

    public (int ExitCode, string StdOut, string StdErr) Run(string bash, params string[] extraArguments)
    {
        var arguments = new List<string>
        {
            "--dar", BashScriptRunner.ToBashPath(Path.Combine(_temp.Path, "input.dar")),
            "--out", OutDir,
        };
        if (extraArguments.Contains("--publish-nuget"))
        {
            arguments.AddRange(["--nuget-config", "NuGet.config", "--nuget-source", "internal-feed"]);
        }
        arguments.AddRange(extraArguments);
        return RunScript(bash, arguments);
    }

    public (int ExitCode, string StdOut, string StdErr) RunWithInputs(params string[] extraArguments) =>
        Run(BashExecutable.Path, extraArguments);

    public (int ExitCode, string StdOut, string StdErr) RunRaw(params string[] arguments) =>
        RunScript(BashExecutable.Path, arguments);

    public void Dispose() => _temp.Dispose();

    private (int ExitCode, string StdOut, string StdErr) RunScript(string bash, IReadOnlyList<string> arguments) =>
        BashScriptRunner.Run(
            Path.Combine(BundleRoot, "dpm-codegen-cs"),
            arguments,
            workingDirectory: WorkingDirectory,
            environment: StubEnvironment(),
            bashExecutable: bash);

    private Dictionary<string, string> StubEnvironment() => new()
    {
        ["PATH"] = StubBin + ":" + Environment.GetEnvironmentVariable("PATH"),
        ["STUB_NUPKGS"] = EntrypointBundle.StubNupkgsValue(PackedNupkgs),
    };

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
            Path.Combine(BashScriptRunner.RepoRoot, "scripts", "bundle-entrypoint", "dpm-codegen-cs"),
            Path.Combine(BundleRoot, "dpm-codegen-cs"));
        File.WriteAllText(Path.Combine(_temp.Path, "input.dar"), "dar");
        File.WriteAllText(Path.Combine(BundleRoot, "bin", "daml-dar-to-proto.jar"), "jar");
        WriteExecutable(
            Path.Combine(BundleRoot, "bin", "Daml.Codegen.CSharp.Cli"),
            $"echo \"$*\" >> \"{Posix("emitter.log")}\"\n");
        WriteExecutable(Path.Combine(StubBin, "dotnet"), DotnetStubBody());
    }

    private string DotnetStubBody() =>
        $"echo \"$*\" >> \"{Posix("dotnet.log")}\"\n" +
        "if [ \"$1\" = pack ]; then\n" +
        "  mkdir -p \"$2/bin/Release\"\n" +
        "  for nupkg in ${STUB_NUPKGS}; do\n" +
        "    [ \"${nupkg}\" = - ] || : > \"$2/bin/Release/${nupkg}\"\n" +
        "  done\n" +
        "fi\n";

    private string Posix(string name) => BashScriptRunner.ToBashPath(Path.Combine(_temp.Path, name));

    private static void WriteExecutable(string path, string body)
    {
        File.WriteAllText(path, "#!/usr/bin/env bash\n" + body);
        BashScriptRunner.MakeExecutable(path);
    }
}
