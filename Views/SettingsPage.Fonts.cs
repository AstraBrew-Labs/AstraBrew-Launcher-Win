using System;
using System.Collections.Generic;
using System.Linq;
using AstraBrew_Launcher.Services;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace AstraBrew_Launcher.Views
{
    public sealed partial class SettingsPage
    {
        private void EnsureFontPreviews()
        {
            bool previous = _sync;
            _sync = true;
            try
            {
                if (!_fontsExpanded) ExpandFontList();
                else ApplyFontPreviews();
            }
            finally { _sync = previous; }
        }

        /// <summary>字体行说明。</summary>
        /// <remarks>
        /// 选中的字体在本机找不到时必须写出来：WinUI 会静默回退，不说清楚用户只会以为「设置没生效」。
        /// </remarks>
        private void UpdateFontHint()
        {
            if (LauncherSettings.IsSimpleLevel) return;
            var total = FontCatalog.Families.Count;
            var choice = FontCatalog.Resolve(LauncherSettings.FontFamily);

            if (choice.Missing is { Length: > 0 } missing)
            {
                FontRow.Description = L.F(
                    "Settings.Row.Font.Description.Missing",
                    missing,
                    FontCatalog.EmbeddedLabel,
                    total);
                return;
            }

            FontRow.Description = choice.Kind switch
            {
                FontChoiceKind.Embedded =>
                    L.F("Settings.Row.Font.Description.Embedded", FontCatalog.EmbeddedLabel, total),
                FontChoiceKind.SystemFamily =>
                    L.F("Settings.Row.Font.Description.System", choice.Family),
                _ =>
                    L.F("Settings.Row.Font.Description.Follow", total),
            };
        }

        private void FontCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_sync)
            {
                return;
            }

            if (FontCombo.SelectedItem is not ComboBoxItem item ||
                string.Equals(item.Tag as string, LauncherSettings.FontFamily, StringComparison.OrdinalIgnoreCase)) return;
            LauncherSettings.SetFontFamily(item.Tag as string);
            MarkDirty();
        }

        // ==================== 字体列表 ====================

        private bool _fontsExpanded;
        private readonly List<ComboBoxItem> _localizedFonts = new();

        private void ClearFontList()
        {
            _fontsExpanded = false;
            _localizedFonts.Clear();
            FontCombo.Items.Clear();
        }

        // 显示当前值就够了。首次展开时只追加候选，保留原来的选中容器与键盘焦点。
        private void BuildFontList()
        {
            ClearFontList();
            AddFontItem(FontCatalog.EmbeddedId, FontCatalog.IsEmbeddedAvailable ? FontCatalog.CreateEmbeddedFont() : null);
            string? selected = LauncherSettings.FontFamily;
            if (selected == null) AddFontItem(null, null);
            else if (!FontCatalog.IsEmbeddedId(selected))
                AddFontItem(selected, FontCatalog.IsInstalled(selected) ? new FontFamily(selected) : null);
        }

        private void ExpandFontList()
        {
            // 用户可能在展开前已用方向键切换，按实际容器去重而不是按当前设置猜测。
            var existing = FontCombo.Items.OfType<ComboBoxItem>()
                .Select(item => item.Tag as string).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!existing.Contains(null)) AddFontItem(null, null);
            foreach (string family in FontCatalog.Families)
            {
                if (!existing.Contains(family))
                    AddFontItem(family, new FontFamily(family));
            }
            _fontsExpanded = true;
        }

        private void AddFontItem(string? tag, FontFamily? preview)
        {
            var item = new ComboBoxItem { Tag = tag };
            if (preview != null) item.FontFamily = preview;
            if (preview == null || FontCatalog.IsEmbeddedId(tag) || FontCatalog.IsEmbeddedFamily(tag))
            {
                _localizedFonts.Add(item);
                RefreshFontLabel(item);
            }
            else
            {
                item.Content = tag;
                ToolTipService.SetToolTip(item, tag);
            }
            FontCombo.Items.Add(item);
        }

        private static void RefreshFontLabel(ComboBoxItem item)
        {
            var tag = item.Tag as string;
            if (tag == null)
            {
                item.Content = L.Get("Settings.Font.Item.System");
                ToolTipService.SetToolTip(item, L.Get("Settings.Font.ToolTip.Follow"));
            }
            else if (FontCatalog.IsEmbeddedId(tag))
            {
                item.Content = FontCatalog.EmbeddedLabel;
                ToolTipService.SetToolTip(item, L.F("Settings.Font.ToolTip.Embedded", FontCatalog.EmbeddedFamily));
            }
            else
            {
                item.Content = FontCatalog.IsInstalled(tag)
                    ? L.F("Settings.Font.Item.WithEmbedded", tag, FontCatalog.EmbeddedLabel)
                    : L.F("Settings.Font.Item.Missing", tag);
                ToolTipService.SetToolTip(item, tag);
            }
        }

        /// <summary>按当前状态选中对应条目；没有任何匹配时退回「软件默认」。</summary>
        private void SelectConfiguredFont()
        {
            var configured = LauncherSettings.FontFamily;

            foreach (var entry in FontCombo.Items)
            {
                if (entry is ComboBoxItem item
                    && string.Equals(item.Tag as string, configured, StringComparison.OrdinalIgnoreCase))
                {
                    FontCombo.SelectedItem = item;
                    return;
                }
            }

            FontCombo.SelectedIndex = 0;
        }

        /// <summary>让每个下拉项用它自己的字形渲染（字体预览）。</summary>
        private void ApplyFontPreviews()
        {
            foreach (var entry in FontCombo.Items)
            {
                if (entry is not ComboBoxItem item || item.Tag is not string tag)
                {
                    continue;
                }

                if (FontCatalog.IsEmbeddedId(tag))
                {
                    if (FontCatalog.IsEmbeddedAvailable)
                    {
                        item.FontFamily = FontCatalog.CreateEmbeddedFont();
                    }

                    continue;
                }

                // 「未安装」的占位项没有字形可预览，保持界面字体
                if (FontCatalog.IsInstalled(tag))
                {
                    item.FontFamily = new FontFamily(tag);
                }
            }
        }
    }
}
