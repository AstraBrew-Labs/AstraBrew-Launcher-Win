using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AstraBrew_Launcher.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AstraBrew_Launcher.Views.Onboarding
{
    /// <summary>
    /// 第 4 步：添加酒馆实例。
    ///
    /// 两条路互斥但殊途同归——**只要有一个可运行的实例被启用**，就能点「完成」结束引导。
    /// · 本地：扫描或手动添加，缺依赖的可以就地补装；
    /// · 内置：下载 + 装依赖 + 自动启用，复用 <see cref="TavernInstaller"/> 的全套进度事件。
    /// </summary>
    public sealed partial class OnboardingStep4Instance : UserControl, IOnboardingStep
    {
        public event EventHandler? StateChanged;

        /// <summary>用户点「返回第 3 步」时抛出，由外壳负责切步骤。</summary>
        public event EventHandler? BackToRuntimeRequested;

        private CancellationTokenSource? _cts;

        private bool _busy;

        private bool _enabled;

        private bool _scanHooked;

        private BuiltinSetupPlan? _plan;

        public OnboardingStep4Instance()
        {
            InitializeComponent();
        }

        public bool CanContinue => _enabled && !_busy;

        public bool IsBusy => _busy;

        public string? BlockingReason => _enabled
            ? _busy ? L.Get("Setup.S4.Blocking.Busy") : null
            : L.Get("Setup.S4.Blocking.PickOne");

        // ==================== 生命周期 ====================

        public async Task EnterAsync(CancellationToken token)
        {
            _cts?.Dispose();
            _cts = CancellationTokenSource.CreateLinkedTokenSource(token);

            HookScan();

            // 已经有一个能跑的实例（例如用户之前装过），直接算完成
            TavernInstances.ReloadBuiltin();
            _enabled = !TavernInstances.IsTauri && TavernInstances.Current.IsInstalled && TavernInstances.Current.DepsReady;
            RenderLocals();
            RefreshBuiltinActions();
            RaiseState();

            await Task.CompletedTask;
        }

        public void Leave()
        {
            _cts?.Cancel();
            UnhookScan();
            _busy = false;
        }

        public void Reset()
        {
            UnhookScan();

            _busy = false;
            _enabled = false;
            _plan = null;

            LocalPanel.Visibility = Visibility.Collapsed;
            BuiltinPanel.Visibility = Visibility.Collapsed;
            BuiltinProgressPanel.Visibility = Visibility.Collapsed;
            InstallDepsButton.Visibility = Visibility.Collapsed;
            BackToRuntimeButton.Visibility = Visibility.Collapsed;
            BuiltinEnabledBadge.Visibility = Visibility.Collapsed;
            InstallBuiltinButton.Visibility = Visibility.Visible;

            LocalListHost.Children.Clear();
            ScanButton.Content = L.Get("Setup.S4.Scan.Button");
            ScanStatusText.Text = L.Get("Setup.S4.Scan.Hint");

            OptionLocal.IsChecked = false;
            OptionBuiltin.IsChecked = false;

            StateText.Text = L.Get("Setup.S4.State.Pick");
            RaiseState();
        }

        private void RaiseState() => StateChanged?.Invoke(this, EventArgs.Empty);

        private void SetBusy(bool busy)
        {
            _busy = busy;
            RaiseState();
        }

        // ==================== 模式选择 ====================

        private async void Mode_Checked(object sender, RoutedEventArgs e)
        {
            if (LocalPanel is null)
            {
                return;
            }

            bool local = OptionLocal.IsChecked == true;

            LocalPanel.Visibility = local ? Visibility.Visible : Visibility.Collapsed;
            BuiltinPanel.Visibility = local ? Visibility.Collapsed : Visibility.Visible;

            if (local)
            {
                // 直接点「本地」进来时 ScanButton 从未刷新过文案，不初始化会是一颗空按钮
                Scan_Changed(this, EventArgs.Empty);
                StateText.Text = L.Get("Setup.S4.State.Scan");
                return;
            }

            // 已经启用过就别再让人「点下载并启用」——按钮这时是「已启用」徽标，根本没有那颗按钮
            StateText.Text = L.Get(BuiltinActive()
                ? "Setup.S4.State.BuiltinEnabled"
                : "Setup.S4.State.Download");

            await LoadBuiltinPlanAsync();
        }

        // ==================== 本地实例 ====================

        private void HookScan()
        {
            if (_scanHooked)
            {
                return;
            }

            InstanceScan.Changed += Scan_Changed;
            _scanHooked = true;
        }

        private void UnhookScan()
        {
            if (!_scanHooked)
            {
                return;
            }

            InstanceScan.Changed -= Scan_Changed;
            _scanHooked = false;
        }

        private void Scan_Changed(object? sender, EventArgs e)
        {
            if (!DispatcherQueue.HasThreadAccess)
            {
                DispatcherQueue.TryEnqueue(() => Scan_Changed(sender, e));
                return;
            }

            ScanSnapshot state = InstanceScan.State;

            ScanButton.Content = L.Get(state.IsRunning ? "Setup.S4.Scan.Stop" : "Setup.S4.Scan.Button");
            ScanStatusText.Text = state.IsRunning
                ? L.F("Setup.S4.Scan.Progress", state.Directories, state.Found, state.ElapsedLabel)
                : state.HasRun
                    ? L.F("Setup.S4.Scan.Done", state.Found, state.ElapsedLabel)
                    : L.Get("Setup.S4.Scan.Hint");

            RenderLocals();
        }

        private void Scan_Click(object sender, RoutedEventArgs e)
        {
            if (InstanceScan.IsRunning)
            {
                InstanceScan.Cancel();
                return;
            }

            HKickScan();
        }

        private void HKickScan()
        {
            HookScan();
            InstanceScan.Start();
            Scan_Changed(this, EventArgs.Empty);
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            // WinRT 的 FileOpenPicker 在未打包应用里会 E_FAIL / 挂起，统一走 Win32 对话框
            string[]? picked;

            try
            {
                picked = FilePicker.PickFiles(
                    App.MainWindow is null ? IntPtr.Zero : WindowNative.GetWindowHandle(App.MainWindow),
                    null,
                    "酒馆清单 (package.json)\0*.json\0所有文件 (*.*)\0*.*\0\0",
                    multiple: false);
            }
            catch (Exception ex)
            {
                AppNotify.Error(L.Get("Setup.S4.Notify.PickerFailed"), ex.Message);
                return;
            }

            if (picked is null || picked.Length == 0)
            {
                return;
            }

            string file = picked[0];

            LocalAddStatus status = OnboardingInstances.AddLocalAt(file, out TavernInstance? instance);

            switch (status)
            {
                case LocalAddStatus.Added:
                    AppNotify.Success(L.Get("Setup.S4.Notify.Added"), instance?.Path ?? file);
                    break;

                case LocalAddStatus.Duplicate:
                    AppNotify.Info(L.Get("Setup.S4.Notify.Already"), instance?.DisplayName ?? string.Empty);
                    break;

                case LocalAddStatus.Builtin:
                    AppNotify.Info(L.Get("Setup.S4.Notify.Builtin.Label"), L.Get("Setup.S4.Notify.Builtin.Body"));
                    break;

                case LocalAddStatus.NotTavern:
                    AppNotify.Warning(L.Get("Setup.S4.Notify.NotTavern.Label"), L.Get("Setup.S4.Notify.NotTavern.Body"));
                    break;

                default:
                    AppNotify.Error(L.Get("Setup.S4.Notify.Unreadable"), file);
                    break;
            }

            RenderLocals();
        }

        private void RenderLocals()
        {
            if (LocalListHost is null)
            {
                return;
            }

            LocalListHost.Children.Clear();

            IReadOnlyList<TavernInstance> locals = TavernInstances.Locals;

            if (locals.Count == 0)
            {
                LocalListHost.Children.Add(new TextBlock
                {
                    Margin = new Thickness(10, 12, 10, 12),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Res("TextFillColorTertiaryBrush"),
                    Text = L.Get(InstanceScan.IsRunning
                        ? "Setup.S4.List.Searching"
                        : "Setup.S4.List.Empty"),
                });

                return;
            }

            foreach (TavernInstance instance in locals)
            {
                LocalListHost.Children.Add(BuildLocalRow(instance));
            }
        }

        private UIElement BuildLocalRow(TavernInstance instance)
        {
            var grid = new Grid
            {
                Padding = new Thickness(8, 4, 8, 4),
                ColumnSpacing = 8,
            };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock
            {
                Text = $"{instance.DisplayName}",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
            });
            text.Children.Add(new TextBlock
            {
                Text = instance.Path,
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = Res("TextFillColorTertiaryBrush"),
            });
            grid.Children.Add(text);

            if (!instance.DepsReady)
            {
                var warn = new Border
                {
                    Padding = new Thickness(7, 2, 7, 3),
                    CornerRadius = new CornerRadius(8),
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x1F, 0xD8, 0x9B, 0x2B)),
                    Child = new TextBlock { Text = L.Get("Setup.S4.Row.MissingDeps"), FontSize = 10.5 },
                };
                Grid.SetColumn(warn, 1);
                grid.Children.Add(warn);
            }

            var enable = new Button
            {
                Content = L.Get(instance.DepsReady ? "Setup.S4.Row.Use" : "Setup.S4.Row.InstallDepsFirst"),
                VerticalAlignment = VerticalAlignment.Center,
            };

            enable.Click += async (_, _) => await EnableLocalAsync(instance);

            Grid.SetColumn(enable, 2);
            grid.Children.Add(enable);

            return grid;
        }

        private async Task EnableLocalAsync(TavernInstance instance)
        {
            if (_busy)
            {
                return;
            }

            if (!instance.DepsReady)
            {
                SetBusy(true);
                BuiltinProgressPanel.Visibility = Visibility.Visible;
                BuiltinProgressText.Text = L.Get("Setup.S4.Deps.Installing");

                var progress = new Progress<TavernInstallProgress>(value =>
                {
                    BuiltinBar.Value = value.Percent;
                    BuiltinProgressText.Text = string.IsNullOrWhiteSpace(value.Message)
                        ? $"{value.Percent:0}%"
                        : $"{value.Message} · {value.Percent:0}%";
                });

                try
                {
                    TavernInstallResult result = await OnboardingInstances.InstallLocalDependenciesAsync(
                        instance,
                        progress,
                        _cts?.Token ?? CancellationToken.None);

                    if (!result.Success)
                    {
                        AppNotify.Error(L.Get("Setup.S4.Notify.DepsFailed"), result.Message + (result.Hint is { Length: > 0 } hint ? " " + hint : string.Empty));
                        return;
                    }
                }
                finally
                {
                    SetBusy(false);
                    BuiltinProgressPanel.Visibility = Visibility.Collapsed;
                }
            }

            if (OnboardingInstances.Enable(instance))
            {
                _enabled = true;

                StateText.Text = L.F("Setup.S4.State.Enabled", instance.DisplayName);
                AppNotify.Success(L.Get("Setup.S4.Notify.Enabled"), instance.Path);
                RenderLocals();

                // 换成本地实例后，内置卡要回到「还能下载/使用」的样子
                RefreshBuiltinActions();
                RaiseState();
            }
            else
            {
                AppNotify.Warning(L.Get("Setup.S4.Notify.Unusable.Label"), L.Get("Setup.S4.Notify.Unusable.Body"));
            }
        }

        // ==================== 内置实例 ====================

        private async Task LoadBuiltinPlanAsync()
        {
            if (!OnboardingInstances.HasRuntimeForBuiltin(out string reason))
            {
                BuiltinInfoText.Text = reason;
                InstallBuiltinButton.Visibility = Visibility.Collapsed;
                BackToRuntimeButton.Visibility = Visibility.Visible;
                StateText.Text = L.Get("Setup.S4.Builtin.NeedRuntime");
                return;
            }

            InstallBuiltinButton.Visibility = Visibility.Visible;
            BackToRuntimeButton.Visibility = Visibility.Collapsed;
            BuiltinInfoText.Text = L.Get("Setup.S4.Builtin.Checking");

            if (TavernInstances.BuiltinInstalled)
            {
                RenderInstalledBuiltin();
                return;
            }

            // 版本解析**不跟步骤令牌走**：步骤重建、用户来回切一下，令牌就被取消，
            // 界面立刻显示「查版本失败」——这正是「自动获取经常失败、点下载却成功」的来源。
            // 这是个几十秒内结束的只读请求，脱离步骤生命周期、失败重试一次，比让它随时被掐断稳。
            Exception? failure = null;

            for (int attempt = 1; attempt <= 2; attempt++)
            {
                try
                {
                    _plan = await OnboardingInstances.PlanBuiltinAsync(CancellationToken.None);
                    failure = null;
                    break;
                }
                catch (Exception ex)
                {
                    failure = ex;
                    RuntimeLog.Info($"res.plan attempt={attempt} fail={ex.GetType().Name} msg={ex.Message}");

                    if (attempt < 2)
                    {
                        await Task.Delay(600);
                    }
                }
            }

            if (_plan is null)
            {
                BuiltinInfoText.Text = L.F("Setup.S4.Builtin.CheckFailed", failure?.Message ?? string.Empty);
                return;
            }

            BuiltinTitleText.Text = L.F("Setup.S4.Builtin.Title", _plan.Revision);
            BuiltinInfoText.Text = _plan.Note is { Length: > 0 } note
                ? L.F("Setup.S4.Builtin.PrepareWithNote", _plan.Revision, note)
                : L.F("Setup.S4.Builtin.Prepare", _plan.Revision);
            InstallBuiltinButton.Content = L.Get("Setup.S4.Builtin.Download");
        }

        private void RenderInstalledBuiltin()
        {
            BuiltinTitleText.Text = L.F("Setup.S4.Builtin.Title", TavernInstances.Builtin.Version);
            BuiltinInfoText.Text = L.Get(TavernInstances.BuiltinRunnable
                ? "Setup.S4.Builtin.Ready"
                : "Setup.S4.Builtin.NeedsDeps");

            // 只改文字，不替换整个 Content：以前赋字符串会把里面的图标一起顶掉
            InstallBuiltinText.Text = L.Get(TavernInstances.BuiltinRunnable
                ? "Setup.S4.Row.Use"
                : "Setup.S4.Builtin.Download");

            RefreshBuiltinActions();
        }

        /// <summary>
        /// 按「当前用的就是内置实例、而且它跑得起来」决定显示哪一组操作：
        /// 已启用 → 只留一枚「已启用」徽标（不可点，避免用户以为还要再点一次）；
        /// 有代码缺依赖 → 「安装依赖」；否则 → 「使用」/「下载并安装」。
        /// </summary>
        /// <summary>「当前用的就是内置实例、而且它跑得起来」——按钮与提示都按这个分流。</summary>
        private static bool BuiltinActive()
        {
            TavernInstance current = TavernInstances.Current;

            return !current.IsTauri && current.Kind == TavernInstanceKind.Builtin
                && current.IsInstalled
                && current.DepsReady;
        }

        private void RefreshBuiltinActions()
        {
            bool active = BuiltinActive();

            BuiltinEnabledBadge.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            InstallBuiltinButton.Visibility = active ? Visibility.Collapsed : Visibility.Visible;

            InstallDepsButton.Visibility = !active
                && TavernInstances.BuiltinInstalled
                && !TavernInstances.BuiltinRunnable
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }

        private async void InstallBuiltin_Click(object sender, RoutedEventArgs e)
        {
            if (_busy)
            {
                return;
            }

            // 已装好：只做启用
            if (TavernInstances.BuiltinInstalled && TavernInstances.BuiltinRunnable)
            {
                ActivateBuiltin();
                return;
            }

            if (TavernInstances.BuiltinInstalled && !TavernInstances.BuiltinRunnable)
            {
                await InstallDepsAsync();
                return;
            }

            if (_plan is null)
            {
                await LoadBuiltinPlanAsync();

                if (_plan is null)
                {
                    return;
                }
            }

            SetBusy(true);
            BuiltinProgressPanel.Visibility = Visibility.Visible;
            BuiltinBar.Value = 0;
            BuiltinProgressText.Text = L.Get("Setup.S4.Builtin.Preparing");
            InstallBuiltinButton.IsEnabled = false;

            var progress = new Progress<TavernInstallProgress>(value =>
            {
                BuiltinBar.Value = Math.Clamp(value.Percent, 0, 100);
                BuiltinProgressText.Text = string.IsNullOrWhiteSpace(value.Detail)
                    ? $"{value.Message} · {value.Percent:0}%"
                    : $"{value.Message} · {value.Detail} · {value.Percent:0}%";
            });

            try
            {
                TavernInstallResult result = await OnboardingInstances.InstallBuiltinAsync(
                    _plan,
                    progress,
                    _cts?.Token ?? CancellationToken.None);

                if (result.Success && TavernInstances.BuiltinRunnable)
                {
                    BuiltinBar.Value = 100;
                    ActivateBuiltin();
                    return;
                }

                if (result.Success)
                {
                    // 克隆成功、依赖没装完：给一条更省事的补装路径
                    BuiltinProgressPanel.Visibility = Visibility.Collapsed;
                    RenderInstalledBuiltin();
                    AppNotify.Warning(
                        L.Get("Setup.S4.Notify.DownloadedNoDeps.Label"),
                        L.Get("Setup.S4.Notify.DownloadedNoDeps.Body"));
                    return;
                }

                BuiltinProgressText.Text = result.Message;
                AppNotify.Error(L.Get("Setup.S4.Notify.BuiltinFailed"), result.Message);
            }
            catch (OperationCanceledException)
            {
                // 用户切走 / 点了别处：安装器内部会自己收尾，这里只把界面恢复
                BuiltinProgressPanel.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                // async void 里漏出去的异常会直接杀掉进程。安装再失败也只是「没装成」，
                // 绝不能连累整个启动器——以前这里没有 catch，装完广播时一次 COMException
                // 就让窗口整个消失。
                RuntimeLog.Error($"onb.install crash: {ex.GetType().Name}: {ex.Message}");
                BuiltinProgressText.Text = ex.Message;
                AppNotify.Error(L.Get("Setup.S4.Notify.BuiltinFailed"), ex.Message);
            }
            finally
            {
                SetBusy(false);
                InstallBuiltinButton.IsEnabled = true;
            }
        }

        private async void InstallDeps_Click(object sender, RoutedEventArgs e) => await InstallDepsAsync();

        private async Task InstallDepsAsync()
        {
            if (_busy)
            {
                return;
            }

            SetBusy(true);
            BuiltinProgressPanel.Visibility = Visibility.Visible;
            BuiltinBar.Value = 0;
            BuiltinProgressText.Text = L.Get("Setup.S4.Deps.InstallingShort");

            var progress = new Progress<TavernInstallProgress>(value =>
            {
                BuiltinBar.Value = Math.Clamp(value.Percent, 0, 100);
                BuiltinProgressText.Text = $"{value.Message} · {value.Percent:0}%";
            });

            try
            {
                TavernInstallResult result = await OnboardingInstances.InstallBuiltinDependenciesAsync(
                    progress,
                    _cts?.Token ?? CancellationToken.None);

                if (result.Success && TavernInstances.BuiltinRunnable)
                {
                    ActivateBuiltin();
                }
                else
                {
                    AppNotify.Error(L.Get("Setup.S4.Notify.DepsFailedBundled"), result.Message);
                }
            }
            catch (OperationCanceledException)
            {
                BuiltinProgressPanel.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                // 同上：异常在这里就地消化，别让它把窗口带走
                RuntimeLog.Error($"onb.deps crash: {ex.GetType().Name}: {ex.Message}");
                AppNotify.Error(L.Get("Setup.S4.Notify.DepsFailedBundled"), ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void ActivateBuiltin()
        {
            if (OnboardingInstances.Enable(TavernInstances.Builtin))
            {
                _enabled = true;
                InstallDepsButton.Visibility = Visibility.Collapsed;

                StateText.Text = L.Get("Setup.S4.State.BuiltinEnabled");
                AppNotify.Success(L.Get("Setup.S4.Notify.BuiltinEnabled"), TavernInstances.Builtin.Path);
                RenderInstalledBuiltin();
                RaiseState();
            }
            else
            {
                AppNotify.Warning(
                    L.Get("Setup.S4.Notify.BuiltinUnusable.Title"),
                    L.Get("Setup.S4.Notify.BuiltinUnusable.Detail"));
            }
        }

        private void BackToRuntime_Click(object sender, RoutedEventArgs e)
        {
            BackToRuntimeRequested?.Invoke(this, EventArgs.Empty);
        }

        private static Brush Res(string key) =>
            Application.Current.Resources.TryGetValue(key, out object value) && value is Brush brush
                ? brush
                : new SolidColorBrush(Microsoft.UI.Colors.Gray);
    }
}
