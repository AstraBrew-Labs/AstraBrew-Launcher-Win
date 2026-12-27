using System;
using System.Threading.Tasks;
using AstraBrew_Launcher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AstraBrew_Launcher.Views;

// One confirmation flow for dashboard and console. Restart first tries a normal close.
internal static class TauriStopDialog
{
    internal static async Task<bool> ShowAsync(XamlRoot root, bool forceOnly = false, bool restart = false)
    {
        var target = TavernRuntime.State;
        var host = App.MainWindow;
        if (host == null || !target.Native || !TavernRuntime.CanRequestStop) return false;
        try
        {
            if (!forceOnly && !restart)
            {
                var choice = Dialog(root, "Versions.TT.StopTitle",
                    L.Get(TauriTavernInstaller.Development != null ? "Versions.TT.Dev.Stop" : "Versions.TT.Stop"),
                    "Versions.TT.NormalAction");
                choice.SecondaryButtonText = L.Get("Versions.TT.ForceAction");
                choice.SecondaryButtonStyle = DangerStyle;
                var result = await choice.ShowAsync();
                if (result == ContentDialogResult.None || !ReferenceEquals(target, TavernRuntime.State)) return false;
                forceOnly = result == ContentDialogResult.Secondary;
            }
            if (!forceOnly && await TavernRuntime.StopNativeAsync(target, false)) return true;
            if (host.IsClosing || host != App.MainWindow || !ReferenceEquals(target, TavernRuntime.State)) return false;
            var confirm = Dialog(root, forceOnly ? "Versions.TT.ForceTitle" : "Versions.TT.StillRunning",
                L.F("Versions.TT.ForceBody", target.Pid), restart ? "Versions.TT.ForceRestart" : "Versions.TT.ForceAction");
            confirm.PrimaryButtonStyle = DangerStyle;
            if (await confirm.ShowAsync() != ContentDialogResult.Primary || host.IsClosing) return false;
            if (!ReferenceEquals(target, TavernRuntime.State))
            {
                AppNotify.Warning("TauriTavern", L.Get("Versions.TT.StopChanged"));
                return false;
            }
            return await TavernRuntime.StopNativeAsync(target, true);
        }
        catch (Exception e)
        {
            RuntimeLog.Warn(e.Message);
            AppNotify.Warning("TauriTavern", e.Message);
            return false;
        }
    }

    private static Style? DangerStyle => Application.Current.Resources.TryGetValue("DangerDialogButtonStyle", out var style)
        ? style as Style : null;

    private static ContentDialog Dialog(XamlRoot root, string title, string body, string primary)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = L.Get(title),
            Content = body,
            PrimaryButtonText = L.Get(primary),
            CloseButtonText = L.Get("Common.Action.Cancel.Content"),
            DefaultButton = ContentDialogButton.Close
        };
        dialog.Resources["ControlCornerRadius"] = new CornerRadius(8);
        return dialog;
    }
}
