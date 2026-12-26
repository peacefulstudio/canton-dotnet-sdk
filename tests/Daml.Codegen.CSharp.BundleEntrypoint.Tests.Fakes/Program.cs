// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

const string EmitterProcessName = "Daml.Codegen.CSharp.Cli";
const string DefaultNupkg = "Generated.1.0.0.nupkg";
const string NoNupkgs = "-";

var processName = Path.GetFileNameWithoutExtension(Environment.ProcessPath)!;

var logDirectory = Environment.GetEnvironmentVariable("STUB_LOG_DIR");
if (!string.IsNullOrEmpty(logDirectory))
{
    var logName = processName == EmitterProcessName ? "emitter" : processName;
    File.AppendAllText(Path.Combine(logDirectory, logName + ".log"), string.Join(' ', args) + "\n");
}

if (processName == "dotnet" && args.Length > 1 && args[0] == "pack")
{
    var releaseDirectory = Path.Combine(args[1], "bin", "Release");
    Directory.CreateDirectory(releaseDirectory);
    var nupkgs = Environment.GetEnvironmentVariable("STUB_NUPKGS") ?? DefaultNupkg;
    foreach (var nupkg in nupkgs.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(name => name != NoNupkgs))
    {
        File.WriteAllBytes(Path.Combine(releaseDirectory, nupkg), []);
    }
}

if (processName == "java")
{
    return RunFakeJava(args);
}

return 0;

static int RunFakeJava(string[] args)
{
    var exitCodeFile = Path.Combine(AppContext.BaseDirectory, "java-exit-code");
    var exitCode = File.Exists(exitCodeFile) ? int.Parse(File.ReadAllText(exitCodeFile), CultureInfo.InvariantCulture) : 0;

    if (int.TryParse(Environment.GetEnvironmentVariable("STUB_JAVA_STDERR_BYTES"), CultureInfo.InvariantCulture, out var stderrBytes))
    {
        Console.Error.Write(new string('x', stderrBytes));
        Console.Error.Flush();
    }

    var darIndex = Array.IndexOf(args, "--dar");
    if (darIndex >= 0 && args.Contains("--stdout"))
    {
        using var stdout = Console.OpenStandardOutput();
        if (UnifiedLoggingReachesStdout(args))
        {
            stdout.Write("[0.004s][info][gc] Using G1\n"u8);
        }
        using (var dar = File.OpenRead(args[darIndex + 1]))
        {
            dar.CopyTo(stdout);
        }
        stdout.Flush();
    }

    var hangMarker = Environment.GetEnvironmentVariable("STUB_JAVA_HANG_MARKER");
    if (!string.IsNullOrEmpty(hangMarker))
    {
        File.WriteAllText(hangMarker, string.Empty);
        Thread.Sleep(Timeout.Infinite);
    }

    return exitCode;
}

static bool UnifiedLoggingReachesStdout(string[] args)
{
    var toolOptions = Environment.GetEnvironmentVariable("JAVA_TOOL_OPTIONS") ?? string.Empty;
    var jvmOptions = args.TakeWhile(argument => argument != "-jar");
    return (toolOptions.Contains("-Xlog", StringComparison.Ordinal) || toolOptions.Contains("-verbose", StringComparison.Ordinal))
        && !jvmOptions.Contains("-Xlog:disable");
}
