using System.Threading.Tasks;
using AstraBrew_Launcher.Services;
using AstraBrew_Launcher.Views.Onboarding;
using Microsoft.UI.Xaml;

namespace AstraBrew_Launcher.Views;

internal static class TauriInstallDialog
{
    internal static async Task ShowAsync(XamlRoot root, TauriRelease? release, bool setup = false, bool development = false)
    {
        var task = development ? new RuntimeTask("TauriTavern", "TauriTavern", L.Get("Versions.TT.Dev.Label"), "\uE943", 1) { Development = true }
            : release == null ? TauriTavernInstaller.WebViewTask : new RuntimeTask("TauriTavern", "TauriTavern", release.Label, "\uE7F4", 1) { Release = release };
        var result = await InstallTaskDialog.ShowAsync(root, [task], note: L.Get(development ? "Versions.TT.Dev.Tools" : "Versions.TT.Desktop"));
        TavernInstances.ReloadTauri();
        if (result?.Success == true && (development || release != null) && (setup || !TavernInstances.Current.IsInstalled)) TavernInstances.Use(TavernInstances.Tauri);
        AppReadiness.RefreshLocal();
    }
}
