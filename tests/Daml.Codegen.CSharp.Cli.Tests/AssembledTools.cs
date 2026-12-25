// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Daml.Codegen.CSharp.Cli.Tests;

/// <summary>
/// The emitter CLI and, optionally, the <c>dar2intermediate</c> decoder copied side by side into a
/// fresh folder, the layout the <c>Daml.Codegen.CSharp.MSBuild</c> package ships under
/// <c>tools/net10.0/</c>. Each run gets its own temp root, working directory and a PATH that holds
/// neither <c>java</c> nor <c>dotnet</c>.
/// </summary>
internal sealed class AssembledTools : IDisposable
{
    private static readonly string[] DotnetRuntimePipePrefixes = ["dotnet-diagnostic-", "clr-debug-pipe-"];

    private AssembledTools(bool withDecoder)
    {
        Root = Directory.CreateTempSubdirectory("assembled-tools-").FullName;
        Directory.CreateDirectory(ToolsDirectory);
        Directory.CreateDirectory(TempRoot);
        Directory.CreateDirectory(WorkingDirectory);
        Directory.CreateDirectory(EmptyPathDirectory);
        CopyDirectory(OutputDirectory("EmitterCliOutputDirectory"), ToolsDirectory);
        if (withDecoder)
        {
            CopyDirectory(OutputDirectory("DarParserCliOutputDirectory"), ToolsDirectory);
        }
    }

    public string Root { get; }

    public string ToolsDirectory => Path.Combine(Root, "tools");

    public string TempRoot => Path.Combine(Root, "tmp");

    public string WorkingDirectory => Path.Combine(Root, "cwd");

    private string EmptyPathDirectory => Path.Combine(Root, "empty-path");

    public static AssembledTools Create(bool withDecoder = true) => new(withDecoder);

    public static string DotnetHost
    {
        get
        {
            var fromSdk = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            if (!string.IsNullOrEmpty(fromSdk))
            {
                return fromSdk;
            }
            var dotnetRoot = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
            return Path.Combine(dotnetRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        }
    }

    public ProcessStartInfo StartInfo(string assembly, IEnumerable<string> arguments)
    {
        var psi = new ProcessStartInfo(DotnetHost)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = WorkingDirectory,
        };
        psi.ArgumentList.Add(Path.Combine(ToolsDirectory, assembly));
        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }
        psi.Environment["PATH"] = EmptyPathDirectory;
        psi.Environment.Remove("JAVA_HOME");
        psi.Environment["TMPDIR"] = TempRoot;
        psi.Environment["TEMP"] = TempRoot;
        psi.Environment["TMP"] = TempRoot;
        return psi;
    }

    public async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(string assembly, params string[] arguments)
    {
        using var process = Process.Start(StartInfo(assembly, arguments))!;
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return (process.ExitCode, await stdout, await stderr);
    }

    public Task<(int ExitCode, string StdOut, string StdErr)> RunEmitterAsync(params string[] arguments) =>
        RunAsync("Daml.Codegen.CSharp.Cli.dll", arguments);

    /// <summary>
    /// The entries of <see cref="TempRoot"/>, leaving out the diagnostic and debugger pipes
    /// (<c>dotnet-diagnostic-*</c>, <c>clr-debug-pipe-*</c>) every .NET process opens there on Linux
    /// and macOS and cannot remove when it is killed.
    /// </summary>
    public IEnumerable<string> TempRootEntriesOtherThanDotnetRuntimePipes() =>
        Directory.EnumerateFileSystemEntries(TempRoot)
            .Where(entry => !DotnetRuntimePipePrefixes.Any(prefix => Path.GetFileName(entry).StartsWith(prefix, StringComparison.Ordinal)));

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException ex) { Console.Error.WriteLine($"[assembled-tools cleanup] Could not delete {Root}: {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { Console.Error.WriteLine($"[assembled-tools cleanup] Could not delete {Root}: {ex.Message}"); }
    }

    private static string OutputDirectory(string key) =>
        typeof(AssembledTools).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == key)
            .Value!;

    private static void CopyDirectory(string source, string destination)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }
}
