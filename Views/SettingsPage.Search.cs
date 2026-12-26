using System;
using System.Collections.Generic;
using System.Linq;
using AstraBrew_Launcher.Services;
using AstraBrew_Launcher.Views.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace AstraBrew_Launcher.Views;

public sealed partial class SettingsPage
{
    private sealed record SearchEntry(SettingRow Row, string Alternate)
    {
        public override string ToString() => Row.Title;
    }

    private SearchEntry[]? _searchIndex;

    private static IEnumerable<SettingRow> Rows(DependencyObject parent)
    {
        if (parent is SettingRow row) { yield return row; yield break; }
        if (parent is Panel panel)
        {
            foreach (var child in panel.Children)
                foreach (var item in Rows(child)) yield return item;
        }
        else if (parent is Border { Child: { } content })
        {
            foreach (var item in Rows(content)) yield return item;
        }
        else
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                foreach (var item in Rows(VisualTreeHelper.GetChild(parent, i))) yield return item;
        }
    }

    private void SearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        SearchHint.Visibility = Visibility.Collapsed;
        string query = sender.Text.Trim();
        if (query.Length == 0) { sender.ItemsSource = null; return; }
        _searchIndex ??= Rows(PageRoot).Select(row => new SearchEntry(row,
            SettingsSearch.Terms(row.TitleKey, row.DescriptionKey))).ToArray();
        var results = _searchIndex.Where(x => SettingsSearch.Matches(query, x.Row.Title, x.Row.Description, x.Alternate))
            .OrderByDescending(x => SettingsSearch.TitleRank(query, x.Row.TitleKey)).ToArray();
        sender.ItemsSource = results;
        if (results.Length == 0) ShowSearchHint("Settings.Search.Empty");
    }

    private void SearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var selected = args.ChosenSuggestion as SearchEntry ?? (sender.ItemsSource as SearchEntry[])?.FirstOrDefault();
        if (selected == null) return;
        SearchHint.Visibility = Visibility.Collapsed;
        for (DependencyObject? node = selected.Row; node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is not UIElement { Visibility: Visibility.Collapsed }) continue;
            bool advanced = node == ConsoleSection || node == LogSection || node == DevSection ||
                node == ProxyGroup || node == AdvancedRuntimeRows || node == ScaleRow || node == FontRow ||
                node == CpuRow || node == DataLocationRow || node == DefaultDataDirRow;
            ShowSearchHint(advanced && LauncherSettings.IsSimpleLevel ? "Settings.Search.Advanced" : "Settings.Search.Hidden");
            return;
        }
        selected.Row.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.25 });
    }

    private void ShowSearchHint(string key)
    {
        SearchHint.Text = L.Get(key);
        SearchHint.Visibility = Visibility.Visible;
    }
}
