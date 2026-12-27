using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AstraBrew_Launcher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace AstraBrew_Launcher.Views;

public sealed partial class VersionPage
{
    // Browsing a built-in engine is deliberately separate from selecting the launch instance.
    private bool _engineChosen, _native, _stStaging, _canary;
    private string? _stTag, _nativeTag, _nativeError;
    private TauriRelease? _installedNative;
    private TauriCheckout? _installedDev;
    private bool _development;
    private string? _devHead, _devRoute;
    private List<TauriRelease> _nativeReleases = new();
    private CancellationTokenSource? _nativeRequest;
    private TavernInstance SelectedBuiltin => _native ? TavernInstances.Tauri : TavernInstances.Builtin;
    private TauriRelease? NativeTarget => (VersionPicker.SelectedItem as ComboBoxItem)?.Tag as TauriRelease;
    private bool NativeBusy => _switching || TavernRuntime.State.Native &&
        (TavernRuntime.State.IsBusy || TavernRuntime.State.HasProcess);

    private void Engine_Checked(object sender, RoutedEventArgs e)
    {
        if (EngineFooter is null || _switching) return;
        _native = ReferenceEquals(sender, TauriEngine);
        _nativeRequest?.Cancel();
        _nativeError = null;
        SwitchProgressPanel.Visibility = Visibility.Collapsed;
        ApplyLocalizedChrome();
        SyncChannelChips();
        SyncFromCatalog();
        if (IsLoaded && BuiltinPanel.Visibility == Visibility.Visible) LoadSelectedEngine();
    }

    private void LoadSelectedEngine()
    {
        if (TourPreview) return;
        if (_native)
        {
            TavernInstances.ReloadTauri();
            _ = LoadNativeReleasesAsync(force: false);
        }
        else _ = LoadReleasesAsync(force: false);
    }

    private void ApplyEngineChrome()
    {
        EngineIcon.Glyph = _native ? "\uE7F4" : "\uE7B8";
        EngineDetail.Text = L.Get(_native ? "Versions.TT.Desktop" : "Version.Builtin.Card.Detail");
        EngineFooter.Text = L.Get(_native ? "Versions.TT.Card.Footer" : "Version.Builtin.Footer");
        StableChip.Content = L.Get(_native ? "Versions.TT.Stable" : "Version.Builtin.Channel.StableLabel");
        StagingChip.Content = L.Get(_native ? "Versions.TT.Card.Canary" : "Version.Builtin.Channel.StagingLabel");
        AutomationProperties.SetName(StableChip, L.Get(_native ? "Versions.TT.Stable" : "Version.Builtin.Channel.Stable.Name"));
        AutomationProperties.SetName(StagingChip, L.Get(_native ? "Versions.TT.Card.Canary" : "Version.Builtin.Channel.Staging.Name"));
        OverwriteHint.Visibility = Visibility.Visible;
        DevelopmentChip.Visibility = _native ? Visibility.Visible : Visibility.Collapsed;
        ReleaseNotesLink.Visibility = Visibility.Visible;
        NativeSourceRow.Visibility = _native ? Visibility.Visible : Visibility.Collapsed;
        SourceRouteRow.Visibility = _native ? Visibility.Collapsed : Visibility.Visible;
        if (!_native)
        {
            NativeActions.Visibility = Visibility.Collapsed;
            EngineHint.Text = L.Get("Version.Builtin.Hint.Single");
            RefreshReleasesBtn.IsEnabled = !_loadingReleases;
            CheckUpdateBtn.IsEnabled = true;
            ReleaseCacheText.Text = L.Get("Version.Builtin.Cache.Reading");
        }
    }

    private void BuiltinRuntime_Changed(object? sender, EventArgs e)
    {
        UpdateBuiltinActiveState();
        if (_native) UpdateNativeAction();
    }

