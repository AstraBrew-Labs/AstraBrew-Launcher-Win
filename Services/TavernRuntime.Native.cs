using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace AstraBrew_Launcher.Services;

public static partial class TavernRuntime
{
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    private static long _nativeStart;
    private static bool _developing;
    private static Process? _devWindow;
    private static bool NativeOwner(Process p) => TavernLease.Matches(p, _developing ? TauriDevelopment.Shell : TauriData.Current.Exe, _nativeStart)
        && (!_developing || TauriDevJob.Owns(p));
    private static readonly CancellationTokenSource Closing = new();
    internal static void CancelNativeStart() => Closing.Cancel();
    internal static void OpenNative()
    {
        try
        {
            var root = _process;
            if (root == null || !_state.Native || !NativeOwner(root)) return;
            var p = LiveProcess;
            if (p == null || p.HasExited) return;
            var window = TauriWindows.FindMain(p);
            if (window == IntPtr.Zero) return;
            ShowWindowAsync(window, 9);
            SetForegroundWindow(window);
        }
        catch (Exception e) { AppNotify.Warning("TauriTavern", e.Message); }
    }

    private static async Task LaunchEngineAsync()
    {
        using var lease = TavernLease.Enter();
        if (!TavernInstances.IsTauri)
        {
            if (TavernLease.TauriRunning) throw new IOException(L.Get("Versions.TT.Busy"));
            await StartCoreAsync().ConfigureAwait(false);
            return;
        }
        if (TavernLease.FindTauri() is { } existing) { TrackNative(existing, true); return; }
        if (TauriWindows.Conflict() is { } conflict) throw new IOException(conflict);
        var token = Closing.Token;
        CheckDataIdle(token);
        var data = TauriData.Current;
        var dev = data.Checkout;
        using var installed = dev == null ? File.Open(data.Exe, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
        if (dev != null) TauriDevelopment.Validate(data, dev);
        else if (TauriTavernInstaller.Installed?.Release.Verify(data.Exe) != true) throw new InvalidDataException(L.Get("Versions.TT.Invalid"));
        if (RuntimeProbe.DetectWebView2() == null)
        {
            Stage("Versions.TT.WebInstall");
            var result = await TauriTavernInstaller.RunAsync(null, new Progress<InstallProgress>(p => AddLog(TavernLogKind.Info, p.Message)), token);
            if (!result.Success) throw new IOException(result.Message);
        }
        Stage("Versions.TT.Prepare");
        AddLogKey(TavernLogKind.System, "Versions.TT.Prepare");
        bool shared = LauncherSettings.DataLocation == DataLocationMode.Global;
        data.Prepare(shared, token);
        LibraryCache.Invalidate();
        TavernMetricsService.Invalidate();
        // Runtime installation and a first backup can take long enough for another TT to start.
        if (TauriWindows.Conflict() is { } other) throw new IOException(other);
        Stage("Versions.TT.Window");
        token.ThrowIfCancellationRequested();
        ProcessStartInfo start;
        if (dev != null)
        {
            Stage("Versions.TT.Dev.Build");
            string logs = Path.Combine(data.DebugDir, "logs");
            data.CheckParents(logs);
            Directory.CreateDirectory(logs);
            if (new FileInfo(Path.Combine(logs, "pnpm.log")).LinkTarget != null || new FileInfo(data.DebugExe).LinkTarget != null)
                throw new IOException(L.F("Versions.TT.Conflict", logs));
            start = TauriDevelopment.Pnpm(data, dev.DirectoryPath, true);
        }
        else
        {
            start = new ProcessStartInfo(data.Exe) { WorkingDirectory = data.ProgramDir, UseShellExecute = false };
            start.Environment["TAURITAVERN_RUNTIME_MODE"] = "portable";
        }
        switch (TauriProxy.Apply(data, shared, start))
        {
            case TauriProxy.Result.Applied: AddLogKey(TavernLogKind.System, "Versions.TT.Proxy.Applied"); break;
            case TauriProxy.Result.Cleared: AddLogKey(TavernLogKind.System, "Versions.TT.Proxy.Cleared"); break;
            case TauriProxy.Result.Automatic: AddLogKey(TavernLogKind.Warning, "Versions.TT.Proxy.Automatic"); break;
        }
        token.ThrowIfCancellationRequested();
        if (dev != null) AddLog(TavernLogKind.System, "$ pnpm run tauri:dev");
        var process = dev != null ? TauriDevJob.Start(start) : Process.Start(start);
        TrackNative(process ?? throw new IOException(L.Get("Shell.CannotStart")), false);
    }

    internal static void CheckDataIdle(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool shared = LauncherSettings.DataLocation == DataLocationMode.Global;
        TavernLease.CheckIdle(shared, launching: true);
        // A background ST process may have been restarted by an existing daemon under a new PID.
        if (shared && Pm2Service.HasActiveTavern())
            throw new IOException(L.Get("Versions.TT.Busy"));
    }

    private static void TrackNative(Process process, bool adopted)
    {
        var start = process.StartTime;
        bool developing = File.Exists(TauriData.Current.DevMetadata);
        if (!adopted && !developing) TavernLease.Record(process.Id, native: true);
        lock (Gate)
        {
            _developing = developing;
            _process = process;
            _nativeStart = start.ToFileTimeUtc();
            _state = new(TavernRunState.Starting, process.Id, 0, "", TavernInstances.Tauri.KernelLabel, null, start, null)
            { Native = true, ModeKey = "Set.Mode.Desktop", EnvKey = _developing ? "Versions.TT.Dev.Build" : "Versions.TT.Native" };
            _stopRequested = false;
        }
        AddLogKey(TavernLogKind.System, adopted ? "Versions.TT.Adopt" : "Versions.TT.Launched", process.Id);
        if (adopted) ActivityLog.Record(ActivityCategory.Service, L.F("Versions.TT.Adopt", process.Id));
        Raise();
        _ = Task.Run(() => MonitorNativeAsync(process));
    }

    private static async Task MonitorNativeAsync(Process process)
    {
        string? file = null;
        long offset = 0;
        DateTime created = default;
        int code = -1;
        long waitingSince = Stopwatch.GetTimestamp();
        bool warned = false, hadWindow = false;
        try
        {
            // Also drain the final partial log after a fast build failure.
            while (true)
            {
                bool exited = process.HasExited;
                try
                {
                    if (!exited && _developing && _state.State != TavernRunState.Stopping && (_devWindow == null || _devWindow.HasExited))
                    {
                        var child = TauriDevJob.Window(process, TauriData.Current.DebugExe);
                        bool changed;
                        lock (Gate)
                        {
                            if (_process != process) { child?.Dispose(); return; }
                            changed = child != null || _devWindow != null;
                            _devWindow?.Dispose();
                            _devWindow = child;
                            if (changed && _state.State != TavernRunState.Stopping)
                                _state = _state with { State = TavernRunState.Starting, Pid = child?.Id ?? process.Id };
                        }
                        if (changed) Raise();
                    }
                    var window = exited ? null : _developing ? _devWindow : process;
                    if (_state.State == TavernRunState.Starting && window != null && TauriWindows.FindMain(window) != IntPtr.Zero)
                    {
                        hadWindow = true;
                        lock (Gate)
                        {
                            if (_state.State == TavernRunState.Starting)
                                _state = _state with { State = TavernRunState.Running, EnvKey = "Versions.TT.Native", StartupSeconds = Stopwatch.GetElapsedTime(_startTicks).TotalSeconds };
                        }
                        AddLogKey(TavernLogKind.System, "Versions.TT.WindowReady", window.Id, TauriData.Current.Active);
                        Raise();
                    }
                    if (!exited && !_developing && !warned && _state.State == TavernRunState.Starting && Stopwatch.GetElapsedTime(waitingSince) > ReadyTimeout)
                    {
                        warned = true;
                        AddLogKey(TavernLogKind.Warning, "Versions.TT.SlowWindow");
                        AppNotify.Warning("TauriTavern", L.Get("Versions.TT.SlowWindow"));
                    }
                    var logs = new DirectoryInfo(Path.Combine(TauriData.Current.RuntimeDir, "logs"));
                    var latest = logs.Exists && logs.LinkTarget == null ? logs.EnumerateFiles(_developing ? "pnpm.log" : "tauritavern.log*").Where(f => f.LinkTarget == null).MaxBy(f => f.LastWriteTimeUtc) : null;
                    if (latest != null)
                    {
                        if (latest.FullName != file || latest.CreationTimeUtc != created || latest.Length < offset)
                        {
                            file = latest.FullName; created = latest.CreationTimeUtc; offset = Math.Max(0, latest.Length - 32768);
                        }
                        if (latest.Length > offset)
                        {
                            using var input = File.Open(file!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                            input.Position = offset;
                            byte[] bytes = new byte[65536];
                            int n = await input.ReadAsync(bytes);
                            int end = n == 0 ? 0 : Array.LastIndexOf(bytes, (byte)10, n - 1, n) + 1;
                            if (exited || (end == 0 && n == bytes.Length)) end = n;
                            if (end > 0)
                            {
                                foreach (var line in System.Text.Encoding.UTF8.GetString(bytes, 0, end).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                                    AddLog(TavernLogKind.Info, line.TrimEnd());
                                offset += end;
                            }
                        }
                    }
                }
                catch (Exception ex) { RuntimeLog.Warn(ex.Message); }
                if (exited) break;
                await Task.Delay(_state.IsRunning ? 900 : 200);
            }
            code = process.ExitCode;
        }
        catch (Exception ex) { RuntimeLog.Warn(ex.Message); }
        // A simultaneous external launch can win TT's singleton race even after the last check.
        string? earlyExit = hadWindow ? null : TauriWindows.Conflict() ?? (code == 0 ? L.Get("Versions.TT.NoWindow") : null);
        string? error;
        lock (Gate)
        {
            if (_process != process) return;
            _devWindow?.Dispose();
            _devWindow = null;
            _developing = false;
            _process = null;
            bool ok = (code == 0 && hadWindow) || _stopRequested;
            error = ok ? null : earlyExit ?? L.F("Versions.TT.Exit", code);
            _state = _state with
            {
                State = ok ? TavernRunState.Stopped : TavernRunState.Failed,
                Pid = null,
                StartedAt = null,
                Error = error
            };
            _stopRequested = false;
        }
        process.Dispose();
        AddLogKey(error == null ? TavernLogKind.System : TavernLogKind.Error, "Versions.TT.Exit", code);
        if (error != null && earlyExit != null)
        {
            AddLog(TavernLogKind.Error, error);
            AppNotify.Error(L.Get("Run.StartFail.Title"), error);
        }
        ActivityLog.Record(ActivityCategory.Service, error ?? L.F("Versions.TT.Exit", code));
        Raise();
    }

    // A confirmation applies to one snapshot only. A rebuild or a relaunch invalidates it.
    internal static async Task<bool> StopNativeAsync(TavernProcessState expected, bool force)
    {
        Process process;
        bool developing;
        long started;
        lock (Gate)
        {
            if (!expected.Native || !ReferenceEquals(_state, expected) || !CanRequestStop || _process == null) return false;
            process = _process;
            developing = _developing;
            started = _nativeStart;
            _stopRequested = true;
            _state = expected with { State = TavernRunState.Stopping };
        }
        Raise();
        string key = force ? "Versions.TT.ForceLog" : "Run.Log.Stopping";
        AddLogKey(force ? TavernLogKind.Warning : TavernLogKind.System, key, expected.Pid);
        ActivityLog.Record(ActivityCategory.Service, L.F(key, expected.Pid));
        string? failure = null;
        try
        {
            if (force)
            {
                await Task.Run(() => TavernLease.ForceStopTauri(process, started, developing)).ConfigureAwait(false);
            }
            else if (NativeOwner(process))
            {
                if (developing)
                {
                    using var window = TauriDevJob.Window(process, TauriData.Current.DebugExe);
                    if (window == null && expected.State == TavernRunState.Starting) TauriDevJob.Cancel(process);
                    else TauriWindows.RequestClose(window);
                }
                else TauriWindows.RequestClose(process);
            }
            // The monitor drains logs, releases ownership and publishes Stopped before a restart.
            for (int i = 0; i < (force ? 100 : 50) && process == _process; i++)
                await Task.Delay(100).ConfigureAwait(false);
        }
        catch (Exception e) { failure = e.Message; RuntimeLog.Warn(e.Message); }
        lock (Gate)
        {
            if (_process != process) return _state.State == TavernRunState.Stopped;
            _stopRequested = false;
            _state = expected;
        }
        Raise();
        string message = failure ?? L.Get(force ? "Versions.TT.ForceFailed" : "Versions.TT.Close");
        AddLog(TavernLogKind.Warning, message);
        if (force) AppNotify.Error("TauriTavern", message);
        return false;
    }
}
