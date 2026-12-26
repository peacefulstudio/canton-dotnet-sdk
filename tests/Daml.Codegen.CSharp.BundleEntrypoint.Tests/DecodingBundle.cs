// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Daml.Codegen.Tests.Shared;

namespace Daml.Codegen.CSharp.BundleEntrypoint.Tests;

/// <summary>
/// A <c>dpm codegen-cs</c> bundle with the real emitter CLI under <c>bin/</c> and fake <c>java</c>
/// executables that stream the file named by <c>--dar</c> to stdout and exit with the code in the
/// <c>java-exit-code</c> file beside them, so a test's "DAR" is an
/// IntermediateDar proto. The entrypoint is <c>dpm-codegen-cs.cmd</c> on Windows and the POSIX
/// script elsewhere. Each bundle has its own temp root, and a PATH that holds no Java unless the
/// test puts one there.
/// </summary>
internal sealed class DecodingBundle : IDisposable
{
    private static readonly string[] DotnetRuntimePipePrefixes = ["dotnet-diagnostic-", "clr-debug-pipe-"];
    private static readonly string[] PosixToolsTheEntrypointRuns = ["dirname", "mkdir"];

    private readonly BashScriptRunner.TempDirectory _temp = new();

    private DecodingBundle()
    {
    }

    public string Root => _temp.Path;

    public string TempRoot => Path.Combine(Root, "tmp");

    public string? JavaHome { get; set; }

    public string? PathJavaDirectory { get; set; }

    public Dictionary<string, string> Environment { get; } = [];

    private string BundleRoot => Path.Combine(Root, "bundle");

    private string WorkingDirectory => Path.Combine(Root, "cwd");

    private string ShimDirectory => Path.Combine(Root, "shim");

    public static DecodingBundle Create()
    {
        var bundle = new DecodingBundle();
        bundle.Install();
        return bundle;
    }

    public static string JavaExecutableName => OperatingSystem.IsWindows() ? "java.exe" : "java";

    public string InstallJava(string directory, int exitCode = 0)
    {
        Directory.CreateDirectory(directory);
        CmdBundle.InstallFakeTool(directory, JavaExecutableName);
        File.WriteAllText(Path.Combine(directory, "java-exit-code"), exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Path.Combine(directory, JavaExecutableName);
    }

    public string WriteDar(string fixtureProto)
    {
        var dar = Path.Combine(Root, Path.ChangeExtension(fixtureProto, ".dar"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixtureProto), dar);
        return dar;
    }

    public ProcessStartInfo StartInfo(string dar, string outDir, params string[] extraArguments)
    {
        string[] arguments = ["--dar", dar, "--out", outDir, .. extraArguments];
        var psi = OperatingSystem.IsWindows() ? CmdStartInfo(arguments) : PosixStartInfo(arguments);
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.WorkingDirectory = WorkingDirectory;
        psi.Environment["PATH"] = SearchPath();
        psi.Environment["DOTNET_ROOT"] = Path.GetDirectoryName(DotnetHost)!;
        psi.Environment["TEMP"] = TempRoot;
        psi.Environment["TMP"] = TempRoot;
        psi.Environment["TMPDIR"] = TempRoot;
        if (JavaHome is null)
        {
            psi.Environment.Remove("JAVA_HOME");
        }
        else
        {
            psi.Environment["JAVA_HOME"] = JavaHome;
        }
        foreach (var (name, value) in Environment)
        {
            psi.Environment[name] = value;
        }
        return psi;
    }

    public async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(string dar, string outDir, params string[] extraArguments)
    {
        using var process = Process.Start(StartInfo(dar, outDir, extraArguments))!;
        using var timeout = new CancellationTokenSource(BashScriptRunner.DefaultTimeout);
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            await ProcessTree.KillAndWaitForExitAsync(process, CancellationToken.None);
            throw new TimeoutException($"The bundle entrypoint did not exit within {BashScriptRunner.DefaultTimeout.TotalSeconds:0} seconds.");
        }
        return (process.ExitCode, await stdout, await stderr);
    }

    /// <summary>
    /// The entries of <see cref="TempRoot"/>, leaving out the diagnostic and debugger pipes
    /// (<c>dotnet-diagnostic-*</c>, <c>clr-debug-pipe-*</c>) every .NET process opens there on Linux
    /// and macOS and cannot remove when it is killed.
    /// </summary>
    public IEnumerable<string> TempRootEntriesOtherThanDotnetRuntimePipes() =>
        Directory.EnumerateFileSystemEntries(TempRoot)
            .Where(entry => !DotnetRuntimePipePrefixes.Any(prefix => Path.GetFileName(entry).StartsWith(prefix, StringComparison.Ordinal)));

    public void Dispose() => _temp.Dispose();

    private static string DotnetHost
    {
        get
        {
            var fromSdk = System.Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            if (!string.IsNullOrEmpty(fromSdk))
            {
                return fromSdk;
            }
            var dotnetRoot = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
            return Path.Combine(dotnetRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        }
    }

    private static string EmitterCliOutputDirectory =>
        typeof(DecodingBundle).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "EmitterCliOutputDirectory")
            .Value!;

    private string SearchPath()
    {
        var systemDirectories = OperatingSystem.IsWindows()
            ? new[] { System.Environment.SystemDirectory, Path.GetDirectoryName(System.Environment.SystemDirectory)! }
            : [ShimDirectory];
        return string.Join(
            Path.PathSeparator,
            (PathJavaDirectory is null ? systemDirectories : systemDirectories.Prepend(PathJavaDirectory)));
    }

    private ProcessStartInfo PosixStartInfo(IEnumerable<string> arguments)
    {
        var psi = new ProcessStartInfo(BashExecutable.Path);
        psi.ArgumentList.Add(Path.Combine(BundleRoot, "dpm-codegen-cs"));
        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }
        return psi;
    }

    private ProcessStartInfo CmdStartInfo(IEnumerable<string> arguments)
    {
        var script = Path.Combine(BundleRoot, "dpm-codegen-cs.cmd");
        var invocation = string.Join(' ', arguments.Select(CmdBundle.QuoteForBatchParameters).Prepend($"\"{script}\""));
        return new ProcessStartInfo(Path.Combine(System.Environment.SystemDirectory, "cmd.exe"))
        {
            Arguments = $"/s /c \"{invocation}\"",
        };
    }

    private void Install()
    {
        var bin = Path.Combine(BundleRoot, "bin");
        Directory.CreateDirectory(bin);
        Directory.CreateDirectory(TempRoot);
        Directory.CreateDirectory(WorkingDirectory);
        foreach (var file in Directory.EnumerateFiles(EmitterCliOutputDirectory, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(bin, Path.GetRelativePath(EmitterCliOutputDirectory, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        File.WriteAllText(Path.Combine(bin, "daml-dar-to-proto.jar"), "jar");
        var entrypoint = OperatingSystem.IsWindows() ? "dpm-codegen-cs.cmd" : "dpm-codegen-cs";
        File.Copy(
            Path.Combine(BashScriptRunner.RepoRoot, "scripts", "bundle-entrypoint", entrypoint),
            Path.Combine(BundleRoot, entrypoint));
        if (!OperatingSystem.IsWindows())
        {
            InstallPosixShims();
        }
    }

    private void InstallPosixShims()
    {
        Directory.CreateDirectory(ShimDirectory);
        var ambient = (System.Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var tool in PosixToolsTheEntrypointRuns)
        {
            var target = ambient.Select(directory => Path.Combine(directory, tool)).First(File.Exists);
            File.CreateSymbolicLink(Path.Combine(ShimDirectory, tool), target);
        }
    }
}
