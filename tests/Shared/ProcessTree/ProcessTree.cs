// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Daml.Codegen.Tests.Shared;

/// <summary>
/// Kills a process tree and waits until every process in it has exited.
/// <see cref="Process.Kill(bool)"/> returns before the descendants are gone, and on Windows a
/// descendant still exiting holds its executable and libraries open, so deleting their folder fails.
/// </summary>
internal static class ProcessTree
{
    internal static async Task KillAndWaitForExitAsync(Process root, CancellationToken cancellationToken)
    {
        var descendants = Descendants(root);
        try
        {
            root.Kill(entireProcessTree: true);
            await root.WaitForExitAsync(cancellationToken);
            foreach (var descendant in descendants)
            {
                await descendant.WaitForExitAsync(cancellationToken);
            }
        }
        finally
        {
            foreach (var descendant in descendants)
            {
                descendant.Dispose();
            }
        }
    }

    internal static IReadOnlyList<Process> Descendants(Process root)
    {
        var parentIds = OperatingSystem.IsWindows() ? WindowsParentIds() : PosixParentIds();
        var tree = new HashSet<int> { root.Id };
        bool grew;
        do
        {
            grew = false;
            foreach (var (processId, parentId) in parentIds)
            {
                if (tree.Contains(parentId) && tree.Add(processId))
                {
                    grew = true;
                }
            }
        }
        while (grew);

        tree.Remove(root.Id);
        return tree.Select(RunningProcessOrNull).OfType<Process>().ToList();
    }

    private static Process? RunningProcessOrNull(int processId)
    {
        try
        {
            return Process.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static Dictionary<int, int> PosixParentIds()
    {
        var psi = new ProcessStartInfo("ps", ["-A", "-o", "pid=", "-o", "ppid="])
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        using var ps = Process.Start(psi)!;
        var output = ps.StandardOutput.ReadToEnd();
        ps.WaitForExit();
        return output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(fields => fields.Length == 2)
            .ToDictionary(
                fields => int.Parse(fields[0], CultureInfo.InvariantCulture),
                fields => int.Parse(fields[1], CultureInfo.InvariantCulture));
    }

    private static Dictionary<int, int> WindowsParentIds()
    {
        var parentIds = new Dictionary<int, int>();
        var snapshot = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.SnapshotProcesses, 0);
        if (snapshot == NativeMethods.InvalidHandle)
        {
            throw new InvalidOperationException($"CreateToolhelp32Snapshot failed with error {Marshal.GetLastPInvokeError()}.");
        }
        try
        {
            var entry = new NativeMethods.ProcessEntry32 { Size = (uint)Marshal.SizeOf<NativeMethods.ProcessEntry32>() };
            for (var more = NativeMethods.Process32FirstW(snapshot, ref entry); more; more = NativeMethods.Process32NextW(snapshot, ref entry))
            {
                parentIds[(int)entry.ProcessId] = (int)entry.ParentProcessId;
            }
        }
        finally
        {
            NativeMethods.CloseHandle(snapshot);
        }
        return parentIds;
    }

    private static class NativeMethods
    {
        internal const uint SnapshotProcesses = 0x00000002;

        internal static readonly IntPtr InvalidHandle = new(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct ProcessEntry32
        {
            internal uint Size;
            internal uint Usage;
            internal uint ProcessId;
            internal IntPtr DefaultHeapId;
            internal uint ModuleId;
            internal uint Threads;
            internal uint ParentProcessId;
            internal int PriorityClassBase;
            internal uint Flags;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            internal string ExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry32 entry);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry32 entry);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr handle);
    }
}
