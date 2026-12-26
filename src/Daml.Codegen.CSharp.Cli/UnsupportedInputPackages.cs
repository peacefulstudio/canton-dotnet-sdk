// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Codegen.Intermediate.Model;

namespace Daml.Codegen.CSharp.Cli;

internal static class UnsupportedInputPackages
{
    private static readonly HashSet<string> SupportedAndPreviewVersions =
        new(["2.1", "2.2", "2.3", "2.4", "2.5-rc1"], StringComparer.Ordinal);

    internal static IEnumerable<DamlPackage> In(DarModel dar) =>
        dar.Dependencies
            .Prepend(dar.MainPackage)
            .Where(package => !SupportedAndPreviewVersions.Contains(package.LfVersion));
}
