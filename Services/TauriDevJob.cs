using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AstraBrew_Launcher.Services;

// Keep the pnpm supervisor alive through Rust rebuilds. Membership, not a process name, identifies its window.
// The job deliberately has no KILL_ON_JOB_CLOSE flag: a background session outlives the launcher.
internal static class TauriDevJob
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr security, string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle OpenJobObjectW(uint access, bool inherit, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsProcessInJob(IntPtr process, SafeFileHandle job, out bool member);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint status);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DuplicateHandle(IntPtr sourceProcess, SafeFileHandle source, IntPtr destinationProcess,
        out IntPtr destination, uint access, bool inherit, uint options);

    private static string Name(Process p) => $@"Local\AstraBrew.TT.{p.Id}.{p.StartTime.ToFileTimeUtc()}";
    private static bool Member(Process p, SafeFileHandle job) => !job.IsInvalid && IsProcessInJob(p.Handle, job, out bool member) && member;
    internal static bool Owns(Process p)
    {
        using var job = OpenJobObjectW(4, false, Name(p));
        return Member(p, job);
    }
    internal static Process Start(ProcessStartInfo info)
    {
        var p = Process.Start(info) ?? throw new IOException(L.Get("Shell.CannotStart"));
        try
        {
            using var job = CreateJobObjectW(IntPtr.Zero, Name(p));
            if (job.IsInvalid || Marshal.GetLastWin32Error() == 183 || !AssignProcessToJobObject(job, p.Handle)) throw new Win32Exception();
            // A named job vanishes from the namespace when its last handle closes. Give cmd a
            // query-only handle for its lifetime so a different launcher can open the job later.
            if (!DuplicateHandle(new IntPtr(-1), job, p.Handle, out _, 4, false, 0)) throw new Win32Exception();
            // The cmd wrapper waits for this line before starting pnpm, so even its first child belongs to the job.
            TavernLease.Record(p.Id, native: true, required: true);
            p.StandardInput.WriteLine("go");
            p.StandardInput.Close();
            return p;
        }
        catch
        {
            try { if (!p.HasExited) p.Kill(true); } finally { p.Dispose(); }
            throw;
        }
    }
    internal static void Cancel(Process root)
    {
        using var job = OpenJobObjectW(4 | 8, false, Name(root));
        if (!Member(root, job) || !TerminateJobObject(job, 1)) throw new Win32Exception();
    }
    internal static Process? Window(Process root, string exe)
    {
        using var job = OpenJobObjectW(4, false, Name(root));
        if (!Member(root, job)) return null;
        Process? result = null;
        foreach (var child in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
        {
            try
            {
                if (result == null && Member(child, job) && string.Equals(TavernLease.ImagePath(child), exe, StringComparison.OrdinalIgnoreCase))
                    result = child;
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
            if (result != child) child.Dispose();
        }
        return result;
    }
}
