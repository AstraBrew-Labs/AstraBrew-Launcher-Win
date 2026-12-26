using System;
using System.Linq;
using AstraBrew_Launcher.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AstraBrew_Launcher.Views
{
    public sealed partial class WorkbenchPage
    {
        private readonly PageWheel _wheel = new();
        private int _pageCount;
        private int CurrentPage => _kind == WorkbenchKind.Preset ? _presetPage : _entryPage;

        private void RefreshPresetPage()
        {
            if (PagerHost is null)
            {
                return;
            }

            int pageCount = Math.Max(1, (Prompts.Count + PresetPageSize - 1) / PresetPageSize);
            _presetPage = Math.Clamp(_presetPage, 0, pageCount - 1);

            VisiblePrompts.Clear();
            foreach (PromptForm prompt in Prompts.Skip(_presetPage * PresetPageSize).Take(PresetPageSize))
            {
                VisiblePrompts.Add(prompt);
            }

            UpdatePager(pageCount);

            PageSummary.Text = pageCount > 1
                ? L.F("Wb.Page.Prompts", _presetPage + 1, pageCount, VisiblePrompts.Count, Prompts.Count)
                : L.F("Wb.Page.PromptsAll", Prompts.Count);
            PromptCountChip.Text = L.F("Wb.Count.Prompts", Prompts.Count);
        }

        /// <summary>世界书条目的分页。</summary>
        private void RefreshEntryPage()
        {
            if (PagerHost is null)
            {
                return;
            }

            int pageCount = Math.Max(1, (WorldBook.Entries.Count + EntryPageSize - 1) / EntryPageSize);
            _entryPage = Math.Clamp(_entryPage, 0, pageCount - 1);

            VisibleEntries.Clear();
            foreach (EntryForm entry in WorldBook.Entries.Skip(_entryPage * EntryPageSize).Take(EntryPageSize))
            {
                VisibleEntries.Add(entry);
            }

            UpdatePager(pageCount);

            PageSummary.Text = pageCount > 1
                ? L.F("Wb.Page.Entries", _entryPage + 1, pageCount, VisibleEntries.Count, WorldBook.Entries.Count)
                : L.F("Wb.Page.EntriesAll", WorldBook.Entries.Count);
        }

        private void UpdatePager(int count)
        {
            _pageCount = count;
            PagerHost.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
            PreviousPage.IsEnabled = CurrentPage > 0;
            NextPage.IsEnabled = CurrentPage < count - 1;
            bool compact = count > 6;
            PagePicker.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
            PageNumbers.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            if (compact)
            {
                PageNumberText.Text = $"{CurrentPage + 1} / {count}";
                AutomationProperties.SetName(PagePicker, L.F("Wb.Page.Item", CurrentPage + 1));
                return;
            }

            // 短列表保留直选，翻页只切换选中样式，不重建鼠标下的控件。
            if (PageNumbers.Children.Count != count)
            {
                PageNumbers.Children.Clear();
                for (int page = 0; page < count; page++)
                {
                    int target = page;
                    var button = new Button
                    {
                        Style = (Style)Application.Current.Resources["SubtleIconButtonStyle"],
                        Content = (page + 1).ToString(),
                        FontSize = 12,
                    };
                    AutomationProperties.SetName(button, L.F("Wb.Page.Item", page + 1));
                    button.Click += (_, _) => SelectPage(target);
                    PageNumbers.Children.Add(button);
                }
            }
            for (int i = 0; i < count; i++)
            {
                var button = (Button)PageNumbers.Children[i];
                if (i == CurrentPage)
                {
                    button.FontWeight = FontWeights.SemiBold;
                    button.Background = new SolidColorBrush(Color.FromArgb(0x1A, 0x2B, 0x88, 0xD8));
                    button.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x2B, 0x88, 0xD8));
                }
                else
                {
                    button.ClearValue(Control.FontWeightProperty);
                    button.ClearValue(Control.BackgroundProperty);
                    button.ClearValue(Control.ForegroundProperty);
                }
            }
        }

        private void SelectPage(int target)
        {
            if (target < 0 || target >= _pageCount || target == CurrentPage) return;
            if (_kind == WorkbenchKind.Preset)
            {
                _presetPage = target;
                RefreshPresetPage();
            }
            else if (_kind == WorkbenchKind.WorldBook)
            {
                _entryPage = target;
                RefreshEntryPage();
            }
        }

        private void PreviousPage_Click(object sender, RoutedEventArgs e) => SelectPage(CurrentPage - 1);
        private void NextPage_Click(object sender, RoutedEventArgs e) => SelectPage(CurrentPage + 1);

        private void Pager_Exited(object sender, PointerRoutedEventArgs e) => _wheel.Reset();

        private void Pager_WheelChanged(object sender, PointerRoutedEventArgs e)
        {
            var pointer = e.GetCurrentPoint(PagerHost).Properties;
            if (pointer.IsHorizontalMouseWheel || pointer.MouseWheelDelta == 0 || PageFlyout.IsOpen) return;
            e.Handled = true;
            SelectPage(_wheel.Move(CurrentPage, _pageCount, pointer.MouseWheelDelta));
        }

        private void PageFlyout_Opening(object sender, object args)
        {
            _wheel.Reset();
            if (PageList.Items.Count != _pageCount)
                PageList.ItemsSource = Enumerable.Range(1, _pageCount).Select(i => L.F("Wb.Page.Item", i)).ToArray();
            PageList.SelectedIndex = CurrentPage;
        }

        private void PageFlyout_Opened(object sender, object args)
        {
            // 固定六行，当前页上方留两行，首尾自动贴边。
            int first = Math.Clamp(CurrentPage - 2, 0, Math.Max(0, PageList.Items.Count - 6));
            if (first < PageList.Items.Count)
                PageList.ScrollIntoView(PageList.Items[first], ScrollIntoViewAlignment.Leading);
        }

        private void PageList_ItemClick(object sender, ItemClickEventArgs e)
        {
            int target = PageList.Items.IndexOf(e.ClickedItem);
            PageFlyout.Hide();
            SelectPage(target);
        }
    }
}
