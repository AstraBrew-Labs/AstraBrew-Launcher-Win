using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace AstraBrew_Launcher.Services;

// PM2 在 Windows 上共用 rpc.sock，而非每个 PM2_HOME 一条管道。单凭 pid 文件不能决定关闭谁。
internal static class Pm2Migration
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverPid);

    private static Process? FindDaemon(string home)
    {
        string file = Path.Combine(home, "pm2.pid");
        if (!File.Exists(file) || !int.TryParse(File.ReadAllText(file).Trim(), out int pid) || pid <= 0) return null;
        Process process;
        try { process = Process.GetProcessById(pid); }
        catch (ArgumentException) { return null; }
        try
        {
            // 打开并保留原进程句柄，排除过期 PID 被其它进程重用。
            if (!process.HasExited && process.StartTime.ToUniversalTime() <= File.GetLastWriteTimeUtc(file) &&
                process.ProcessName.Equals("node", StringComparison.OrdinalIgnoreCase)) return process;
        }
        catch (InvalidOperationException) { }
        catch { process.Dispose(); throw; }
        process.Dispose();
        return null;
    }

    private static bool OwnsPipe(Process daemon, string pipeName)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.None,
                System.Security.Principal.TokenImpersonationLevel.Anonymous);
            pipe.Connect(1000);
            return GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint server) && server == daemon.Id && !daemon.HasExited;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { return false; }
    }

    internal static async Task ReleaseAsync(string home, string? node, Func<string, Task<string?>> run, string pipeName = "rpc.sock")
    {
        // jlist 本身会唤起 daemon；TT 单独安装或 PM2 未运行时连查询也不执行。
        using var daemon = FindDaemon(home);
        if (daemon == null) return;
        int pid = daemon.Id;
        IOException Unknown() => new(L.F("Settings.Migration.Pm2Unknown.Hint", pid));
        if (node == null || !DataDirMigration.IsSame(TavernLease.ImagePath(daemon) ?? throw Unknown(), node) ||
            !OwnsPipe(daemon, pipeName)) throw Unknown();

        string? output = await run("jlist").ConfigureAwait(false);
        if (daemon.HasExited) return;
        if (output == null) throw Unknown();
        try
        {
            using var list = System.Text.Json.JsonDocument.Parse(output);
            if (list.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) throw Unknown();
            if (list.RootElement.GetArrayLength() != 0) throw new IOException(L.F("Settings.Migration.Pm2Busy.Hint", pid));
        }
        catch (System.Text.Json.JsonException) { throw Unknown(); }

        using var current = FindDaemon(home);
        if (current?.Id != pid || !OwnsPipe(daemon, pipeName)) throw Unknown();
        RuntimeLog.Info($"data move: releasing idle PM2 daemon pid={pid}");
        if (await run("kill").ConfigureAwait(false) == null && !daemon.HasExited)
            throw new IOException(L.F("Settings.Migration.Pm2Exit.Hint", pid));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await daemon.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw new IOException(L.F("Settings.Migration.Pm2Exit.Hint", pid)); }
    }

    internal static void CheckRootIdle(string root)
    {
        using var daemon = FindDaemon(Path.Combine(root, "pm2"));
        if (daemon != null) throw new IOException(L.F("Settings.Migration.Pm2Exit.Hint", daemon.Id));
        // 其它 Node 任务（包括用户自己开的终端）只提示，不按进程名结束。
        int? busy = null;
        foreach (var process in Process.GetProcessesByName("node"))
        {
            using (process)
            {
                try
                {
                    if (TavernLease.ImagePath(process) is { } image && DataDirMigration.IsNested(image, root) && !process.HasExited)
                        busy = process.Id;
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
            }
        }
        if (busy != null) throw new IOException(L.F("Settings.Migration.NodeBusy.Hint", busy));
    }
}
