// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Daml.Codegen.CSharp.CodeGen;

/// <summary>
/// The lowest <c>Daml.Runtime</c> and <c>Daml.Ledger.Abstractions</c> the emitted code compiles and
/// links against, within the minor line it names. It is the floor, not the generator's version: it
/// moves by hand, only when emitted code starts to use something a newer runtime added, and to
/// <c>X.Y.0</c> at each new minor. The CLI writes it as the <c>.codegen-manifest</c>'s
/// <c># runtime:</c> line and every registration file carries it as assembly metadata.
/// </summary>
internal static class RuntimeCompatibility
{
    internal const string MinimumRuntimeVersion = "0.8.4";

    internal const string AssemblyMetadataKey = "Daml.Runtime.MinimumVersion";

    /// <summary>
    /// Whether <paramref name="runtimeVersion"/> names a release the emitted code cannot compile
    /// against: one below <see cref="MinimumRuntimeVersion"/>, or on another minor line. It is the rule
    /// <c>DAML0010</c> applies in <c>Daml.Codegen.CSharp.MSBuild</c>: a prerelease counts as its
    /// release, and text that is not a plain version, such as <c>0.8.*</c>, is not judged.
    /// </summary>
    internal static bool ExcludesRuntime(string runtimeVersion)
    {
        if (!Version.TryParse(runtimeVersion.Split('-', '+')[0], out var parsed))
        {
            return false;
        }

        var floor = Version.Parse(MinimumRuntimeVersion);
        var release = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0));
        return release.Major != floor.Major || release.Minor != floor.Minor || release < floor;
    }
}
