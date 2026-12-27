using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace AstraBrewUpdater;

internal static class MigrationMode
{
    internal static async Task RunAsync(UpdaterArgs args, Text text, string token, IProgressSink ui,
        TimeSpan exitTimeout, CancellationToken cancellation)
    {
        // 先固定旧进程句柄，再通知它可以正常关闭。交接未确认时绝不搬文件。
        using var launcher = Process.GetProcessById(args.Pid);
        if (!string.Equals(launcher.MainModule?.FileName, args.Exe, StringComparison.OrdinalIgnoreCase))
            throw new UpdateException(text.ErrGeneric, "launcher path mismatch");
        string name = @"Local\AstraBrewLauncher.Migration." + args.Handoff;
        using var ready = EventWaitHandle.OpenExisting(name);
        using var accepted = EventWaitHandle.OpenExisting(name + ".accepted");
        ready.Set();
        if (!accepted.WaitOne(TimeSpan.FromSeconds(15)))
            throw new UpdateException(text.ErrGeneric, "handoff not acknowledged");
        try { await launcher.WaitForExitAsync(cancellation).WaitAsync(exitTimeout, cancellation); }
        catch (TimeoutException) { throw new UpdateException(text.ErrTimeout, "launcher did not exit"); }

        Log.Info("launcher exited; starting migration worker");
        ui.Stage(text.Preparing, 10);
        // 用原程序的无窗口入口复用跨盘回滚、TT 联接及配置处理，不在更新器中维护另一套文件操作。
        using var worker = Process.Start(new ProcessStartInfo(args.Exe)
        {
            WorkingDirectory = args.Target,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { "--data-root-move", args.Source, args.Destination, "--update-token", token, "--lang", args.Chinese ? "zh-CN" : "en-US" },
        }) ?? throw new UpdateException(text.ErrGeneric, "cannot start migration worker");

        bool committed = false;
        string? error = null;
        // 启动搬运后不再取消等待；旧位置可能正在回滚，不能让用户在此时打开另一份启动器。
        try
        {
            while (await worker.StandardOutput.ReadLineAsync() is string line)
            {
                int bar = line.IndexOf('|');
                if (line == "committed") committed = true;
                else if (line.StartsWith("error|", StringComparison.Ordinal)) error = line[6..];
                else if (bar > 0 &&
                    double.TryParse(line.AsSpan(0, bar), NumberStyles.Float, CultureInfo.InvariantCulture, out double p) && p is >= 0 and <= 100)
                {
                    string item = line[(bar + 1)..];
                    string stage = p == 100 ? (args.Chinese ? "正在完成迁移…" : "Finishing the move…")
                        : (args.Chinese ? "正在迁移：" : "Moving: ") + item;
                    ui.Stage(stage, 10 + p * 0.78);
                }
            }
        }
        finally { await worker.WaitForExitAsync(); }
        if (worker.ExitCode != 0 || !committed)
            throw new UpdateException(error ?? text.ErrGeneric, $"migration worker exit={worker.ExitCode}, committed={committed}: {error}");
        Log.Info("data root committed; reopening launcher");
    }
}
