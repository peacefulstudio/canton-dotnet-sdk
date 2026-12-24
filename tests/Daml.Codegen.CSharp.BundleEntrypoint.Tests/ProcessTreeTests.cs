// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using AwesomeAssertions;
using Daml.Codegen.Tests.Shared;
using Xunit;

namespace Daml.Codegen.CSharp.BundleEntrypoint.Tests;

public sealed class ProcessTreeTests
{
    [Fact]
    public async Task KillAndWaitForExitAsync_returns_only_after_every_descendant_has_exited()
    {
        using var root = Process.Start(ParentOfOneLongRunningChild())!;
        var descendants = await WaitForDescendants(root);

        await ProcessTree.KillAndWaitForExitAsync(root, TestContext.Current.CancellationToken);

        root.HasExited.Should().BeTrue();
        descendants.Should().AllSatisfy(descendant => descendant.HasExited.Should().BeTrue());
        foreach (var descendant in descendants)
        {
            descendant.Dispose();
        }
    }

    private static ProcessStartInfo ParentOfOneLongRunningChild()
    {
        var psi = OperatingSystem.IsWindows()
            ? new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c ping -n 300 127.0.0.1 >nul")
            : new ProcessStartInfo("/bin/sh", ["-c", "sleep 300; :"]);
        psi.UseShellExecute = false;
        psi.RedirectStandardOutput = true;
        return psi;
    }

    private static async Task<IReadOnlyList<Process>> WaitForDescendants(Process root)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(1);
        while (DateTime.UtcNow < deadline)
        {
            var descendants = ProcessTree.Descendants(root);
            if (descendants.Count > 0)
            {
                return descendants;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        }
        throw new InvalidOperationException("The parent process never started its child.");
    }
}
