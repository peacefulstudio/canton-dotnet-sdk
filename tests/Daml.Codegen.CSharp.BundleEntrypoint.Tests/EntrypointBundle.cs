// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Daml.Codegen.CSharp.BundleEntrypoint.Tests;

internal interface IEntrypointBundle : IDisposable
{
    string EmitterLog { get; }

    string DotnetLog { get; }

    string NupkgPath { get; }

    string WorkingDirectory { get; }

    IReadOnlyList<string> PackedNupkgs { get; set; }

    (int ExitCode, string StdOut, string StdErr) RunWithInputs(params string[] extraArguments);

    (int ExitCode, string StdOut, string StdErr) RunRaw(params string[] arguments);
}

/// <summary>
/// The bundle entrypoint of the platform the tests run on: <c>dpm-codegen-cs.cmd</c> on Windows,
/// the POSIX <c>dpm-codegen-cs</c> script everywhere else.
/// </summary>
internal static class EntrypointBundle
{
    public const string DefaultNupkg = "Generated.1.0.0.nupkg";

    public static IEntrypointBundle Create() =>
        OperatingSystem.IsWindows() ? CmdBundle.Create() : PosixBundle.Create();

    internal static string StubNupkgsValue(IReadOnlyList<string> nupkgs) =>
        nupkgs.Count == 0 ? "-" : string.Join(' ', nupkgs);
}
