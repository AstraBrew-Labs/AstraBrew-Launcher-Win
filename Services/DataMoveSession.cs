using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AstraBrew_Launcher.Services;

// 主窗口 → 独立进度窗口 → 无窗口搬运进程。只有最后一步会改文件和 HKCU。
internal static class DataMoveSession
{
    internal static bool IsWorker(string[] args) => args is [_, "--data-root-move", _, _, "--update-token", _, "--lang", "zh-CN" or "en-US"];

    internal static async Task<bool> HandOffAsync(string source, string destination)
    {
        IOException Unavailable() => new(L.Get("Settings.Migration.Updater.Hint"));
        if (Environment.ProcessPath is not string exe) throw Unavailable();
        string staging = Directory.CreateDirectory(Path.Combine(AppPaths.TempRoot, "migration")).FullName;
        string updater = LauncherUpdateService.TryPrepareUpdater(staging) ?? throw Unavailable();
        using var identity = WindowsIdentity.GetCurrent();
        string id = Guid.NewGuid().ToString("N");
        string name = @"Local\AstraBrewLauncher.Migration." + id;
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        using var accepted = new EventWaitHandle(false, EventResetMode.ManualReset, name + ".accepted");
        bool elevate = !Elevation.IsElevated && DataDirMigration.NeedsElevation(destination);
        var info = new ProcessStartInfo(updater)
        {
            WorkingDirectory = staging,
            UseShellExecute = elevate,
            Verb = elevate ? "runas" : string.Empty,
            ArgumentList =
            {
                "--protocol", "1", "--mode", "migrate", "--pid", Environment.ProcessId.ToString(),
                "--target", Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), "--exe", exe,
                "--source", source, "--destination", destination, "--handoff", id,
                "--user", identity.User?.Value ?? throw Unavailable(), "--lang", L.CurrentTag,
                "--version", BuildChannelInfo.Version, "--log", Path.Combine(AppPaths.TempRoot, "migration.log"),
            },
        };
        try
        {
            using var process = Process.Start(info) ?? throw Unavailable();
            var clock = Stopwatch.StartNew();
            while (!ready.WaitOne(0))
            {
                if (process.HasExited || clock.Elapsed > TimeSpan.FromSeconds(30)) throw Unavailable();
                await Task.Delay(75);
            }
            // 超时、用户关窗或交接中断都不能让延迟启动的更新器自行搬数据。
            if (process.HasExited || App.MainWindow is not { IsClosing: false }) throw Unavailable();
            accepted.Set();
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; }
    }

    // 仅被持有更新握手的进程调用。stdout 是父子进程间的专用匿名管道，不在数据根下写进度文件。
    internal static int RunWorker(string[] args)
    {
        if (!IsWorker(args) || !Console.IsOutputRedirected) return 2;
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        void Send(string line)
        {
            try { output.WriteLine(line); }
            catch (IOException) { } // 显示窗口意外退出也不能打断搬运或回滚
        }
        try
        {
            string source = args[2], destination = args[3];
            DataDirMigration.Validate(source, destination);
            DataDirMigration.MoveContents(source, destination,
                p => Send(FormattableString.Invariant($"{p.Percent:F2}|{p.Item}")),
                path =>
                {
                    if (!DataDirMigration.IsSame(AppPaths.ReloadRoot(), source))
                        throw new IOException(L.Get("Settings.Migration.OtherWindow.Hint"));
                    AppPaths.WriteRoot(path);
                });
            Send("committed");
            return 0;
        }
        catch (Exception ex)
        {
            Send("error|" + ex.Message.ReplaceLineEndings(" "));
            return 1;
        }
    }
}