    private void ApplyNativeCurrent()
    {
        var current = TauriTavernInstaller.Installed?.Release;
        var dev = TauriTavernInstaller.Development;
        if (_installedNative?.Id != current?.Id || _installedNative?.Updated != current?.Updated || _installedDev != dev)
        {
            _installedDev = dev;
            _nativeError = null;
            _development = dev != null;
            _canary = current?.Canary ?? false;
            _nativeTag = null;
            SyncChannelChips();
        }
        _installedNative = current;
        BuiltinVersionText.Text = current is { Canary: true } ? current.Version : SelectedBuiltin.KernelLabel;
        BuiltinPathText.Text = SelectedBuiltin.Path;
        MetaRow.Visibility = current == null && dev == null ? Visibility.Collapsed : Visibility.Visible;
        LatestPill.Visibility = !TourPreview && current != null && NewestNative(current.Canary)?.SameBuild(current) == true
            ? Visibility.Visible : Visibility.Collapsed;
        if (current != null)
        {
            MetaChannelText.Text = current.Canary ? "Canary" : L.Get("Versions.TT.Stable");
            MetaDateText.Text = L.F("Version.Builtin.Current.Published", current.Published.LocalDateTime.ToString("d"));
            MetaTagText.Text = SelectedBuiltin.Size;
        }
        if (dev != null)
        {
            MetaChannelText.Text = L.Get("Versions.TT.Dev.Label");
            MetaDateText.Text = L.F("Versions.TT.Dev.Installed", dev.InstalledAt.LocalDateTime.ToString("d"));
            MetaTagText.Text = "Git";
        }
        var web = RuntimeProbe.DetectWebView2();
        EngineHint.Text = L.F("Versions.TT.Card.WebStatus", web ?? L.Get("Instance.State.NotInstalled"));
        NativeActions.Visibility = web == null || current != null || dev != null ? Visibility.Visible : Visibility.Collapsed;
        WebRepair.Visibility = web == null ? Visibility.Visible : Visibility.Collapsed;
        RemoveNative.Visibility = current == null && dev == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private TauriRelease? NewestNative(bool canary) => _nativeReleases.FirstOrDefault(r => r.Canary == canary && r.HasDigest);

    private void PopulateNativePicker()
    {
        if (_development)
        {
            _syncingPicker = true;
            try
            {
                VersionPicker.Items.Clear();
                VersionPicker.Items.Add(new ComboBoxItem { Content = _devHead == null ? "dev" : "dev · " + _devHead[..8] });
                VersionPicker.SelectedIndex = 0;
            }
            finally { _syncingPicker = false; }
            UpdateNativeAction();
            return;
        }
        var recommended = NewestNative(_canary);
        var items = _nativeReleases.Where(r => r.Canary == _canary).ToList();
        int index = items.FindIndex(r => r.Tag == _nativeTag);
        if (index < 0) index = Math.Max(0, items.FindIndex(r => r == recommended));
        _syncingPicker = true;
        try
        {
            VersionPicker.Items.Clear();
            foreach (var release in items)
            {
                string label = release.Label;
                if (_installedNative != null && release.SameBuild(_installedNative)) label += L.Get("Version.Builtin.Picker.Current");
                else if (release == recommended && !release.Canary) label = L.F("Versions.TT.Recommended", label);
                VersionPicker.Items.Add(new ComboBoxItem { Content = label, Tag = release });
            }
            if (items.Count == 0)
                VersionPicker.Items.Add(new ComboBoxItem { IsEnabled = false, Content = L.Get(TourPreview ? "Setup.Tour.Preview.Label" : _nativeRequest != null
                    ? "Version.Builtin.Cache.Reading" : "Versions.TT.Card.Empty") });
            VersionPicker.SelectedIndex = index;
        }
        finally { _syncingPicker = false; }
        UpdateNativeAction();
    }

    private void UpdateNativeAction()
    {
        var target = NativeTarget;
        bool busy = NativeBusy;
        bool loading = _nativeRequest != null;
        RefreshReleasesBtn.IsEnabled = !loading && !_switching;
        RefreshReleasesText.Text = L.Get(loading ? "Version.Builtin.Action.Refreshing" : "Version.Builtin.Action.RefreshLabel");
        CheckUpdateBtn.IsEnabled = !loading && _installedNative != null;
        WebRepair.IsEnabled = RemoveNative.IsEnabled = !busy;
        OverwriteHint.Visibility = _development ? Visibility.Collapsed : Visibility.Visible;
        EngineDetail.Text = L.Get(_development ? "Versions.TT.Dev.Tools" : "Versions.TT.Desktop");
        ReleaseNotesLink.Visibility = _development ? Visibility.Collapsed : Visibility.Visible;
        string route = TavernSource.PreferTauriMirror ? "GitCode → GitHub" : "GitHub";
        if (_development)
        {
            NativeSourceTitle.Text = (_devRoute ?? route) + " · dev";
            NativeAssetDetail.Text = "pnpm install → pnpm run tauri:dev";
            ReleaseCacheText.Text = _nativeError ?? (_devHead == null ? L.Get("Versions.TT.Dev.Source") : "dev · " + _devHead[..8]);
            SwitchHintText.Text = L.Get(busy ? "Versions.TT.Busy" : "Versions.TT.Dev.Hint");
            CheckUpdateBtn.IsEnabled = !loading && _installedDev != null;
            SwitchVersionBtn.IsEnabled = !busy && !loading;
            SwitchVersionBtn.Content = L.Get(_installedDev == null ? "Versions.TT.Dev.Install" : "Versions.TT.Dev.Update");
            return;
        }
        NativeSourceTitle.Text = route + " · Windows Portable";
        SwitchVersionBtn.IsEnabled = !busy && !loading && target is { HasDigest: true };
        SwitchVersionBtn.Content = target == null ? L.Get("Version.Builtin.SwitchBtn.PickInstall")
            : _installedNative != null && target.SameBuild(_installedNative) ? L.Get("Common.Reinstall")
            : L.F(_installedNative == null && _installedDev == null ? "Version.Builtin.SwitchBtn.Install" : "Version.Builtin.SwitchBtn.Switch", target.Label);
        NativeAssetDetail.Text = target == null ? L.Get(loading ? "Version.Builtin.Cache.Reading" : "Versions.TT.Card.Empty")
            : $"{target.Published.LocalDateTime:d} · {target.Arch} · {ComponentInstaller.FormatSize(target.Size)}";
        ReleaseCacheText.Text = _nativeError ?? L.F("Versions.TT.Found", _nativeReleases.Count);
        SwitchHintText.Text = L.Get(busy ? "Versions.TT.Busy" : target is { HasDigest: false }
            ? "Versions.TT.NoDigest" : "Versions.TT.Card.Hint");
    }

    private async Task LoadNativeReleasesAsync(bool force, bool check = false)
    {
        if (TourPreview) return;
        if (_development && !force) { PopulateNativePicker(); return; }
        _nativeRequest?.Cancel();
        using var request = new CancellationTokenSource();
        _nativeRequest = request;
        _nativeError = null;
        PopulateNativePicker();
        try
        {
            if (_development)
            {
                var resolved = await TauriDevelopment.ResolveAsync(request.Token);
                if (!_development || request.IsCancellationRequested) return;
                _devHead = resolved.Commit;
                _devRoute = resolved.Targets[0].Name;
                if (check && _installedDev != null)
                    Notify(_devHead == _installedDev.Commit ? L.Get("Version.Check.UpToDate.Title") : L.F("Versions.TT.Card.Available", "dev · " + _devHead[..8]),
                        "TauriTavern · dev", NotifySeverity.Informational);
                return;
            }
            var result = await TauriReleases.GetAsync(force, request.Token);
            if (request.IsCancellationRequested) return;
            _nativeReleases = result.Items;
            _nativeError = result.Error;
            if (check && result.Error == null && _installedNative is { } current)
            {
                var latest = NewestNative(current.Canary);
                if (latest == null) Notify("TauriTavern", L.Get("Versions.TT.Card.Empty"), NotifySeverity.Warning);
                else
                {
                    bool newer = current.Canary ? !latest.SameBuild(current) && latest.Updated >= current.Updated
                        : TavernReleases.Compare(latest.Version, current.Version) > 0;
                    Notify(newer ? L.F("Versions.TT.Card.Available", latest.Label) : L.Get("Version.Check.UpToDate.Title"),
                        "TauriTavern · " + latest.Label, NotifySeverity.Informational);
                }
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) { if (!request.IsCancellationRequested) _nativeError = ex.Message; }
        finally
        {
            if (_nativeRequest == request)
            {
                _nativeRequest = null;
                if (_native && IsLoaded)
                {
                    ApplyNativeCurrent();
                    PopulateNativePicker();
                }
            }
        }
    }

    private async void WebRepair_Click(object sender, RoutedEventArgs e) => await InstallNativeAsync(null);

    private async Task InstallNativeAsync(TauriRelease? target, bool development = false)
    {
        if (!_native || NativeBusy) return;
        _switching = true;
        SillyEngine.IsEnabled = TauriEngine.IsEnabled = false;
        try
        {
            if (development)
            {
                var confirm = new ContentDialog
                {
                    XamlRoot = XamlRoot, Title = L.Get("Versions.TT.Dev.Install"), Content = L.Get("Versions.TT.Dev.Confirm"),
                    PrimaryButtonText = L.Get("Versions.TT.Dev.Continue"), CloseButtonText = L.Get("Versions.TT.Cancel")
                };
                if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
                _devHead = _devRoute = null;
            }
            await TauriInstallDialog.ShowAsync(XamlRoot, target, development: development);
        }
        catch (Exception ex) { AppNotify.Error("TauriTavern", ex.Message); }
        finally
        {
            _switching = false;
            SillyEngine.IsEnabled = TauriEngine.IsEnabled = true;
            SyncFromCatalog();
        }
    }

    private async void RemoveNative_Click(object sender, RoutedEventArgs e)
    {
        if (!_native || NativeBusy) return;
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L.Get("Versions.TT.Uninstall"),
            Content = L.Get(_installedDev == null ? "Versions.TT.KeepData" : "Versions.TT.Dev.Keep"),
            PrimaryButtonText = L.Get("Versions.TT.Uninstall"),
            CloseButtonText = L.Get("Versions.TT.Cancel")
        };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
        try { TauriTavernInstaller.Uninstall(); TavernInstances.ReloadTauri(); }
        catch (Exception ex) { AppNotify.Error("TauriTavern", ex.Message); }
    }
}
