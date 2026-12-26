// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Canton.Ledger.Testing.LiveConformance;

/// <summary>
/// The corpus DARs built at Daml-LF 2.2 (<c>nonserializable</c>) and 2.4 (<c>lf24</c>), each materialized
/// once per test process beside the test assembly so path-based uploads can reach it.
/// </summary>
internal static class LfTargetDars
{
    private static readonly Lazy<string> Lf22 = new(() => Materialize("nonserializable.dar"), LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly Lazy<string> Lf24 = new(() => Materialize("lf24.dar"), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Gets the file-system path of the Daml-LF 2.2 DAR.</summary>
    internal static string Lf22Path => Lf22.Value;

    /// <summary>Gets the file-system path of the Daml-LF 2.4 DAR.</summary>
    internal static string Lf24Path => Lf24.Value;

    private static string Materialize(string resourceName)
    {
        using var dar = typeof(LfTargetDars).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"The assembly embeds no '{resourceName}' resource.");
        var path = Path.Combine(AppContext.BaseDirectory, $"lf-target-{resourceName}");
        using var file = File.Create(path);
        dar.CopyTo(file);
        return path;
    }
}
