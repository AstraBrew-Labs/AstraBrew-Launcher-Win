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
    /// <summary>
    /// 仪表盘：服务状态、运行指标、启动配置与快捷操作。
    ///
    /// 这里不放任何「样例数字」：服务状态与 PID 来自 <see cref="TavernRuntime"/>，
    /// 内存 / CPU 读子进程，扩展与角色卡数、目录体积现数磁盘，访问次数读酒馆自己写的
    /// access.log。改设置、改酒馆配置、在控制台启停之后，这一页都跟着变——
    /// 因为它读的全是那些页面写的那一份状态。
    /// </summary>
    public sealed partial class DashboardPage : Page
    {
        /// <summary>每秒刷新：运行时长、CPU、内存。磁盘类指标走 <see cref="TavernMetrics"/> 的缓存。</summary>
        private readonly DispatcherQueueTimer _tick;

        private Storyboard? _pulseStoryboard;

        /// <summary>程序回填共享状态时屏蔽回写，避免与配置页来回触发。</summary>
        private bool _syncing;

        /// <summary>程序回填版本下拉时屏蔽回写，避免把「同步」当成用户切换。</summary>
        private bool _syncingVersion;

        /// <summary>下拉框当前承载的清单快照，只有清单变化才重建控件。</summary>
        private string _versionSignature = string.Empty;

        public DashboardPage()
        {
            InitializeComponent();

            _tick = DispatcherQueue.CreateTimer();
            _tick.Interval = TimeSpan.FromSeconds(1);

            // 在 Loaded 统一同步一次，避免构造和首轮布局重复读取同一份状态。
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        // ==================== 生命周期 ====================

        internal bool TourPreview { get; init; }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            // 先减后加：同一页面重复 Loaded 时不该累积多份订阅
            TavernSettings.Changed -= Shared_Changed;
            TavernSettings.Changed += Shared_Changed;

            TavernInstances.Changed -= Instances_Changed;
            TavernInstances.Changed += Instances_Changed;

            AppReadiness.Changed -= Runtime_Changed;
            TavernRuntime.Changed -= Runtime_Changed;
            AppReadiness.Changed += Runtime_Changed;
            TavernRuntime.Changed += Runtime_Changed;

            LauncherSettings.Changed -= Settings_Changed;
            LauncherSettings.Changed += Settings_Changed;

            GlobalTavernConfig.Saved -= Config_Saved;
            GlobalTavernConfig.Saved += Config_Saved;

            DesktopWindow.Changed -= Desktop_Changed;
            DesktopWindow.Changed += Desktop_Changed;

            LanguageSwitch.LanguageChanged -= OnLanguageChanged;
            LanguageSwitch.LanguageChanged += OnLanguageChanged;

            SyncFromCatalog();
            SyncFromShared();
            ApplyModeVisibility();
            SyncServiceScope();
            SyncOpenTavernAction();
            SetServiceRunning();

            StartStatusPulse();
            _tick.Tick -= OnTick;
            _tick.Tick += OnTick;
            _tick.Start();

            // 重活推迟到启动遮罩撤掉之后：探测要起子进程、指标要数磁盘，
            // 和首帧渲染抢 CPU 时，低配机上会明显卡一下。
            if (!TourPreview) _ = PrimeAfterBootAsync();
        }

        /// <summary>
        /// 引导结束后的补刷。
        ///
        /// 仪表盘是在引导**之前**加载好的：那会儿 Git / Node 还没装、酒馆也还没下，
        /// 页面上写着「环境未就绪 / 没装酒馆」。引导里装完、启用完之后不重算一遍，
        /// 用户回来看到的就是一份过期的结论——以为引导白做了。
        /// </summary>
        public async Task RefreshAfterSetupAsync()
        {
            SyncFromCatalog();
            SyncFromShared();
            UpdateEnvironmentText();
            SyncServiceScope();
            SyncOpenTavernAction();
            SetServiceRunning();

            await SyncRuntimeLabelAsync();

            // force：绕过指标缓存，按当前磁盘重数一遍
            await RefreshMetricsAsync(force: true);
        }

        /// <summary>
        /// 首屏之后按「先环境、后指标」的顺序补数据：环境那一行是主卡上的关键信息，
        /// 指标卡空一会儿没人注意，但顺序反了会让两件事同时抢磁盘。
        /// </summary>
        private async Task PrimeAfterBootAsync()
        {
            try
            {
                if (App.MainWindow is { } window) await window.Startup.Ready;

                if (!IsLoaded)
                {
                    return;
                }

                await SyncRuntimeLabelAsync();

                if (IsLoaded)
                {
                    await RefreshMetricsAsync(force: false);
                }
            }
            catch (Exception)
            {
                // 补数据失败不该弹错：页面上的占位会自己显示「未检测」
            }
        }

        /// <summary>
        /// 换语言：页面上的静态文字由 <c>Loc</c> 重刷，
        /// 这里负责**由状态拼出来的那些**——服务状态、版本说明、模式说明、指标卡说明。
        /// 全部走「重新按当前状态渲染」，不碰任何设置值。
        /// </summary>
        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            if (_lastMetrics is { } metrics)
            {
                ApplyMetrics(metrics);
            }

            SyncFromCatalog();
            SyncFromShared();
            ApplyModeVisibility();
            SyncServiceScope();
            SetServiceRunning();

            // 快捷按钮的提示语跟着启动模式变，也得重写一遍，否则换语言后悬停还是旧语言
            SyncOpenTavernAction();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            TavernSettings.Changed -= Shared_Changed;
            TavernInstances.Changed -= Instances_Changed;
            AppReadiness.Changed -= Runtime_Changed;
            TavernRuntime.Changed -= Runtime_Changed;
            LauncherSettings.Changed -= Settings_Changed;
            GlobalTavernConfig.Saved -= Config_Saved;
            DesktopWindow.Changed -= Desktop_Changed;
            LanguageSwitch.LanguageChanged -= OnLanguageChanged;

            _tick.Stop();
            _tick.Tick -= OnTick;

            _pulseStoryboard?.Stop();
            _pulseStoryboard = null;
        }

        // ==================== 数据采集 ====================

        /// <summary>每秒一次：运行时长、子进程内存与 CPU。</summary>
        private void OnTick(DispatcherQueueTimer sender, object args)
        {
            UpdateUptime();
            UpdateProcessMetrics();
            if (TavernRuntime.State.State == TavernRunState.Starting) UpdateLaunchHelp();
        }

        /// <summary>
        /// 让版本行显示真实的 Node 版本：环境来源可能在设置里改过，
        /// 探测结果由 <see cref="RuntimeProbe"/> 缓存 30 秒，来回切页面不会反复拉进程。
        /// </summary>
        private async Task SyncRuntimeLabelAsync(bool force = false)
        {
            if (TavernInstances.IsTauri) { UpdateEnvironmentText(); SetServiceRunning(); return; }
            try
            {
                var source = LauncherSettings.Runtime;
                var request = RuntimeProbe.ProbeAsync(source, force);
                RuntimeEnvironment env = await request;
                if (!IsLoaded || LauncherSettings.Runtime != source || !RuntimeProbe.IsCurrent(source, request)) return;
                _shownSource = source;
                TavernInstances.SetRuntimeLabel(env.Node);

                // 酒馆跑起来要有 Node 与 npm；缺了任一项，启动按钮点了也只会失败
                AppReadiness.ApplyRuntime(env);
            }
            catch
            {
                // 探测失败保持「Node 未检测」
            }

            UpdateEnvironmentText();

            // 探测结果直接决定「启动」能不能点：没装 Node 时那颗按钮必须灰掉
            SetServiceRunning();
        }

        private void UpdateEnvironmentText()
        {
            if (RuntimeEnvText is null)
            {
                return;
            }

            bool builtin = LauncherSettings.Runtime == RuntimeSource.Builtin;
            string node = TavernInstances.Current.Node;

            RuntimeEnvText.Text = L.F(
                "Dashboard.Env.Line",
                L.Get(builtin ? "Dashboard.Env.Builtin.Label" : "Dashboard.Env.System.Label"),
                node);
            ToolTipService.SetToolTip(
                RuntimeEnvText,
                L.Get(builtin ? "Dashboard.Env.Builtin.Tip" : "Dashboard.Env.System.Tip"));

            if (TavernInstances.IsTauri)
            {
                RuntimeEnvText.Text = "WebView2 · " + (RuntimeProbe.DetectWebView2() ?? L.Get("Instance.State.NotInstalled"));
                ToolTipService.SetToolTip(RuntimeEnvText,L.Get(TauriData.DesktopHint));
            }
            string dataRoot = TavernRuntime.ResolveUserRoot();
            DataModeText.Text = L.Get(LauncherSettings.DataLocation == DataLocationMode.Global
                ? "Dashboard.Data.Global"
                : "Dashboard.Data.PerInstance");
            ToolTipService.SetToolTip(DataModeText, dataRoot);
        }

        // ==================== 共享状态 ====================

        /// <summary>
        /// 与酒馆配置页共用同一份设置：启动模式、默认浏览器、服务范围。
        /// 任一页面改动都会回到这里刷新控件，因此两边永远一致。
        /// </summary>
        private void SyncFromShared()
        {
            if (NormalModeRadio is null || ChromeRadio is null || LanRadio is null)
            {
                return;
            }

            _syncing = true;

            NormalModeRadio.IsChecked = TavernSettings.Mode == LaunchMode.Normal;
            DesktopModeRadio.IsChecked = TavernSettings.Mode == LaunchMode.Desktop;
            ServerModeRadio.IsChecked = TavernSettings.Mode == LaunchMode.Server;

            ChromeRadio.IsChecked = TavernSettings.Browser == BrowserKind.Chrome;
            EdgeRadio.IsChecked = TavernSettings.Browser == BrowserKind.Edge;
            FirefoxRadio.IsChecked = TavernSettings.Browser == BrowserKind.Firefox;
            SystemRadio.IsChecked = TavernSettings.Browser == BrowserKind.System;

            LanRadio.IsChecked = TavernSettings.Scope == ServiceScope.Lan;
            WanRadio.IsChecked = TavernSettings.Scope == ServiceScope.Wan;

            _syncing = false;

            // 「打开酒馆」的说法跟着启动模式变（浏览器 / 独立窗口 / 地址弹窗），
            // 以前这里写死「用 xxx 浏览器打开」，桌面模式下点下去开的是内嵌窗口
            SyncOpenTavernAction();

            ApplyBrowserAvailability();
            ApplyPrerequisiteState();
        }

        /// <summary>
        /// 版本切换与启动模式的前置条件。
        ///
        /// · 一个能跑的酒馆都没有时，「切换版本」列表里只有「未安装」那一项，
        ///   点了也只会弹依赖缺失——不如直接灰掉，让用户先去版本管理装一个。
        /// · 没有 config.yaml 时切启动模式是空操作：模式本身只写 settings.toml，
        ///   但服务器模式要往配置里写白名单，文件不在就什么也没写进去，
        ///   用户却以为「已经开了局域网/公网」。先让他去配置页生成一份再改。
        /// </summary>
        private void ApplyPrerequisiteState()
        {
            if (NormalModeRadio is null || VersionCombo is null)
            {
                return;
            }

            bool hasInstance = TavernInstances.AnyRunnable;
            bool hasConfig = TavernInstances.IsTauri || GlobalTavernConfig.HasGlobalConfig;

            VersionCombo.IsEnabled = hasInstance;
            ToolTipService.SetToolTip(
                VersionCombo,
                hasInstance ? null : L.Get("Dashboard.Version.NeedInstance"));

            NormalModeRadio.IsEnabled = hasConfig;
            DesktopModeRadio.IsEnabled = hasConfig;
            ServerModeRadio.IsEnabled = hasConfig;

            string? modeTip = hasConfig ? null : L.Get("Dashboard.Mode.NeedConfig");
            ToolTipService.SetToolTip(NormalModeRadio, modeTip);
            ToolTipService.SetToolTip(DesktopModeRadio, modeTip);
            ToolTipService.SetToolTip(ServerModeRadio, modeTip);

            // 服务模式（局域网 / 互联网）是启动方式的下级，但同样写 config.yaml 的 listen：
            // 文件不在时 SetScope 只是把值塞进 settings.toml，酒馆读不到白名单，
            // 用户却以为「局域网/公网已经放开了」。和启动方式一起禁。
            if (LanRadio is not null && WanRadio is not null)
            {
                string? scopeTip = hasConfig ? null : L.Get("Dashboard.Scope.NeedConfig");

                LanRadio.IsEnabled = hasConfig;
                WanRadio.IsEnabled = hasConfig;
                ToolTipService.SetToolTip(LanRadio, scopeTip);
                ToolTipService.SetToolTip(WanRadio, scopeTip);
            }
        }

        /// <summary>
        /// 没有酒馆配置文件（config.yaml）时，浏览器选择没地方落：
        /// 写不进文件，用户还会以为「改好了却一直用旧浏览器」。这种情况把整组禁掉，
        /// 并说清楚先去酒馆配置页生成 / 导入一份。
        /// </summary>
        private void ApplyBrowserAvailability()
        {
            if (ChromeRadio is null || BrowserHint is null)
            {
                return;
            }

            bool editable = !TavernInstances.IsTauri && GlobalTavernConfig.HasGlobalConfig;

            ChromeRadio.IsEnabled = editable;
            EdgeRadio.IsEnabled = editable;
            FirefoxRadio.IsEnabled = editable;
            SystemRadio.IsEnabled = editable;

            BrowserHint.Text = L.Get(!editable
                ? "Dashboard.Browser.Hint.NoConfig"
                : TavernSettings.Browser == BrowserKind.System
                    ? "Dashboard.Browser.Hint.System"
                    : "Dashboard.Browser.Hint.Custom");
        }

        private void Shared_Changed(object? sender, EventArgs e)
        {
            SyncFromShared();
            ApplyModeVisibility();
            SyncServiceScope();
            SyncEndpoint();
        }

        /// <summary>环境来源 / 数据存放改了：版本行与地址都要跟着动。</summary>
        private RuntimeSource? _shownSource;
        private void Settings_Changed(object? sender, EventArgs e)
        {
            UpdateEnvironmentText();
            SyncEndpoint();
            SyncServiceScope();
            UpdateMetricsContext();
            if (_shownSource != LauncherSettings.Runtime && App.MainWindow?.Startup.Ready.IsCompletedSuccessfully == true)
                _ = SyncRuntimeLabelAsync();
        }

        /// <summary>config.yaml 被写过（本页、配置页或恢复默认）：端口可能变了。</summary>
        private void Config_Saved(object? sender, EventArgs e)
        {
            if (DispatcherQueue.HasThreadAccess)
            {
                SyncEndpoint();
                SyncServiceScope();
                return;
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                SyncEndpoint();
                SyncServiceScope();
            });
        }

        /// <summary>运行状态呼吸光晕：进入 Decelerate、循环播放。</summary>
        private void StartStatusPulse()
        {
            if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled) return;
            if (_pulseStoryboard is not null)
            {
                return;
            }

            var animation = new DoubleAnimation
            {
                From = 0.28,
                To = 0,
                Duration = new Duration(TimeSpan.FromSeconds(1.6)),
                RepeatBehavior = RepeatBehavior.Forever,
            };
            Storyboard.SetTarget(animation, StatusHalo);
            Storyboard.SetTargetProperty(animation, "(UIElement.Opacity)");

            _pulseStoryboard = new Storyboard();
            _pulseStoryboard.Children.Add(animation);
            _pulseStoryboard.Begin();
        }

        private void StopStatusPulse()
        {
            _pulseStoryboard?.Stop();
            _pulseStoryboard = null;
        }

        // ==================== 页头 / 主卡操作 ====================

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            // 顺带按磁盘现状复核一遍实例：用户可能刚 git pull 过、或删了某个目录
            TavernInstances.ReloadBuiltin();

            foreach (TavernInstance instance in TavernInstances.Locals)
            {
                TavernInstances.ReloadLocal(instance);
            }

            await Task.WhenAll(RefreshMetricsAsync(force: true), SyncRuntimeLabelAsync(force: true));
            if (!IsLoaded) return;

            AppNotify.Success(
                L.Get("Dashboard.Notify.Metrics.Title"),
                L.Get("Dashboard.Notify.Metrics.Body"));
        }

        private void CopyEndpoint_Click(object sender, RoutedEventArgs e)
        {
            if (TavernInstances.IsTauri)
            {
                try { ShellFile.OpenFolder(Directory.CreateDirectory(Path.Combine(TauriData.Current.RuntimeDir,"logs")).FullName); }
                catch (Exception ex) { AppNotify.Warning("TauriTavern",ex.Message); }
                return;
            }
            var package = new DataPackage();
            package.SetText(EndpointText.Text);
            Clipboard.SetContent(package);

            FlashCopiedFeedback();
            AppNotify.Success(L.Get("Dashboard.Notify.Copied.Title"), EndpointText.Text);
        }

        private void FlashCopiedFeedback()
        {
            CopyFeedback.Opacity = 1;

            var fade = new DoubleAnimation
            {
                To = 0,
                BeginTime = TimeSpan.FromSeconds(1.1),
                Duration = new Duration(TimeSpan.FromSeconds(0.5)),
            };
            Storyboard.SetTarget(fade, CopyFeedback);
            Storyboard.SetTargetProperty(fade, "(UIElement.Opacity)");

            var storyboard = new Storyboard();
            storyboard.Children.Add(fade);
            storyboard.Begin();
        }

        /// <summary>主操作：没在跑就是「启动」，跑着就是「重启」。</summary>
        private async void PrimaryAction_Click(object sender, RoutedEventArgs e)
        {
            await AppReadiness.RunAsync();
        }

        private void Resolve_Click(object sender, RoutedEventArgs e) => LaunchHelp.Open();

        private void UpdateLaunchHelp()
        {
            var action = AppReadiness.Actions;
            string text = action.State == TavernRunState.Starting ? TavernRuntime.ProgressText :
                action.State == TavernRunState.Failed ? TavernRuntime.State.Error ?? string.Empty : string.Empty;
            LaunchHint.Text = text;
            LaunchHint.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            string? help = LaunchHelp.Label(action);
            ResolveButton.Content = help;
            ResolveButton.Visibility = help == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void Stop_Click(object sender, RoutedEventArgs e)
        {
            if (!TavernRuntime.CanRequestStop)
            {
                return;
            }

            if (TavernRuntime.State.Native)
            {
                await TauriStopDialog.ShowAsync(XamlRoot);
                return;
            }

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = L.Get("Dashboard.Notify.Stop.Title"),
                Content = L.F("Dashboard.Notify.Stop.Body", TavernRuntime.CurrentPort),
                PrimaryButtonText = L.Get("Dashboard.Notify.Stop.Confirm"),
                CloseButtonText = L.Get("Dashboard.Notify.Stop.Cancel"),
                DefaultButton = ContentDialogButton.Close,
            };

            // DefaultButton 会被模板套上框架 AccentButtonStyle，圆角取自 ControlCornerRadius（4）。
            // 在弹窗作用域里把它收到 8，让「取消」这颗强调按钮跟页面按钮同一个圆角。
            dialog.Resources["ControlCornerRadius"] = new CornerRadius(8);

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            await TavernRuntime.StopAsync();
        }

        private void OpenConsole_Click(object sender, RoutedEventArgs e)
        {
            App.MainWindow?.NavigateTo("console");
        }

        // ==================== 启动配置：酒馆版本 ====================

        private void Instances_Changed(object? sender, EventArgs e)
        {
            SyncFromShared();
            ApplyModeVisibility();
            SyncFromCatalog();
            UpdateEnvironmentText();

            UpdateMetricsContext();
            // 换了实例、装了新实例之后，「启动」能不能点要重算
            SetServiceRunning();
        }

        private void SyncFromCatalog()
        {
            if (VersionCombo is null || VersionTypeText is null || CurrentVersionValue is null)
            {
                return;
            }

            string signature = BuildVersionSignature();
            if (!string.Equals(signature, _versionSignature, StringComparison.Ordinal))
            {
                _versionSignature = signature;
                RebuildVersionCombo();
            }

            SelectCurrentInCombo();
            ShowInstanceDetails(TavernInstances.Current);
        }

        /// <summary>清单指纹：来源 + 版本 + 依赖状态，任一变化都要重建下拉项。</summary>
        private static string BuildVersionSignature()
        {
            var builder = new System.Text.StringBuilder();

            foreach (TavernInstance instance in TavernInstances.All)
            {
                builder.Append(instance.Kind)
                    .Append(':')
                    .Append(instance.Version)
                    .Append(':')
                    .Append(instance.DepsReady ? '1' : '0')
                    .Append('|');
            }

            return builder.ToString();
        }

        private void RebuildVersionCombo()
        {
            _syncingVersion = true;

            VersionCombo.Items.Clear();

            foreach (TavernInstance instance in TavernInstances.All)
            {
                VersionCombo.Items.Add(new ComboBoxItem
                {
                    Content = instance.IsTauri ? instance.DisplayLabel : instance.DisplayName,
                    Tag = instance,
                });
            }

            _syncingVersion = false;
        }

        /// <summary>把下拉框的选中项对齐到共享状态里的当前实例。</summary>
        private void SelectCurrentInCombo()
        {
            TavernInstance current = TavernInstances.Current;

            for (int i = 0; i < VersionCombo.Items.Count; i++)
            {
                if (VersionCombo.Items[i] is ComboBoxItem { Tag: TavernInstance instance }
                    && ReferenceEquals(instance, current))
                {
                    if (VersionCombo.SelectedIndex != i)
                    {
                        _syncingVersion = true;
                        VersionCombo.SelectedIndex = i;
                        _syncingVersion = false;
                    }

                    return;
                }
            }
        }

        private void ShowInstanceDetails(TavernInstance instance)
        {
            VersionTypeText.Text = instance.KindLabel;
            VersionKernelText.Text = L.F("Dashboard.Version.Kernel", instance.KernelLabel);
            VersionPathText.Text = instance.Path;
            VersionSizeText.Text = instance.Size;

            CurrentVersionValue.Text = instance.KernelLabel;
            CurrentVersionCaption.Text = BuildVersionCaption(instance);
        }

        private static string BuildVersionCaption(TavernInstance instance)
        {
            if (instance.IsTauri) return L.Get("Versions.TT.Native");
            if (instance.IsBuiltin)
            {
                if (!instance.IsInstalled)
                {
                    return L.Get("Dashboard.Version.NotInstalled");
                }

                // 依赖没装好的那份代码起不来，先让用户去补依赖，别显示「可更新」误导
                if (!TavernInstances.BuiltinDepsReady)
                {
                    return L.F("Dashboard.Version.MissingDeps", instance.DisplayName);
                }

                return instance.Version == TavernInstances.LatestStable
                    ? L.F("Dashboard.Version.Latest", instance.DisplayName)
                    : instance.Version == TavernInstances.StagingTag
                        ? L.F("Dashboard.Version.Dev", instance.DisplayName)
                        : L.F("Dashboard.Version.Updatable", instance.DisplayName, TavernInstances.LatestStable);
            }

            return instance.DepsReady
                ? L.F("Dashboard.Version.DepsReady", instance.DisplayName)
                : L.F("Dashboard.Version.DepsMissing", instance.DisplayName);
        }

        private void VersionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_syncingVersion)
            {
                return;
            }

            if (VersionCombo.SelectedItem is not ComboBoxItem { Tag: TavernInstance instance })
            {
                return;
            }

            // 缺少依赖的实例不允许成为当前实例（内置的也一样）：
            // 把选择弹回原处并说明原因
            if (!instance.DepsReady)
            {
                AppNotify.Warning(
                    L.Get("Dashboard.Notify.DepsMissing.Title"),
                    L.F(
                        "Dashboard.Notify.DepsMissing.Body",
                        instance.DisplayName,
                        TavernInstances.Current.DisplayName));

                SelectCurrentInCombo();
                return;
            }

            if (ReferenceEquals(instance, TavernInstances.Current))
            {
                return;
            }

            TavernInstances.Use(instance);
            if (TavernInstances.Current != instance) { SelectCurrentInCombo(); return; }

            // 换实例就换了数据目录（实例模式）或配置来源，地址与指标跟着重算
            SyncEndpoint();
            UpdateEnvironmentText();
            UpdateMetricsContext();

            AppNotify.Success(
                L.Get("Dashboard.Notify.Switched.Title"),
                instance.IsTauri ? instance.DisplayLabel : instance.IsBuiltin
                    ? L.F("Dashboard.Notify.Switched.Builtin", instance.KernelLabel)
                    : L.F("Dashboard.Notify.Switched.Local", instance.KernelLabel, instance.Path));
        }

        private void RescanVersions_Click(object sender, RoutedEventArgs e)
        {
            TavernInstances.ReloadBuiltin();

            foreach (TavernInstance instance in TavernInstances.Locals)
            {
                TavernInstances.ReloadLocal(instance);
            }

            SyncFromCatalog();
            _ = RefreshMetricsAsync(force: true);

            int missing = 0;
            foreach (TavernInstance instance in TavernInstances.Locals)
            {
                if (!instance.DepsReady)
                {
                    missing++;
                }
            }

            AppNotify.Success(
                L.Get("Dashboard.Notify.Rescan.Title"),
                missing == 0
                    ? L.F("Dashboard.Notify.Rescan.Ok", TavernInstances.Locals.Count)
                    : L.F("Dashboard.Notify.Rescan.Missing", TavernInstances.Locals.Count, missing));
        }

        private void ManageVersions_Click(object sender, RoutedEventArgs e)
        {
            App.MainWindow?.NavigateTo("versions");
        }

        // ==================== 启动配置：模式 / 浏览器 / 范围 ====================

        /// <summary>启动模式切换：普通 / 桌面 / 服务器三种面板互斥显示。</summary>
        private void Mode_Checked(object sender, RoutedEventArgs e)
        {
            if (NormalModePanel is null)
            {
                return;
            }

            if (!_syncing)
            {
                TavernSettings.Mode = ServerModeRadio.IsChecked == true
                    ? LaunchMode.Server
                    : DesktopModeRadio.IsChecked == true
                        ? LaunchMode.Desktop
                        : LaunchMode.Normal;

                ApplyModeVisibility();
                SyncEndpoint();
                SyncServiceScope();
            }
        }

        private void ApplyModeVisibility()
        {
            if (NormalModePanel is null)
            {
                return;
            }

            bool native = TavernInstances.IsTauri;
            NormalModeRadio.Visibility = ServerModeRadio.Visibility = native ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetColumn(DesktopModeRadio,native ? 0 : 1);
            Grid.SetColumnSpan(DesktopModeRadio,native ? 3 : 1);
            if (DesktopTitle != null)
            {
                Controls.Loc.SetText(DesktopTitle,native ? "Versions.TT.Native" : "Dashboard.Mode.Desktop.Title");
                Controls.Loc.SetText(DesktopHint,native ? TauriData.DesktopHint : "Dashboard.Mode.Desktop.Hint");
            }
            bool normal = NormalModeRadio.IsChecked == true;
            bool desktop = DesktopModeRadio.IsChecked == true;
            bool server = ServerModeRadio.IsChecked == true;

            NormalModePanel.Visibility = normal ? Visibility.Visible : Visibility.Collapsed;
            DesktopModePanel.Visibility = desktop ? Visibility.Visible : Visibility.Collapsed;
            ServerModePanel.Visibility = server ? Visibility.Visible : Visibility.Collapsed;

            ModeSettingsTag.Text = L.Get(normal
                ? "Dashboard.Mode.Normal.Label"
                : desktop ? "Dashboard.Mode.Desktop.Label" : "Dashboard.Mode.Server.Label");

            if (ModeDescriptionText is not null)
            {
                ModeDescriptionText.Text = L.Get(native ? "Versions.TT.Native" : normal
                    ? "Dashboard.Mode.Normal.Hint"
                    : desktop ? "Dashboard.Mode.Desktop.Hint" : "Dashboard.Mode.Server.Hint");
            }
        }

        private void ServiceScope_Checked(object sender, RoutedEventArgs e)
        {
            if (AccessAddressText is null)
            {
                return;
            }

            // 外部同步引起的选中：Shared_Changed 已经刷过地址了，别再算一遍
            if (_syncing)
            {
                return;
            }

            // 没有配置文件时不许改服务模式：控件已经灰了，这里兜住
            // 「灰掉之前就已经点下去」以及键盘、程序化赋值这些路径——弹回原来的选中项。
            if (!GlobalTavernConfig.HasGlobalConfig)
            {
                _syncing = true;
                LanRadio.IsChecked = TavernSettings.Scope == ServiceScope.Lan;
                WanRadio.IsChecked = TavernSettings.Scope == ServiceScope.Wan;
                _syncing = false;
                return;
            }

            // 写文件这一步收在 TavernSettings.SetScope 里，
            // 与「设置 → 服务范围」走同一条路，两边不会再各写各的。
            // 值真的变了它会发 Changed，由 Shared_Changed 统一刷新地址——
            // 这里再调一次 SyncServiceScope 等于把同一件事做两遍。
            TavernSettings.SetScope(LanRadio.IsChecked == true ? ServiceScope.Lan : ServiceScope.Wan);
        }

        /// <summary>局域网 / 互联网：都显示本机真实地址，区别只在于「能不能从外面连进来」。</summary>
        private void SyncServiceScope()
        {
            if (TavernInstances.IsTauri || AccessAddressText is null)
            {
                return;
            }

            bool lan = LanRadio.IsChecked != false;
            int port = TavernRuntime.CurrentPort;

            (string? v4, _) = NetworkInfo.LocalAddresses();

            // 复用这次读到的 v4：HttpUrl(port) 会再枚举一遍网卡（100 ms 起步）
            AccessAddressText.Text = NetworkInfo.HttpUrl(port, v4);
            ServiceScopeHint.Text = lan
                ? L.Get("Dashboard.Scope.Lan.Hint")
                : L.Get(v4 is null ? "Dashboard.Scope.Wan.NoLan" : "Dashboard.Scope.Wan.Hint");
        }

        private void Browser_Checked(object sender, RoutedEventArgs e)
        {
            if (OpenTavernHint is null)
            {
                return;
            }

            if (!_syncing)
            {
                // 四个 chip 一一对应四种取值；都未选中只可能是同步过程中的中间态
                BrowserKind browser = SystemRadio.IsChecked == true
                    ? BrowserKind.System
                    : EdgeRadio.IsChecked == true
                        ? BrowserKind.Edge
                        : FirefoxRadio.IsChecked == true
                            ? BrowserKind.Firefox
                            : ChromeRadio.IsChecked == true
                                ? BrowserKind.Chrome
                                : BrowserKind.System;

                TavernSettings.Browser = browser;

                // 专属浏览器是酒馆自己的配置（browserLaunch.browser），顺手写回文件
                GlobalTavernConfig.PatchScalar("browserLaunch.browser", BrowserKey(browser));
            }

            OpenTavernHint.Text = L.F("Dashboard.Action.OpenWith", TavernSettings.BrowserName);

            ApplyBrowserAvailability();
        }

        private static string BrowserKey(BrowserKind browser) => browser switch
        {
            BrowserKind.Edge => "edge",
            BrowserKind.Firefox => "firefox",
            BrowserKind.System => "default",
            _ => "chrome",
        };

        /// <summary>主卡对外展示的地址：服务器模式下跟随服务模式，否则是本机回环地址。</summary>
        private void SyncEndpoint()
        {
            if (EndpointText is null || ServerModeRadio is null)
            {
                return;
            }

            bool native = TavernInstances.IsTauri;
            if (EndpointCopy == null || Qa5Label == null) return;
            Controls.Loc.SetText(Qa5Label,native ? "Versions.TT.Logs" : "Dashboard.Action.CopyEndpoint.Label");
            Controls.Loc.SetText(Qa5Hint,native ? "Versions.TT.Native" : "Dashboard.Action.CopyEndpoint.Hint");
            Controls.Loc.SetName(Qa5,native ? "Versions.TT.Logs" : "Dashboard.A11y.CopyEndpoint");
            EndpointCopy.Visibility = native ? Visibility.Collapsed : Visibility.Visible;
            if (native)
            {
                EndpointText.Text = L.Get("Versions.TT.Native");
                return;
            }
            int port = TavernRuntime.CurrentPort;
            bool server = ServerModeRadio.IsChecked == true;

            EndpointText.Text = server && AccessAddressText is not null
                ? AccessAddressText.Text
                : $"http://127.0.0.1:{port}";
        }

        // ==================== 快捷操作 ====================

        /// <summary>桌面窗口开了 / 关了：说明文字与主卡上的入口跟着变。</summary>
        private void Desktop_Changed(object? sender, EventArgs e) => SyncOpenTavernAction();

        /// <summary>
        /// 「打开酒馆」在三种模式下是三件事，说明文字必须跟着改：
        /// 普通模式交给浏览器、桌面模式开（或唤回）内嵌窗口、服务器模式弹地址表。
        /// </summary>
        private void SyncOpenTavernAction()
        {
            if (OpenTavernHint is null)
            {
                return;
            }

            switch (TavernSettings.Mode)
            {
                case LaunchMode.Desktop:
                    OpenTavernHint.Text = L.Get(TavernInstances.IsTauri ? "Versions.TT.Native" : DesktopWindow.IsOpen
                        ? "Dashboard.Open.Desktop.Focused"
                        : "Dashboard.Open.Desktop.Closed");
                    break;

                case LaunchMode.Server:
                    OpenTavernHint.Text = L.Get("Dashboard.Open.Server");
                    break;

                default:
                    OpenTavernHint.Text = L.F("Dashboard.Action.OpenWith", TavernSettings.BrowserName);
                    break;
            }

            if (HeroOpenButton is not null)
            {
                // 服务跑起来之后主卡上就得有入口：桌面模式开/唤回窗口，服务器模式弹访问地址，
                // 普通模式用浏览器打开。停下时收起——没进程可开的时候点它只会弹一句「还没启动」
                Visibility open = TavernRuntime.IsRunning ? Visibility.Visible : Visibility.Collapsed;

                HeroOpenButton.Visibility = open;

                // 分隔线只是这颗按钮的陪衬：按钮不在，它就跟着收起，别在启停两颗按钮右边留一根孤线
                if (OpenDivider is not null)
                {
                    OpenDivider.Visibility = open;
                }

                // 三种模式都是「访问酒馆」这一个动作，区别只体现在图标与提示上：
                // 图标沿用「默认启动方式」里那三颗（地球 = 浏览器、窗口 = 桌面、设备 = 服务器），
                // 用户在同一套界面里看到的是同一套符号，不会以为点了别的东西。
                string glyph = TavernSettings.Mode switch
                {
                    LaunchMode.Desktop => "\uE7F4",
                    LaunchMode.Server => "\uE968",
                    _ => "\uE774",
                };

                if (HeroOpenText is not null && HeroOpenGlyph is not null)
                {
                    HeroOpenText.Text = L.Get("Dashboard.Action.OpenTavern.Label");
                    HeroOpenGlyph.Glyph = glyph;

                    ToolTipService.SetToolTip(
                        HeroOpenButton,
                        TavernSettings.Mode switch
                        {
                            LaunchMode.Desktop => L.Get("Dash.Open.Desktop"),
                            LaunchMode.Server => L.Get("Dash.Open.Server"),
                            _ => L.Get("Dash.Open.Normal"),
                        });
                }

                if (Qa1Text is not null && Qa1Glyph is not null)
                {
                    Qa1Text.Text = L.Get("Dashboard.Action.OpenTavern.Label");
                    Qa1Glyph.Glyph = glyph;
                }
            }
        }

        private async void OpenTavern_Click(object sender, RoutedEventArgs e)
        {
            if (!TavernRuntime.IsRunning)
            {
                AppNotify.Info(
                    L.Get("Dash.NotRunning.Title"),
                    L.Get("Dash.NotRunning.Body"),
                    L.Get("Dash.NotRunning.Action"),
                    () =>
                    {
                        if (TavernRuntime.IsRunning || TavernRuntime.State.IsBusy) return;
                        if (AppReadiness.Actions.CanStart) _ = AppReadiness.RunAsync();
                        else LaunchHelp.Open();
                    });
                return;
            }

            if (TavernInstances.IsTauri) { TavernRuntime.OpenNative(); return; }
            string url = EndpointText.Text;

            // 服务器模式：酒馆本来就是给别的设备用的，在本机再开一个页面不如把地址摆出来
            if (TavernSettings.Mode == LaunchMode.Server)
            {
                await TavernAccessDialog.ShowAsync(XamlRoot, ActualTheme);
                return;
            }

            bool windowOpen = DesktopWindow.IsOpen;

            // 桌面模式开内嵌窗口（已经在跑就只唤到前台），普通模式仍用浏览器
            if (DesktopWindow.OpenTavern(url, out string detail))
            {
                string title = TavernSettings.Mode == LaunchMode.Desktop
                    ? L.Get(windowOpen ? "Dash.Opened.DesktopFront" : "Dash.Opened.Desktop")
                    : L.Get("Dash.Opened.Browser");

                AppNotify.Success(title, $"{url} · {detail}");
                return;
            }

            AppNotify.Error(L.Get("Dash.OpenFail.Title"), $"{url} · {detail}");
        }

        private async void OpenDataDir_Click(object sender, RoutedEventArgs e)
        {
            if (TavernSharing.NeedsPreparation && !await TavernSharing.PrepareAsync(XamlRoot)) return;
            string path = TavernRuntime.ResolveUserRoot();

            if (!Directory.Exists(path))
            {
                AppNotify.Warning(L.Get("Dash.DataDirMissing.Title"), L.F("Dash.DataDirMissing.Body", path));
                return;
            }

            try
            {
                ShellFile.OpenFolder(path);
                AppNotify.Success(L.Get("Dash.DataDirOpened"), path);
            }
            catch (Exception ex)
            {
                AppNotify.Error(L.Get("Dash.DataDirFail.Title"), ex.Message);
            }
        }

        /// <summary>
        /// 导入角色卡：选 PNG / JSON 直接复制进酒馆的 characters 目录。
        /// 复制完刷新一次指标——卡片数字应该当场变，而不是等下次进页面。
        /// </summary>
        private async void ImportCard_Click(object sender, RoutedEventArgs e)
        {
            string target = TavernLibrary.CharactersDirectory();

            string[]? picked;

            try
            {
                // WinRT 的 FileOpenPicker 在未打包应用里会 E_FAIL / 挂起，统一走 Win32 对话框
                picked = FilePicker.PickFiles(
                    App.MainWindow is null ? IntPtr.Zero : WindowNative.GetWindowHandle(App.MainWindow),
                    null,
                    "角色卡 (*.png;*.json)\0*.png;*.json\0所有文件 (*.*)\0*.*\0\0",
                    multiple: true);
            }
            catch (Exception ex)
            {
                RuntimeLog.Error(
                    $"dash.import picker failed: {ex.GetType().Name} " +
                    $"0x{ex.HResult:X8} {ex.Message}");
                AppNotify.Error(L.Get("Dash.PickerFail.Title"), ex.Message);
                return;
            }

            if (picked is null || picked.Length == 0)
            {
                return;
            }

            int copied = 0;
            string? firstError = null;

            try
            {
                Directory.CreateDirectory(target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppNotify.Error(L.Get("Dash.CardsNotWritable.Title"), $"{target}: {ex.Message}");
                return;
            }

            foreach (string source in picked)
            {
                try
                {
                    File.Copy(source, UniquePath(target, Path.GetFileName(source)), overwrite: false);
                    copied++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    firstError ??= ex.Message;
                }
            }

            if (copied == 0)
            {
                AppNotify.Error(L.Get("Dash.ImportFail.Title"), firstError ?? L.Get("Dash.Import.None"));
                return;
            }

            AppNotify.Success(
                L.F("Dash.ImportOk.Title", copied),
                firstError is null
                    ? L.Get("Dash.ImportOk.Body")
                    : L.F("Dash.Import.Partial", picked.Length - copied, firstError));

            await RefreshMetricsAsync(force: true);
        }

        /// <summary>同名文件不覆盖：加「(2)」后缀，避免把用户已有的卡顶掉。</summary>
        private static string UniquePath(string directory, string fileName)
        {
            string path = Path.Combine(directory, fileName);

            if (!File.Exists(path))
            {
                return path;
            }

            string stem = Path.GetFileNameWithoutExtension(fileName);
            string extension = Path.GetExtension(fileName);

            for (int index = 2; index < 1000; index++)
            {
                path = Path.Combine(directory, $"{stem} ({index}){extension}");

                if (!File.Exists(path))
                {
                    return path;
                }
            }

            return Path.Combine(directory, $"{stem}-{Guid.NewGuid():N}{extension}");
        }

        private void OpenConfig_Click(object sender, RoutedEventArgs e)
        {
            App.MainWindow?.NavigateTo("tavern");
        }

        // ==================== 状态同步 ====================

        /// <summary>切换运行/停止态：主卡、主按钮、指标条保持一致。</summary>
        private void SetServiceRunning()
        {
            TavernProcessState state = TavernRuntime.State;
            bool running = state.IsRunning;
            bool busy = state.IsBusy;

            Controls.Loc.SetText(RequestsLabel,TavernInstances.IsTauri ? "Versions.TT.Pid" : "Dashboard.Metric.Requests.Label");
            if (TavernInstances.IsTauri) RequestsValue.Text = state.Pid?.ToString() ?? "—";
            ServiceStateText.Text = L.Get(state.State switch
            {
                TavernRunState.Starting => "Dashboard.Service.Starting",
                TavernRunState.Running => "Dashboard.Service.Running",
                TavernRunState.Stopping => "Dashboard.Service.Stopping",
                TavernRunState.Failed => "Dashboard.Service.Failed",
                _ => "Dashboard.Service.Stopped",
            });

            // 托管与否决定了「关掉启动器还在不在」：用独立胶囊标出来，别混在状态文字里
            Pm2Pill.Visibility = state.ManagedByPm2 && state.IsRunning
                ? Visibility.Visible
                : Visibility.Collapsed;

            // 三态：起停进行中 = 转圈，跑起来 = 绿点（带呼吸），其余 = 红点。
            // 少了「进行中」这一态，点下启动的瞬间灯就变红，看着像失败。
            StatusRing.IsActive = busy;
            StatusRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

            bool settled = running && !busy;

            StatusHalo.Visibility = settled ? Visibility.Visible : Visibility.Collapsed;
            StatusDotRunning.Visibility = settled ? Visibility.Visible : Visibility.Collapsed;
            StatusDotStopped.Visibility = !running && !busy ? Visibility.Visible : Visibility.Collapsed;

            if (settled)
            {
                StopStatusPulse();
                StartStatusPulse();
            }
            else
            {
                StopStatusPulse();
            }

            var action = AppReadiness.Actions;
            PrimaryActionButton.IsEnabled = action.CanStart && !AppReadiness.Checking;
            PrimaryActionButton.Style = running ? HeroStopButton.Style : HeroOpenButton.Style;
            PrimaryActionText.Text = L.Get(AppReadiness.Checking ? "Dashboard.Phase.Runtime" : action.ActionKey);
            PrimaryActionGlyph.Glyph = !action.CanStart ? "\uE7BA" : running ? "\uE72C" : "\uE768";
            ToolTipService.SetToolTip(PrimaryActionButton, action.Block switch
            {
                LaunchBlock.None => null,
                LaunchBlock.Runtime => L.Get("Dashboard.Action.NeedRuntimeTip"),
                _ => L.Get("Dashboard.Action.NeedInstanceTip")
            });
            UpdateLaunchHelp();

            HeroStopButton.Visibility = TavernRuntime.CanRequestStop ? Visibility.Visible : Visibility.Collapsed;

            UpdateUptime();
            UpdateProcessMetrics();
            SyncEndpoint();
            UpdateEnvironmentText();
            SyncOpenTavernAction();
        }

        /// <summary>运行状态只有一份：控制台在跑什么，仪表盘的徽标就显示什么。</summary>
        private void Runtime_Changed(object? sender, EventArgs e) => SetServiceRunning();

        /// <summary>已持续运行 / PID：都取自运行时快照，没在跑就显示占位。</summary>
        private void UpdateUptime()
        {
            if (HeroUptimeValue is null || HeroUptimePid is null)
            {
                return;
            }

            TavernProcessState state = TavernRuntime.State;

            if (!state.IsRunning || state.StartedAt is not { } started)
            {
                HeroUptimeValue.Text = "--:--:--";
                HeroUptimePid.Text = "PID —";
                return;
            }

            TimeSpan span = DateTime.Now - started;
            HeroUptimeValue.Text = $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}";
            HeroUptimePid.Text = state.Pid is { } pid ? $"PID {pid}" : "PID —";
        }
    }
}
