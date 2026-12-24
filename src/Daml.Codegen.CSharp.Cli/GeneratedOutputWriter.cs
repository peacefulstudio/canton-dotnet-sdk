// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Codegen.CSharp.CodeGen;
using Microsoft.Extensions.Logging;

namespace Daml.Codegen.CSharp.Cli;

/// <summary>
/// Writes emitted files into the output directory and keeps it free of stale ones. A
/// <c>.codegen-manifest</c> beside the output lists what the last run wrote; the next run
/// deletes the files it listed that the new run no longer emits, so a regeneration from a
/// DAR that dropped a template stops compiling the old binding. Only manifest-listed files
/// are ever deleted, and every path is confined to the output directory. The manifest's first
/// line names the package that owns the directory; a run for another package is refused
/// before it writes or deletes anything. Its second line, <c># runtime: X.Y.Z</c>, states the
/// lowest <c>Daml.Runtime</c> and <c>Daml.Ledger.Abstractions</c> the files compile against. The manifest is rewritten before the files, so a run
/// cancelled part-way leaves no file the manifest does not name.
/// </summary>
internal static partial class GeneratedOutputWriter
{
    internal const string ManifestFileName = ".codegen-manifest";
    private const string OwnerPrefix = "# package: ";
    private const string RuntimeFloorPrefix = "# runtime: ";

    internal static async Task WriteAsync(
        IReadOnlyList<GeneratedFile> generatedFiles,
        string packageName,
        DirectoryInfo outputDirectory,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputDirectory.FullName));
        var emitted = new Dictionary<string, (GeneratedFile File, string FullPath)>(StringComparer.Ordinal);
        foreach (var file in generatedFiles)
        {
            emitted[NormalizeRelativePath(file.RelativePath)] = (file, ResolveWithinRoot(root, file.RelativePath));
        }

        RefuseAnotherPackagesOutput(root, packageName);
        DeleteStaleFiles(root, emitted.Keys.ToHashSet(StringComparer.Ordinal), logger);

        var manifestLines = emitted.Keys.Order(StringComparer.Ordinal)
            .Prepend(RuntimeFloorPrefix + RuntimeCompatibility.MinimumRuntimeVersion)
            .Prepend(OwnerPrefix + packageName)
            .ToList();
        await File.WriteAllLinesAsync(Path.Combine(root, ManifestFileName), manifestLines, cancellationToken).ConfigureAwait(false);

        foreach (var (relativePath, (file, fullPath)) in emitted)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            if (file.IsBinary)
            {
                await File.WriteAllBytesAsync(fullPath, file.BinaryContent!, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await File.WriteAllTextAsync(fullPath, file.Content, cancellationToken).ConfigureAwait(false);
            }
            LogGeneratedFile(logger, relativePath);
        }
    }

    private static void RefuseAnotherPackagesOutput(string root, string packageName)
    {
        var manifestPath = Path.Combine(root, ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            return;
        }

        var owner = File.ReadLines(manifestPath)
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.StartsWith(OwnerPrefix, StringComparison.Ordinal));
        var ownerName = owner?[OwnerPrefix.Length..];
        if (ownerName is not null && !string.Equals(ownerName, packageName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The output directory '{root}' already holds the generated output of package '{ownerName}', "
                + $"and this run generates package '{packageName}'. "
                + "Generating a second package into it would delete the first one's files. "
                + "Give each DAR its own output directory. "
                + "If this directory holds an earlier build of the same project, run 'dotnet clean' or delete the directory.");
        }
    }

    private static void DeleteStaleFiles(string root, HashSet<string> emittedPaths, ILogger logger)
    {
        var manifestPath = Path.Combine(root, ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            return;
        }

        foreach (var line in File.ReadAllLines(manifestPath))
        {
            var relativePath = line.Trim();
            if (relativePath.Length == 0
                || relativePath.StartsWith(OwnerPrefix, StringComparison.Ordinal)
                || relativePath.StartsWith(RuntimeFloorPrefix, StringComparison.Ordinal)
                || emittedPaths.Contains(relativePath))
            {
                continue;
            }

            if (!TryResolveWithinRoot(root, relativePath, out var fullPath))
            {
                LogIgnoredManifestEntry(logger, relativePath);
                continue;
            }

            if (PassesThroughSymbolicLink(root, fullPath))
            {
                LogIgnoredManifestEntry(logger, relativePath);
                continue;
            }

            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
                LogDeletedStaleFile(logger, relativePath);
                DeleteEmptyDirectoriesUpTo(root, Path.GetDirectoryName(fullPath)!);
            }
        }
    }

    private static bool PassesThroughSymbolicLink(string root, string fullPath)
    {
        var directory = Path.GetDirectoryName(fullPath);
        while (directory is not null && !string.Equals(directory, root, StringComparison.Ordinal))
        {
            if (new DirectoryInfo(directory).LinkTarget is not null)
            {
                return true;
            }
            directory = Path.GetDirectoryName(directory);
        }
        return false;
    }

    private static void DeleteEmptyDirectoriesUpTo(string root, string directory)
    {
        while (!string.Equals(directory, root, StringComparison.Ordinal)
               && Directory.Exists(directory)
               && !Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Directory.Delete(directory);
            directory = Path.GetDirectoryName(directory)!;
        }
    }

    private static string NormalizeRelativePath(string relativePath) =>
        relativePath.Replace('\\', '/');

    private static string ResolveWithinRoot(string root, string relativePath) =>
        TryResolveWithinRoot(root, relativePath, out var fullPath)
            ? fullPath
            : throw new InvalidDataException(
                $"Generated file path '{relativePath}' resolves outside the output directory '{root}'.");

    private static bool TryResolveWithinRoot(string root, string relativePath, out string fullPath)
    {
        fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(rootWithSeparator, StringComparison.Ordinal);
    }

    [LoggerMessage(EventId = 2012, Level = LogLevel.Debug, Message = "  Generated: {RelativePath}")]
    private static partial void LogGeneratedFile(ILogger logger, string relativePath);

    [LoggerMessage(EventId = 2013, Level = LogLevel.Information, Message = "  Deleted stale file from a previous run: {RelativePath}")]
    private static partial void LogDeletedStaleFile(ILogger logger, string relativePath);

    [LoggerMessage(EventId = 2014, Level = LogLevel.Warning, Message = "  Ignored manifest entry outside the output directory: {RelativePath}")]
    private static partial void LogIgnoredManifestEntry(ILogger logger, string relativePath);
}
