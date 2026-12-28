using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AstraBrew_Launcher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AstraBrew_Launcher.Views.Controls;

public sealed partial class ExtensionBridgeDialog : ContentDialog
{
    private readonly TavernInstance _source;
    private readonly TavernInstance[] _targets;
    private readonly TavernExtension _item;
    private readonly ExtensionAction _initialAction;
    private ExtensionPair? _pair;
    private int _request;
    private CheckBox From => _source.IsTauri ? Tauri : Silly;
    private CheckBox To => _source.IsTauri ? Silly : Tauri;
    private ExtensionAction Action => (ExtensionAction)Math.Max(0, Actions.SelectedIndex);
    internal string Outcome { get; private set; } = "";

    internal ExtensionBridgeDialog(TavernInstance source, TavernInstance[] targets, TavernExtension item,
        ExtensionAction initialAction = ExtensionAction.Configure)
    {
        _source = source;
        _targets = targets;
        _item = item;
        _initialAction = initialAction;
        InitializeComponent();
        Resources["ControlCornerRadius"] = new CornerRadius(8);
        Title = L.Get("Ext.Bridge.Title");
        CloseButtonText = L.Get("Common.Action.Cancel.Content");
        PrimaryButtonText = L.Get("Ext.Bridge.Apply");
        ExtensionName.Text = item.DisplayName;
        Targets.ItemsSource = targets.Select(t => L.F("Ext.Bridge.Instance", t.DisplayLabel, t.Path)).ToList();
        TargetPanel.Visibility = source.IsTauri ? Visibility.Visible : Visibility.Collapsed;
        Targets.Visibility = targets.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        Targets.SelectedIndex = 0;
    }

    private async void Target_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Targets.SelectedIndex < 0) return;
        int request = ++_request;
        var target = _targets[Targets.SelectedIndex];
        TargetPath.Text = target.Path;
        IsPrimaryButtonEnabled = false;
        _pair = null;
        Options.Visibility = ErrorText.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Visible;
        try
        {
            var pair = await Task.Run(() => TavernExtensions.InspectPair(_source, target, _item));
            if (request != _request) return;
            string Label(string engine, ExtensionSide side) => L.F("Ext.Bridge.Instance", engine,
                side.Path == null ? L.Get("Ext.Bridge.Missing") : side.Version.Length == 0 ? L.Get("Ext.Bridge.Installed") : side.Version);
            Silly.Content = Label("SillyTavern", pair.Silly);
            Tauri.Content = Label("TauriTavern", pair.Tauri);
            ToolTipService.SetToolTip(Silly, pair.Silly.Path);
            ToolTipService.SetToolTip(Tauri, pair.Tauri.Path);
            var choices = new List<string> { L.Get("Ext.Bridge.Configure") };
            if (pair.Target.Path == null)
            {
                string engine = target.IsTauri ? "TT" : "ST";
                choices.Add(L.F("Ext.Bridge.Copy", engine));
                choices.Add(L.F("Ext.Bridge.Move", engine));
                if (pair.CanShare) choices.Add(L.Get("Ext.Bridge.Share"));
            }
            Actions.ItemsSource = choices;
            Actions.Visibility = choices.Count == 1 ? Visibility.Collapsed : Visibility.Visible;
            Isolation.Visibility = pair.BothGlobal ? Visibility.Collapsed : Visibility.Visible;
            Actions.SelectedIndex = pair.Target.Path == null ? (int)_initialAction : (int)ExtensionAction.Configure;
            _pair = pair;
            RefreshAction();
            Options.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { if (request == _request) ShowError(ex.Message); }
        finally { if (request == _request) Progress.Visibility = Visibility.Collapsed; }
    }

    private void Action_Changed(object sender, SelectionChangedEventArgs e) => RefreshAction();

    private void RefreshAction()
    {
        if (_pair is not { } pair) return;
        From.IsEnabled = Action != ExtensionAction.Move;
        From.IsChecked = From.IsEnabled && pair.Source.Enabled;
        To.IsChecked = Action != ExtensionAction.Configure || pair.Target.Enabled;
        RefreshHint();
    }

    private void Enable_Click(object sender, RoutedEventArgs e) => RefreshHint();

    private void RefreshHint()
    {
        if (_pair is not { } pair) return;
        bool autoCopy = Action == ExtensionAction.Configure && pair.Target.Path == null && To.IsChecked == true;
        Hint.Text = L.Get(Action switch
        {
            ExtensionAction.Move => "Ext.Bridge.MoveHint",
            ExtensionAction.Share => "Ext.Bridge.ShareHint",
            ExtensionAction.Copy => "Ext.Bridge.CopyHint",
            _ when autoCopy => "Ext.Bridge.CopyHint",
            _ when pair.Shared => "Ext.Bridge.SharedHint",
            _ when pair.Target.Path != null => "Ext.Bridge.SeparateHint",
            _ => "Ext.Bridge.ConfigureHint",
        });
        var operation = autoCopy ? ExtensionAction.Copy : Action;
        Destination.Visibility = operation == ExtensionAction.Configure ? Visibility.Collapsed : Visibility.Visible;
        if (operation != ExtensionAction.Configure)
            Destination.Text = L.F("Ext.Bridge.Destination", TavernExtensions.TransferDestination(pair, operation));
        PrimaryButtonText = L.Get(operation switch
        {
            ExtensionAction.Move => "Ext.Move.Dialog.Confirm",
            ExtensionAction.Copy => "Ext.Bridge.CopyApply",
            _ => "Ext.Bridge.Apply",
        });
        DefaultButton = operation == ExtensionAction.Move ? ContentDialogButton.Close : ContentDialogButton.Primary;
        IsPrimaryButtonEnabled = Action != ExtensionAction.Configure || From.IsChecked != pair.Source.Enabled || To.IsChecked != pair.Target.Enabled;
    }

    private async void Apply_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (_pair is not { } pair) { args.Cancel = true; return; }
        var deferral = args.GetDeferral();
        var action = Action;
        bool st = Silly.IsChecked == true, tt = Tauri.IsChecked == true;
        Progress.Visibility = Visibility.Visible;
        From.IsEnabled = To.IsEnabled = Actions.IsEnabled = Targets.IsEnabled = false;
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            await Task.Run(() => TavernExtensions.ApplyPair(pair, action, st, tt));
            Outcome = L.Get((st, tt) switch
            {
                (true, true) => "Ext.Bridge.Both",
                (true, false) => "Ext.Bridge.OnlyST",
                (false, true) => "Ext.Bridge.OnlyTT",
                _ => "Ext.Bridge.Neither",
            });
        }
        catch (Exception ex) { args.Cancel = true; ShowError(ex.Message); }
        finally
        {
            Progress.Visibility = Visibility.Collapsed;
            From.IsEnabled = action != ExtensionAction.Move;
            To.IsEnabled = Actions.IsEnabled = Targets.IsEnabled = true;
            deferral.Complete();
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
