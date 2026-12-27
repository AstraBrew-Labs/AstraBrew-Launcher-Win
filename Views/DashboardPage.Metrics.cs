using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using AstraBrew_Launcher.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AstraBrew_Launcher.Views
{
    public sealed partial class DashboardPage
    {
        private MetricsContext? _metricsContext;
        private int _metricsGeneration;

        private void UpdateMetricsContext()
        {
            if (IsLoaded && _metricsContext != MetricsContext.Current && App.MainWindow?.Startup.Ready.IsCompletedSuccessfully == true)
                _ = RefreshMetricsAsync(false);
        }

        private async Task RefreshMetricsAsync(bool force)
        {
            var context = MetricsContext.Current;
            int generation = ++_metricsGeneration;
            if (_metricsContext != context)
            {
                _metricsContext = context;
                _lastMetrics = null;
                ExtensionsValue.Text = CharactersCount.Text = DiskValue.Text = RequestsValue.Text = "—";
                CharactersUnit.Visibility = Visibility.Collapsed;
                ExtensionsCaption.Text = CharactersCaption.Text = DiskCaption.Text = string.Empty;
                LastSyncText.Text = L.Get("Dashboard.Stats.Loading.Text");
                ToolTipService.SetToolTip(RequestsValue, null);
            }
            try
            {
                var task = TavernMetricsService.CollectAsync(context, force);
                var result = await task;
                if (IsLoaded && generation == _metricsGeneration && context == MetricsContext.Current && TavernMetricsService.IsCurrent(task))
                    ApplyMetrics(result);
            }
            catch (Exception ex)
            {
                RuntimeLog.Warn($"metrics {ex.GetType().Name}");
                if (IsLoaded && generation == _metricsGeneration) LastSyncText.Text = L.Get("Dashboard.Stats.Failed.Text");
            }
        }

        /// <summary>把采集结果铺到四张卡上。</summary>
        private TavernMetrics? _lastMetrics;

        private void ApplyMetrics(TavernMetrics metrics)
        {
            if (ExtensionsValue is null)
            {
                return;
            }

            _lastMetrics = metrics;

            int extensions = metrics.BuiltinExtensions + metrics.ThirdPartyExtensions;

            ExtensionsValue.Text = extensions.ToString();
            ExtensionsCaption.Text = extensions == 0
                ? L.Get("Dashboard.Metric.Extensions.None")
                : L.F("Dashboard.Metric.Extensions.Count", metrics.BuiltinExtensions, metrics.ThirdPartyExtensions);

            CharactersUnit.Text = L.GetOrEmpty("Dashboard.Metric.Cards.Unit");
            CharactersCount.Text = metrics.CharacterCount.ToString();
            CharactersUnit.Visibility = metrics.CharacterCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            CharactersCaption.Text = metrics.CharacterCount == 0
                ? L.Get("Dashboard.Metric.Cards.None")
                : L.F("Dashboard.Metric.Cards.Total", TavernMetricsService.FormatSize(metrics.CharacterBytes));

            DiskValue.Text = TavernMetricsService.FormatSize(metrics.TotalBytes);
            DiskCaption.Text = L.F(
                "Dashboard.Metric.Disk.Breakdown",
                TavernMetricsService.FormatSize(metrics.InstallBytes),
                TavernMetricsService.FormatSize(metrics.DataBytes));

            RequestsValue.Text = TavernInstances.IsTauri ? TavernRuntime.State.Pid?.ToString() ?? "—" : metrics.AccessLogEnabled ? metrics.TodayConnections.ToString() : "—";
            ToolTipService.SetToolTip(
                RequestsValue,
                TavernInstances.IsTauri ? null : metrics.AccessLogEnabled
                    ? L.Get("Dashboard.Metric.Requests.Tip")
                    : L.Get("Dashboard.Metric.Requests.TipOff"));

            LastSyncText.Text = L.F("Dashboard.Metrics.LastSync", $"{metrics.SampledAt:HH:mm:ss}");
        }

        /// <summary>
        /// 子进程的内存与 CPU。没在跑就清空——显示上一次的残留值会让人以为服务还在跑。
        /// </summary>
        private void UpdateProcessMetrics()
        {
            if (MemoryValue is null)
            {
                return;
            }

            TavernProcessState state = TavernRuntime.State;

            if (!state.IsRunning)
            {
                MemoryValue.Text = "—";
                CpuValue.Text = "—";
                StartupValue.Text = state.StartupSeconds is { } last ? $"{last:0.0} s" : "—";
                return;
            }

            // PM2 托管时 LiveProcess 为空，只能按状态里的 pid 现开一个句柄
            (long memory, double? cpu) = state.ManagedByPm2
                ? TavernMetricsService.SampleProcess(state.Pid)
                : TavernMetricsService.SampleProcess();

            MemoryValue.Text = memory > 0 ? TavernMetricsService.FormatSize(memory) : "—";
            CpuValue.Text = cpu is { } percent ? $"{percent:0.0}%" : "—";
            StartupValue.Text = state.StartupSeconds is { } seconds ? $"{seconds:0.0} s" : "—";
        }
    }
}
