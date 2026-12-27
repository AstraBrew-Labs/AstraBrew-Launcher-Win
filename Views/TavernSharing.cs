using System;
using System.Threading;
using System.Threading.Tasks;
using AstraBrew_Launcher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AstraBrew_Launcher.Views;

// The same consent and backup gate protects first launch and first access from a resource editor.
internal static class TavernSharing
{
    private static bool _busy;
    internal static bool NeedsPreparation => LauncherSettings.DataLocation == DataLocationMode.Global &&
        (NeedsConsent || !SharedTavernData.Current.Attached(TavernInstances.Current.Engine));
    private static bool NeedsConsent => TavernInstances.IsTauri &&
        LauncherSettings.DataLocation == DataLocationMode.Global && !TauriData.Current.BackedUp;

    internal static async Task<bool> PrepareLaunchAsync(XamlRoot root)
    {
        while (TavernInstances.IsTauri)
        {
            // A managed background process is reattached by LaunchEngineAsync, not a conflict.
            using (var existing = TavernLease.FindTauri())
                if (existing != null) return true;
            if (TauriWindows.Conflict() is not { } message) return await PrepareAsync(root);
            RuntimeLog.Warn(message);
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                Title = L.Get("Versions.TT.OtherTitle"),
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
                PrimaryButtonText = L.Get("Dashboard.Action.RetryStart"),
                CloseButtonText = L.Get("Versions.TT.Cancel")
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
        }
        return false;
    }

    internal static async Task<bool> PrepareAsync(XamlRoot root, bool onboarding = false)
    {
        if (_busy) return false;
        var instance = TavernInstances.Current;
        _busy = true;
        try
        {
            if (!onboarding && !NeedsPreparation) return true;
            if (NeedsConsent)
            {
                var confirm = new ContentDialog
                {
                    XamlRoot = root,
                    Title = L.Get("Versions.TT.First"),
                    Content = L.Get("Versions.TT.Sharing"),
                    PrimaryButtonText = L.Get("Versions.TT.Backup"),
                    SecondaryButtonText = L.Get("Versions.TT.Isolated"),
                    CloseButtonText = L.Get("Versions.TT.Cancel")
                };
                var answer = await confirm.ShowAsync();
                if (answer == ContentDialogResult.None || !TavernInstances.IsTauri || TavernLease.TauriRunning) return false;
                if (answer == ContentDialogResult.Secondary) LauncherSettings.SetTauriLocation(DataLocationMode.CurrentInstance);
            }
            using var cancel = new CancellationTokenSource();
            var progress = new ContentDialog
            {
                XamlRoot = root,
                Title = L.Get("Versions.TT.Prepare"),
                Content = new ProgressBar { IsIndeterminate = true },
                CloseButtonText = L.Get("Versions.TT.Cancel")
            };
            bool finished = false;
            progress.Closing += (_, args) =>
            {
                if (finished) return;
                args.Cancel = true;
                cancel.Cancel();
            };
            var shown = progress.ShowAsync();
            try
            {
                using var lease = TavernLease.Enter();
                TavernRuntime.CheckDataIdle(cancel.Token);
                bool shared = LauncherSettings.DataLocation == DataLocationMode.Global;
                await Task.Run(() =>
                {
                    if (instance.IsTauri) TauriData.Current.Prepare(shared, cancel.Token);
                    else if (shared) SharedTavernData.Current.Prepare(instance.Engine, cancel.Token);
                });
                LibraryCache.Invalidate();
                TavernMetricsService.Invalidate();
                return !cancel.IsCancellationRequested && instance == TavernInstances.Current;
            }
            finally
            {
                finished = true;
                progress.Hide();
                await shown;
            }
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception e) { AppNotify.Error(L.Get("Versions.TT.Prepare"), e.Message); return false; }
        finally { _busy = false; }
    }
}
