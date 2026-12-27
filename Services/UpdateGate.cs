using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace AstraBrew_Launcher.Services;

/// <summary>
/// 「正在更新」闸门。
///
/// 更新器（独立进程）在工作期间持有一个命名互斥量；启动器启动时先问一句：
/// · 没人持有 → 正常启动；
/// · 有人持有、但自己没带更新器发的 token → 说明是用户手动双击（或深链唤起），
///   弹一句「正在更新，请稍候」然后退出，绝不和更新器抢文件；
/// · 有人持有、且带着 token → 这就是更新器自己拉起的新版本，放行，
///   并在主窗口显示后通知更新器「我起来了，你可以关窗了」。
///
/// 还要防一种更糟的情况：更新器崩溃了，互斥量却没释放（句柄泄漏）。
/// 那种情况下用户会永远打不开启动器——所以额外看一眼更新窗口在不在，
/// 不在就放行：宁可多开一个窗口，也不能把人锁在门外。
/// </summary>
internal static class UpdateGate
{
    /// <summary>与 installer/Updater/Handshake.cs 里的名字必须一致。</summary>
    private const string MutexName = @"Local\AstraBrewLauncher.Updating";

    private const string ReadyPrefix = @"Local\AstraBrewLauncher.UpdateReady.";

    private const string TokenArg = "--update-token";

    /// <summary>更新器的窗口类名（RegisterClassExW 里注册的那个）。</summary>
    private const string UpdaterWindowClass = "AstraBrewUpdaterWindow";

    public enum GateState
    {
        /// <summary>正常启动。</summary>
        Normal,

        /// <summary>更新进行中，且不是更新器拉起的：提示后退出。</summary>
        Blocked,

        /// <summary>更新器拉起的新版本：放行，并记住 token 以便回报「就绪」。</summary>
        Authorized,
    }

    public readonly record struct GateResult(GateState State, string? Token = null);

    public static GateResult Inspect(string[] args)
    {
        if (!IsUpdating)
        {
            return new GateResult(GateState.Normal);
        }

        string? token = FindToken(args);

        if (token is null)
        {
            // 互斥量在、窗口不在：多半是更新器崩了没释放。给一次确认机会再放行。
            if (!UpdaterWindowExists())
            {
                Thread.Sleep(1500);

                if (!UpdaterWindowExists())
                {
                    RuntimeLog.Info("update gate: mutex alive but no updater window; allowing start");
                    return new GateResult(GateState.Normal);
                }
            }

            return new GateResult(GateState.Blocked);
        }

        // 更新器拉起的：token 对应的事件必须还在，否则不能让伪造或过期的 token 绕过迁移锁
        return ReadyEventExists(token)
            ? new GateResult(GateState.Authorized, token)
            : new GateResult(GateState.Blocked);
    }

    /// <summary>更新器是否正在工作。</summary>
    public static bool IsUpdating
    {
        get
        {
            try
            {
                if (!Mutex.TryOpenExisting(MutexName, out Mutex? mutex))
                {
                    return false;
                }

                mutex.Dispose();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>提示「正在更新」并退出。用 User32 的 MessageBox：此时还没有 XAML 窗口可依附。</summary>
    public static void ShowBusyAndExit()
    {
        try
        {
            MessageBoxW(
                IntPtr.Zero,
                System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh"
                    ? "启动器正在更新或迁移数据，请稍候。完成后会自动打开启动器。"
                    : "An update or data move is in progress. The launcher will reopen automatically.",
                "AstraBrew Launcher",
                MB_OK | MB_ICONINFORMATION | MB_SETFOREGROUND | MB_TOPMOST);
        }
        catch
        {
            // 弹不出来也不能继续启动
        }

        Environment.Exit(0);
    }

    /// <summary>告诉更新器「新版本的主窗口已经显示」，它可以收工关窗了。</summary>
    public static void SignalReady(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return;
        }

        try
        {
            using EventWaitHandle ready = EventWaitHandle.OpenExisting(ReadyPrefix + token);
            ready.Set();
        }
        catch
        {
            // 更新器等超时已经退出：无所谓
        }
    }

    private static bool ReadyEventExists(string token)
    {
        try
        {
            using EventWaitHandle ready = EventWaitHandle.OpenExisting(ReadyPrefix + token);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool UpdaterWindowExists() => FindWindowW(UpdaterWindowClass, null) != IntPtr.Zero;

    private static string? FindToken(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], TokenArg, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private const uint MB_OK = 0x0;
    private const uint MB_ICONINFORMATION = 0x40;
    private const uint MB_SETFOREGROUND = 0x10000;
    private const uint MB_TOPMOST = 0x40000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string? windowName);
}
