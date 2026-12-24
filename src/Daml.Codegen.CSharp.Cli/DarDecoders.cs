// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Daml.Codegen.Intermediate;
using Microsoft.Extensions.Logging;

namespace Daml.Codegen.CSharp.Cli;

/// <summary>
/// Starts the decoder that turns a <c>.dar</c> into an IntermediateDar proto on its stdout: the
/// JVM helper for the <c>dpm codegen-cs</c> bundle, or <c>Daml.Codegen.DarParser.Cli</c> shipped
/// beside the emitter for the JDK-free route. Each runs as its own process.
/// </summary>
internal static partial class DarDecoders
{
    private const string DotnetDecoderAssembly = "Daml.Codegen.DarParser.Cli.dll";

    private static readonly string[] JvmLoggingOptionsThatOverrideJavaToolOptionsAndKeepStdoutForTheProto =
        ["-Xlog:disable", "-Xlog:all=warning:stderr"];

    internal static Task<IntermediateDar> DecodeAsync(
        FileInfo dar,
        FileInfo? jvmHelperJar,
        string emitterDirectory,
        int verbosity,
        ILogger logger,
        CancellationToken cancellationToken) =>
        jvmHelperJar is null
            ? IntermediateDarProcess.ReadAsync(DotnetDecoder(dar, emitterDirectory, verbosity), "dar2intermediate", cancellationToken)
            : IntermediateDarProcess.ReadAsync(JvmHelper(dar, jvmHelperJar, logger), "the JVM helper", cancellationToken);

    private static ProcessStartInfo JvmHelper(FileInfo dar, FileInfo jar, ILogger logger)
    {
        var java = JavaLocator.Locate() switch
        {
            JavaLookup.Found found => found,
            JavaLookup.NotFound notFound => throw new InvalidOperationException(notFound.Error),
            _ => throw new UnreachableException(),
        };
        if (java.Warning is not null)
        {
            LogJavaFallback(logger, java.Warning);
        }

        var startInfo = new ProcessStartInfo(java.Executable);
        foreach (var option in JvmLoggingOptionsThatOverrideJavaToolOptionsAndKeepStdoutForTheProto)
        {
            startInfo.ArgumentList.Add(option);
        }
        startInfo.ArgumentList.Add("-jar");
        startInfo.ArgumentList.Add(jar.FullName);
        startInfo.ArgumentList.Add("--dar");
        startInfo.ArgumentList.Add(dar.FullName);
        startInfo.ArgumentList.Add("--stdout");
        return startInfo;
    }

    private static ProcessStartInfo DotnetDecoder(FileInfo dar, string emitterDirectory, int verbosity)
    {
        var decoder = Path.Combine(emitterDirectory, DotnetDecoderAssembly);
        if (!File.Exists(decoder))
        {
            throw new InvalidOperationException(
                $"--dar runs {DotnetDecoderAssembly} from the emitter's own folder, and {decoder} does not exist. "
                + "This emitter is the copy inside the dpm codegen-cs bundle: run `dpm codegen-cs --dar <file.dar>` instead, "
                + "or run the emitter the Daml.Codegen.CSharp.MSBuild package bundles under tools/net10.0/, which ships the decoder beside it.");
        }

        var startInfo = new ProcessStartInfo(DotnetHost());
        startInfo.ArgumentList.Add(decoder);
        startInfo.ArgumentList.Add("dar2intermediate");
        startInfo.ArgumentList.Add(dar.FullName);
        startInfo.ArgumentList.Add("--stdout");
        startInfo.ArgumentList.Add("-v");
        startInfo.ArgumentList.Add(verbosity.ToString(CultureInfo.InvariantCulture));
        return startInfo;
    }

    private static string DotnetHost()
    {
        var processPath = Environment.ProcessPath;
        if (processPath is not null && Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        var dotnetRoot = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        var host = Path.Combine(dotnetRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        return File.Exists(host)
            ? host
            : throw new InvalidOperationException(
                $"--dar starts {DotnetDecoderAssembly} on the dotnet host this emitter runs on, and found none at {host}.");
    }

    [LoggerMessage(EventId = 2016, Level = LogLevel.Warning, Message = "{Warning}")]
    private static partial void LogJavaFallback(ILogger logger, string warning);
}
