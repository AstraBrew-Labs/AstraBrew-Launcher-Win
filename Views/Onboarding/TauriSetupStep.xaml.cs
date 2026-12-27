using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AstraBrew_Launcher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AstraBrew_Launcher.Views.Onboarding;

public sealed partial class TauriSetupStep : UserControl, IOnboardingStep
{
    internal int Step { get; set; }
    internal bool ImportedProfile { get; set; }
    private CancellationToken _token;
    public TauriSetupStep() => InitializeComponent();
    public event EventHandler? StateChanged;
    public bool CanContinue { get; private set; }
    public bool IsBusy { get; private set; }
    public string? BlockingReason => Step == 2 ? L.Get("Setup.TT.Source.Retry") : null;
    public bool WantsPrimaryAction => Step == 3 && !CanContinue && !IsBusy;
    public string PrimaryActionLabelKey => "Setup.TT.Runtime.Install";
    public void Leave() { }
    public void Reset() { IsBusy = false; CanContinue = false; }

    public async Task PrimaryActionAsync()
    {
        if (!WantsPrimaryAction) return;
        Busy(true);
        try { await InstallTaskDialog.ShowAsync(XamlRoot, [TauriTavernInstaller.WebViewTask]); }
        finally { CheckRuntime(); Busy(false); }
    }

    private void Busy(bool value)
    {
        IsBusy = value;
        ProbeBar.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        Retry.IsEnabled = Shared.IsEnabled = Private.IsEnabled = !value;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CheckRuntime()
    {
        var web = RuntimeProbe.DetectWebView2();
        CanContinue = web != null;
        Title.Text = "WebView2 · " + (web ?? L.Get("Instance.State.NotInstalled"));
        Detail.Text = L.Get(CanContinue ? "Setup.TT.Runtime.Ready" : "Setup.TT.Runtime.Missing");
        CheckIcon.Glyph = CanContinue ? "\uE73E" : "\uE896";
    }

    public async Task EnterAsync(CancellationToken token)
    {
        _token = token;
        CheckCard.Visibility = Step == 5 ? Visibility.Collapsed : Visibility.Visible;
        DataOptions.Visibility = Step == 5 ? Visibility.Visible : Visibility.Collapsed;
        if (Step == 2) { await Probe(false); return; }
        if (Step == 3) CheckRuntime();
        if (Step == 5)
        {
            if (LauncherSettings.TauriLocation == DataLocationMode.Global) Shared.IsChecked = true;
            else Private.IsChecked = true;
            ShowLocation();
            CanContinue = TavernInstances.IsTauri && TavernInstances.Tauri.IsInstalled;
        }
        Busy(false);
    }

    private async Task Probe(bool force)
    {
        var token = _token;
        CanContinue = false;
        CheckIcon.Glyph = "\uE774";
        Title.Text = "GitHub · Darkatse/TauriTavern";
        Detail.Text = L.Get("Setup.TT.Source.Checking");
        Problem.Visibility = Visibility.Collapsed;
        Busy(true);
        try
        {
            if (!force && TavernInstances.Tauri.IsInstalled)
            {
                CanContinue = true;
                Title.Text = "TauriTavern";
                Detail.Text = L.F("Setup.TT.Source.Installed", TavernInstances.Tauri.Version);
                return;
            }
            var result = await TauriReleases.GetAsync(force, token);
            if (token.IsCancellationRequested) return;
            int count = result.Items.Count(item => item.HasDigest);
            CanContinue = count > 0 || TavernInstances.Tauri.IsInstalled;
            Detail.Text = count > 0 ? L.F("Versions.TT.Found", count) : L.Get("Setup.TT.Source.Empty");
            Problem.Text = result.Error ?? (count == 0 && result.Items.Count > 0 ? L.Get("Versions.TT.NoDigest") : "");
            Problem.Visibility = Problem.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (token.IsCancellationRequested) return;
            Detail.Text = L.Get("Setup.TT.Source.Empty");
            Problem.Text = e.Message;
            Problem.Visibility = Visibility.Visible;
            CanContinue = TavernInstances.Tauri.IsInstalled;
        }
        finally
        {
            if (token == _token && !token.IsCancellationRequested)
            {
                CheckIcon.Glyph = CanContinue ? "\uE73E" : "\uE7BA";
                Busy(false);
            }
        }
    }

    private async void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (Step == 2) await Probe(true);
        else { CheckRuntime(); Busy(false); }
    }

    private void Mode_Changed(object sender, RoutedEventArgs e) => ShowLocation();

    private void ShowLocation()
    {
        bool shared = Shared.IsChecked == true;
        ResourcePath.Text = L.F("Setup.TT.Resource.Path", ShellFile.ToShellPath(TauriData.Current.Resources(shared)));
        ImportedHint.Visibility = ImportedProfile ? Visibility.Visible : Visibility.Collapsed;
        ImportedHint.Text = L.Get(shared ? "Setup.S1.TT.ModeWarning" : "Setup.S1.TT.Done");
    }

    internal async Task<bool> ApplyAsync()
    {
        if (!TavernInstances.IsTauri || TavernRuntime.IsRunning || TavernRuntime.State.IsBusy || TavernLease.TauriRunning)
        {
            AppNotify.Warning("TauriTavern", L.Get("Versions.TT.Busy"));
            return false;
        }
        var previous = LauncherSettings.TauriLocation;
        bool prepared = false;
        Busy(true);
        try
        {
            LauncherSettings.SetTauriLocation(Shared.IsChecked == true ? DataLocationMode.Global : DataLocationMode.CurrentInstance);
            prepared = await TavernSharing.PrepareAsync(XamlRoot, onboarding: true);
            return prepared;
        }
        finally
        {
            if (!prepared) LauncherSettings.SetTauriLocation(previous);
            SettingsStore.SaveNow();
            Busy(false);
        }
    }
}
