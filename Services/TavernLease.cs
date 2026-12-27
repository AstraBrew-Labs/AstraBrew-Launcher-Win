using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Text;

namespace AstraBrew_Launcher.Services;

// An open handle (not a thread-affine mutex) serializes starts, updates and moves across launchers.
internal static class TavernLease
{
    private static string NativeStamp => Path.Combine(AppPaths.LocalRoot, "tauritavern-process.json");
    private static IOException Busy() => new(L.Get("Versions.TT.Busy"));

    internal static IDisposable Enter()
    {
        Directory.CreateDirectory(AppPaths.LocalRoot);
        try { return File.Open(Path.Combine(AppPaths.LocalRoot, "tavern-operation.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw Busy(); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder buffer, ref int size);

    // Process.MainModule may still be null immediately after CreateProcess, before the loader finishes.
    internal static string? ImagePath(Process p)
    {
        if (!OperatingSystem.IsWindows()) return p.MainModule?.FileName;
        int length = 32768;
        var path = new StringBuilder(length);
        return QueryFullProcessImageNameW(p.Handle, 0, path, ref length) ? path.ToString() : null;
    }

    internal static void Record(int? pid, bool native = false, bool required = false)
    {
        if (pid == null) return;
        try
        {
            using var p = Process.GetProcessById(pid.Value);
            var owner = new TauriOwner(p.Id, p.StartTime.ToFileTimeUtc(), ImagePath(p) ?? throw Busy(),
                LauncherSettings.DataLocation == DataLocationMode.Global);
            string stamp = native ? NativeStamp : Path.Combine(AppPaths.LocalRoot, $"sillytavern-{pid}.json");
            TauriFiles.Write(stamp, JsonSerializer.Serialize(owner, TauriJson.Default.TauriOwner));
        }
        catch (Exception e) when (!required) { RuntimeLog.Warn(e.Message); }
    }

    internal static bool Matches(Process process, string path, long started) => !process.HasExited &&
        process.StartTime.ToFileTimeUtc() == started && string.Equals(ImagePath(process), path, StringComparison.OrdinalIgnoreCase);

    private static TauriOwner? Read(string stamp) => File.Exists(stamp)
        ? JsonSerializer.Deserialize(File.ReadAllText(stamp), TauriJson.Default.TauriOwner) : null;

    // Only adopt processes we started. A manual launch of even our own exe still blocks replacement.
    internal static Process? FindTauri()
    {
        Process? process = null;
        try
        {
            var owner = Read(NativeStamp);
            bool dev = File.Exists(TauriData.Current.DevMetadata);
            if (owner == null || !string.Equals(owner.Path, dev ? TauriDevelopment.Shell : TauriData.Current.Exe, StringComparison.OrdinalIgnoreCase)) return null;
            process = Process.GetProcessById(owner.Pid);
            if (Matches(process, owner.Path, owner.Started) && (!dev || TauriDevJob.Owns(process))) return process;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        catch (Exception e) { RuntimeLog.Warn(e.Message); }
        process?.Dispose();
        return null;
    }

    // Never resolve a force-close request by name or by the PID shown in a dialog. In development
    // that PID may belong to a Rust child; the recorded cmd supervisor owns the whole build job.
    internal static void ForceStopTauri(Process root, long started, bool developing)
    {
        using var owner = FindTauri();
        if (owner == null || owner.Id != root.Id ||
            !Matches(root, developing ? TauriDevelopment.Shell : TauriData.Current.Exe, started))
            throw new InvalidOperationException(L.Get("Versions.TT.StopChanged"));
        if (developing) TauriDevJob.Cancel(root);
        else root.Kill(entireProcessTree: true);
    }

    internal static bool TauriRunning
    {
        get
        {
            bool found = false;
            var data = TauriData.Current;
            if (File.Exists(data.DevMetadata))
            {
                using var supervisor = FindTauri();
                if (supervisor != null) return true;
            }
            foreach (var p in Process.GetProcessesByName("TauriTavern"))
            {
                using (p)
                {
                    try
                    {
                        string? exe = ImagePath(p);
                        found |= string.Equals(exe, data.Exe, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(exe, data.DebugExe, StringComparison.OrdinalIgnoreCase);
                    }
                    catch (Exception e) { RuntimeLog.Warn(e.Message); }
                }
            }
            return found;
        }
    }

    internal static void CheckIdle() => CheckIdle(true, false);
    internal static void CheckIdle(bool shared, bool launching)
    {
        if (TauriRunning) throw Busy();
        if (!Directory.Exists(AppPaths.LocalRoot)) return;
        foreach (string stamp in Directory.EnumerateFiles(AppPaths.LocalRoot, "sillytavern-*.json"))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(stamp)["sillytavern-".Length..], out int pid)) continue;
            var owner = Read(stamp);
            if (owner == null || pid != owner.Pid) continue;
            try
            {
                using var process = Process.GetProcessById(pid);
                if (Matches(process, owner.Path, owner.Started))
                {
                    if (!launching || (owner.Shared && shared)) throw Busy();
                    continue;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            File.Delete(stamp);
        }
    }
}
