// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;
using System.Diagnostics;
using Daml.Codegen.Intermediate;

namespace Daml.Codegen.CSharp.Cli;

internal sealed class IntermediateDarProducerFailedException(string producerName, int exitCode)
    : Exception($"{producerName} exited with code {exitCode}; no C# was generated.")
{
    public int ExitCode { get; } = exitCode;
}

/// <summary>
/// Runs a decoder that writes an IntermediateDar proto to its stdout and reads the proto from the
/// pipe: no intermediate file exists at any point. The decoder's stderr is forwarded as it comes,
/// and the proto is used only when the decoder exits 0, because a truncated proto can still parse.
/// </summary>
internal static class IntermediateDarProcess
{
    internal static async Task<IntermediateDar> ReadAsync(ProcessStartInfo startInfo, string producerName, CancellationToken cancellationToken)
    {
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.UseShellExecute = false;

        using var process = Start(startInfo, producerName);
        using var proto = new MemoryStream();
        try
        {
            var stdoutPump = process.StandardOutput.BaseStream.CopyToAsync(proto, CancellationToken.None);
            var stderrPump = ForwardAsync(process.StandardError, Console.Error);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            await Task.WhenAll(stdoutPump, stderrPump).ConfigureAwait(false);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }

        if (process.ExitCode != 0)
        {
            throw new IntermediateDarProducerFailedException(producerName, process.ExitCode);
        }

        proto.Position = 0;
        return IntermediateDarFile.Parse(proto, $"the output of {producerName}");
    }

    private static Process Start(ProcessStartInfo startInfo, string producerName)
    {
        try
        {
            return Process.Start(startInfo)
                ?? throw new InvalidOperationException($"Could not start {producerName} ({startInfo.FileName}).");
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"Could not start {producerName} ({startInfo.FileName}): {ex.Message}", ex);
        }
    }

    private static async Task ForwardAsync(StreamReader source, TextWriter destination)
    {
        while (await source.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            await destination.WriteLineAsync(line).ConfigureAwait(false);
        }
    }
}
