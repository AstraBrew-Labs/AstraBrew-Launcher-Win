using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AstraBrew_Launcher.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AstraBrew_Launcher.Views
{
    public sealed partial class ConsolePage
    {
        // ==================== 日志 ====================

        /// <summary>行数胶囊单独抽出来：换语言、追加行、清空日志三处都要重写它。</summary>
        private void UpdateLogCount()
        {
            if (LogCountText is not null)
            {
                int count = TavernRuntime.Logs.Count;

                // 单数另给一条：英文里「1 lines」这种一眼就是 bug
                LogCountText.Text = L.F(count == 1 ? "Console.Log.Line" : "Console.Log.Lines", count);
            }
        }

        private readonly DispatcherTimer _batch = new() { Interval = TimeSpan.FromMilliseconds(90) };
        private readonly ConsoleBuffer<TavernLogEntry> _pending = new(TavernRuntime.MaxLogLines);
        private ObservableCollection<TavernLogEntry> _lines = new();
        private ScrollViewer? _scroll;
        private int _unread;

        private static ScrollViewer? FindScroll(DependencyObject parent)
        {
            if (parent is ScrollViewer scroll) return scroll;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                if (FindScroll(VisualTreeHelper.GetChild(parent, i)) is { } nested) return nested;
            return null;
        }

        private void RenderLogs()
        {
            using var trace = new PerformanceTrace("console.history");
            _batch.Stop();
            _pending.Clear();
            _followTarget = 0;
            _lines = new ObservableCollection<TavernLogEntry>(TavernRuntime.Logs);
            LogList.ItemsSource = _lines;
            SetFollow(_autoFollow);
            UpdateLogCount();
            if (_autoFollow) ScrollToEnd();
        }

        private void FlushLogs(object? sender, object args)
        {
            _batch.Stop();
            if (!IsLoaded) return;
            long start = Stopwatch.GetTimestamp();
            // 翻阅旧日志时保持当前快照不动，避免每次移除首行都让可视区跳动。
            if (!_autoFollow)
            {
                _unread += _pending.Count;
                _pending.Clear();
                SetFollow(false);
                UpdateLogCount();
                return;
            }
            int count = 0;
            while (_pending.TryDequeue(out var entry))
            {
                if (_lines.Count >= TavernRuntime.MaxLogLines) _lines.RemoveAt(0);
                _lines.Add(entry);
                count++;
                if (Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 5) break;
            }
            // Backlog: yield a frame, not another full batching interval.
            _batch.Interval = TimeSpan.FromMilliseconds(_pending.Count > 0 ? 16 : 90);
            if (_pending.Count > 0) _batch.Start();
            UpdateLogCount();
            ScrollToEnd();
            if (count > 1) RuntimeLog.Info($"perf console.flush count={count} ms={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1}");
        }

        private void LogLine_Changed(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            var line = (TextBlock)sender;
            line.Inlines.Clear();
            if (args.NewValue is not TavernLogEntry entry) return;
            line.Inlines.Add(new Run
            {
                Text = entry.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  ",
                Foreground = new SolidColorBrush(
                    IsLight ? Color.FromArgb(255, 138, 138, 138) : Color.FromArgb(255, 128, 128, 128)),
            });

            (string tag, Color color) = entry.Kind switch
            {
                TavernLogKind.System => ("SYS ", SystemColor),
                TavernLogKind.Info => ("INFO", InfoColor),
                TavernLogKind.Success => ("OK  ", SuccessColor),
                TavernLogKind.Warning => ("WARN", WarningColor),
                TavernLogKind.Error => ("ERR ", ErrorColor),
                _ => ("OUT ", MutedColor),
            };

            line.Inlines.Add(new Run
            {
                Text = tag + "  ",
                Foreground = new SolidColorBrush(color),
                FontWeight = FontWeights.SemiBold,
            });

            line.Inlines.Add(new Run
            {
                Text = entry.Display,
                Foreground = new SolidColorBrush(
                    entry.Kind == TavernLogKind.Output ? PrimaryTextColor : color),
            });

        }

        /// <summary>
        /// 自动跟随下我们主动滚到的位置。
        /// 用它区分「用户往上拖了」与「刚追加了一行、内容变长」——
        /// 只看「离底部多远」的话，酒馆刷屏时会一路把自己判成「已暂停跟随」。
        /// </summary>
        private double _followTarget;

        private void ScrollToEnd()
        {
            if (_lines.Count == 0) return;
            LogList.ScrollIntoView(_lines[^1]);
            _followTarget = _scroll?.VerticalOffset ?? 0;
        }

        private void LogScroll_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
        {
            if (sender is not ScrollViewer scroll || !IsLoaded || _lines.Count == 0) return;
            // ScrollIntoView 只保证最后一行可见，底部仍可能剩余 ListView 的留白。
            if (scroll.VerticalOffset >= scroll.ScrollableHeight - LogList.Padding.Bottom - 8)
            {
                _followTarget = scroll.VerticalOffset;
                if (!_autoFollow) ResumeFollow();
            }
            else if (_autoFollow)
            {
                if (scroll.VerticalOffset < _followTarget - 8) SetFollow(false);
                else _followTarget = Math.Max(_followTarget, scroll.VerticalOffset);
            }
        }

        private void SetFollow(bool follow)
        {
            _autoFollow = follow;
            FollowButton.Visibility = follow ? Visibility.Collapsed : Visibility.Visible;
            if (follow) _unread = 0;
            FollowStateText.Text = _unread > 0 ? L.F("Console.Log.Unread.Text", _unread) :
                L.Get(follow ? "Console.Log.Following" : "Console.Log.Paused");
        }

        private void Follow_Click(object sender, RoutedEventArgs e) => ResumeFollow();

        private void ResumeFollow()
        {
            bool refresh = _unread > 0;
            SetFollow(true);
            if (refresh) RenderLogs();
            else ScrollToEnd();
        }

        private void Clear_Click(object sender, RoutedEventArgs e) => TavernRuntime.ClearLogs();

        private async void Export_Click(object sender, RoutedEventArgs e)
        {
            string directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Temp",
                "astrabrew-launcher");
            Directory.CreateDirectory(directory);

            string path = Path.Combine(
                directory,
                $"tavern-console-{DateTime.Now:yyyyMMdd-HHmmss}.log");

            try
            {
                var builder = new StringBuilder();

                foreach (TavernLogEntry entry in TavernRuntime.Logs)
                {
                    builder.AppendLine(
                        $"{entry.Time:HH:mm:ss}  {entry.Kind.ToString().ToUpperInvariant(),-7}{entry.Display}");
                }

                await File.WriteAllTextAsync(path, builder.ToString());
                AppNotify.Success(L.Get("Console.Export.Ok.Title"), path);
            }
            catch (Exception ex)
            {
                AppNotify.Error(L.Get("Console.Export.Fail.Title"), ex.Message);
            }
        }
    }
}
