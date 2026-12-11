// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Canton.ProjectTemplates.Tests;

internal static class PreparedTemplateFeed
{
    internal const string DirectoryVariable = "CANTON_PROJECT_TEMPLATES_PACKED_FEED";

    internal static string? DirectoryFrom(string? variableValue) =>
        string.IsNullOrWhiteSpace(variableValue) ? null : Path.GetFullPath(variableValue);

    internal static void RequireComplete(string directory, IEnumerable<string> packageIds, string version)
    {
        if (!Directory.Exists(directory))
        {
            throw new InvalidOperationException(
                $"{DirectoryVariable} names the package feed {directory}, which does not exist. "
                + $"Pack every published package into it with scripts/pack-template-feed.sh, or unset {DirectoryVariable} to let the fixture pack them.");
        }

        var missing = packageIds
            .Select(packageId => $"{packageId}.{version}.nupkg")
            .Where(fileName => !File.Exists(Path.Combine(directory, fileName)))
            .ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"{DirectoryVariable} names the package feed {directory}, which lacks {string.Join(", ", missing)}. "
                + $"Pack every published package at version {version} into it with scripts/pack-template-feed.sh, or unset {DirectoryVariable} to let the fixture pack them.");
        }
    }
}
