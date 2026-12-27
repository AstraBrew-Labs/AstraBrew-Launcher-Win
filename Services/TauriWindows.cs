using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AstraBrew_Launcher.Services;

internal static class TauriWindows
{
    // tauri-plugin-single-instance uses the app identifier, not the path or data root.
    // Its forwarding window survives in the tray. It is evidence of a conflict, NEVER of ownership.
    private const string AppId = "com.tauritavern.client";
    private const string MainClass = "Tauri Window";

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string windowClass, string? title);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    internal static int? SingletonPid(string windowClass = AppId + "-sic", string title = AppId + "-siw")
    {
        var window = FindWindowExW(IntPtr.Zero, IntPtr.Zero, windowClass, title);
        return window != IntPtr.Zero && GetWindowThreadProcessId(window, out int pid) != 0 && pid > 0 ? pid : null;
    }

    internal static string? Conflict()
    {
        if (SingletonPid() is not int pid) return null;
        string? path = null;
        try
        {
            using var p = Process.GetProcessById(pid);
            path = TavernLease.ImagePath(p);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
        if (SingletonPid() != pid) return null;
        return L.F("Versions.TT.OtherInstance", pid, path ?? "TauriTavern");
    }

    // Process.MainWindowHandle may be the plugin's transparent forwarding window or Tao's
    // event target. Find the WebView host even when hidden, preferring it over OAuth popups.
    internal static IntPtr FindMain(Process p)
    {
        var main = FindOwned(p, MainClass, "TauriTavern");
        return main != IntPtr.Zero ? main : FindOwned(p, MainClass, null);
    }

    internal static IntPtr FindOwned(Process p, string windowClass, string? title)
    {
        IntPtr window = IntPtr.Zero;
        while ((window = FindWindowExW(IntPtr.Zero, window, windowClass, title)) != IntPtr.Zero)
        {
            if (GetWindowThreadProcessId(window, out int pid) != 0 && pid == p.Id && !p.HasExited) return window;
        }
        return IntPtr.Zero;
    }

    internal static void RequestClose(Process? process)
    {
        if (process == null) return;
        var window = FindMain(process);
        const uint WM_CLOSE = 0x0010;
        if (window != IntPtr.Zero) PostMessageW(window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }
}
