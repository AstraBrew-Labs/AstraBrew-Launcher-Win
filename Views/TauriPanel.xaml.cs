using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AstraBrew_Launcher.Services;
using AstraBrew_Launcher.Views.Onboarding;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AstraBrew_Launcher.Views;

public sealed partial class TauriPanel : UserControl, IOnboardingStep
{
    private List<TauriRelease> _items = new();
    private CancellationTokenSource? _request;
    private string? _error;
    private TauriRelease? Selected => Picker.SelectedIndex >= 0 && Picker.SelectedIndex < _items.Count ? _items[Picker.SelectedIndex] : null;
    public bool CanContinue => TavernInstances.IsTauri && TavernInstances.Tauri.IsInstalled;
    public bool IsBusy { get; private set; }
    private bool RuntimeBusy => TavernRuntime.State.IsBusy || TavernRuntime.State.HasProcess || TavernRuntime.IsRunning;
    public string? BlockingReason => L.Get(RuntimeBusy ? "Versions.TT.Busy" : "Versions.TT.Select");
    public bool WantsPrimaryAction => !CanContinue && !IsBusy && !RuntimeBusy &&
        (TavernInstances.Tauri.IsInstalled || (_request == null && Selected is { HasDigest: true }));
    public string PrimaryActionLabelKey => TavernInstances.Tauri.IsInstalled ? "Versions.TT.Use" : "Setup.TT.Install.Action";
    public string PrimaryActionTipKey => PrimaryActionLabelKey;
    public async Task PrimaryActionAsync()
    {
        if (!WantsPrimaryAction) return;
        if (TavernInstances.Tauri.IsInstalled) TavernInstances.Use(TavernInstances.Tauri);
        else if (Selected is { } release) await InstallAsync(release);
    }
    public event EventHandler? StateChanged;

    public TauriPanel()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            TavernInstances.Changed += Changed;
            TavernRuntime.Changed += Changed;
            LanguageSwitch.LanguageChanged += LanguageChanged;
            if (Visibility == Visibility.Visible) Render();
        };
        Unloaded += (_, _) =>
        {
            Leave();
            TavernInstances.Changed -= Changed;
            TavernRuntime.Changed -= Changed;
            LanguageSwitch.LanguageChanged -= LanguageChanged;
        };
    }
    public void Reset() => Leave();
    public void Leave() => _request?.Cancel();
    public Task EnterAsync(CancellationToken token) => RefreshAsync(false, token);
    private void Changed(object? sender, EventArgs e) { if (Visibility == Visibility.Visible) Render(); }
    private void LanguageChanged(object? sender, EventArgs e) => Populate(Selected);
    private void Selection_Changed(object sender, SelectionChangedEventArgs e) { if (Notes != null) Render(); }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync(true);
    internal async Task RefreshAsync(bool force, CancellationToken token = default)
    {
        _request?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        _request = request;
        LoadingBar.Visibility = Visibility.Visible;
        RefreshButton.IsEnabled = Picker.IsEnabled = false;
        Render();
        try
        {
            TavernInstances.ReloadTauri();
            var selected = Selected;
            var result = await TauriReleases.GetAsync(force, request.Token);
            if (request.IsCancellationRequested) return;
            _items = result.Items;
            _error = result.Error;
            Populate(selected);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { _error = e.Message; Render(); }
        finally
        {
            if (_request == request)
            {
                _request = null;
                LoadingBar.Visibility = Visibility.Collapsed;
                RefreshButton.IsEnabled = Picker.IsEnabled = true;
                Render();
            }
        }
    }
    private void Populate(TauriRelease? selected)
    {
        var recommended = _items.FirstOrDefault(i => !i.Canary && i.HasDigest);
        Picker.ItemsSource = _items.Select(r => r == recommended ? L.F("Versions.TT.Recommended", r.Label) : r.Label).ToList();
        bool canary = selected?.Canary ?? TauriTavernInstaller.Installed?.Release.Canary ?? false;
        int index = selected == null ? -1 : _items.FindIndex(i => i.Tag == selected.Tag);
        Picker.SelectedIndex = index >= 0 ? index : _items.FindIndex(i => i.Canary == canary && i.HasDigest);
        if (Picker.SelectedIndex < 0) Picker.SelectedIndex = _items.FindIndex(i => i.Canary == canary);
        Render();
    }
    private void Render()
    {
        var instance = TavernInstances.Tauri;
        bool installed = instance.IsInstalled;
        bool busy = IsBusy || RuntimeBusy;
        InstalledText.Text = TauriTavernInstaller.Development?.Label ?? (installed ? L.F("Versions.TT.Installed", instance.Version,
            TauriTavernInstaller.Installed?.Release.Canary == true ? "Canary" : L.Get("Versions.TT.Stable"), instance.Size) : instance.KernelLabel);
        PathText.Text = instance.Path;
        InstallButton.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        var release = Selected;
        var current = TauriTavernInstaller.Installed?.Release;
        InstallButton.IsEnabled = !busy && _request == null && release is { HasDigest: true };
        bool update = current != null && release != null && current.Canary == release.Canary &&
            (release.Canary ? release.Updated > current.Updated : Version.TryParse(current.Version, out var v) && new Version(release.Version) > v);
        InstallButton.Content = L.Get(!installed ? "Common.Install" : current != null && release?.SameBuild(current) == true ? "Common.Reinstall" : update ? "Versions.TT.Update" : "Versions.TT.Switch");
        Detail.Text = release == null ? "" : $"{release.Published.LocalDateTime:d} · {release.Arch} · {ComponentInstaller.FormatSize(release.Size)}";
        Notice.Text = RuntimeBusy ? L.Get("Versions.TT.Busy") : release is { HasDigest: false } ? L.Get("Versions.TT.NoDigest") : _error ?? "";
        Notice.Visibility = Notice.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Notes.Text = release == null ? "" : ReleaseNotes.Format(release.Notes);
        ReleaseNotesPanel.Visibility = Notes.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
    private async void Install_Click(object sender, RoutedEventArgs e) { if (Selected is { } release) await InstallAsync(release); }
    private async Task InstallAsync(TauriRelease release)
    {
        if (IsBusy) return;
        IsBusy = true; Render();
        try
        {
            await TauriInstallDialog.ShowAsync(XamlRoot, release, setup: true);
        }
        catch (Exception e) { AppNotify.Error("TauriTavern", e.Message); }
        finally { IsBusy = false; Render(); }
    }
}
