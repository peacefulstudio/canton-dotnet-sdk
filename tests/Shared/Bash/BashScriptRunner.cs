// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using Daml.Codegen.Tests.Shared;

namespace Daml.Codegen.Tests.Shared;

internal static class BashScriptRunner
{
    public static string RepoRoot { get; } = LocateRepoRoot();

    public static TimeSpan DefaultTimeout { get; } = TimeSpan.FromMinutes(5);

    public static (int ExitCode, string StdOut, string StdErr) Run(
        string scriptPath,
        IReadOnlyList<string> arguments,
        string? workingDirectory = null,
        IReadOnlyDictionary<string, string>? environment = null,
        TimeSpan? timeout = null,
        string? bashExecutable = null)
    {
        var budget = timeout ?? DefaultTimeout;
        var psi = new ProcessStartInfo(bashExecutable ?? BashExecutable.Path)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (workingDirectory is not null)
        {
            psi.WorkingDirectory = workingDirectory;
        }
        if (environment is not null)
        {
            foreach (var (name, value) in environment)
            {
                psi.Environment[name] = value;
            }
        }
        psi.ArgumentList.Add(ToBashPath(scriptPath));
        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        using var proc = Process.Start(psi)!;
        var stdOutTask = proc.StandardOutput.ReadToEndAsync();
        var stdErrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(budget))
        {
            proc.Kill(entireProcessTree: true);
            throw new TimeoutException(
                $"{Path.GetFileName(scriptPath)} did not exit within {budget.TotalSeconds:0} seconds (args: {string.Join(' ', arguments)}).");
        }
        WaitForRedirectedStreamsToDrain(proc);
        return (proc.ExitCode, stdOutTask.GetAwaiter().GetResult(), stdErrTask.GetAwaiter().GetResult());
    }

    private static void WaitForRedirectedStreamsToDrain(Process process) => process.WaitForExit();

    public static string ToBashPath(string path) => path.Replace('\\', '/');

    public static void MakeExecutable(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        File.SetUnixFileMode(
            path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
    }

    private static string LocateRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Directory.Build.props"))
                && Directory.Exists(Path.Combine(current.FullName, "scripts")))
            {
                return current.FullName;
            }
            current = current.Parent;
        }
        throw new InvalidOperationException(
            $"Cannot locate repo root from {AppContext.BaseDirectory}. Expected a Directory.Build.props alongside scripts/.");
    }

    internal sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("script-test-").FullName;
        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException ex) { Console.Error.WriteLine($"[bash script cleanup] Could not delete {Path}: {ex.Message}"); }
            catch (UnauthorizedAccessException ex) { Console.Error.WriteLine($"[bash script cleanup] Could not delete {Path}: {ex.Message}"); }
        }
    }
}
