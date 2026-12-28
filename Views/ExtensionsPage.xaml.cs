using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AstraBrew_Launcher.Services;
using AstraBrew_Launcher.Views.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace AstraBrew_Launcher.Views
{
    /// <summary>
    /// 扩展列表的行视图数据。
    /// 每行背后都有一份真实目录（<see cref="Source"/>），开关状态来自酒馆的 settings.json。
    /// 行的增删与筛选由页面整表重建，只有启用开关会就地改状态，
    /// 因此与开关相关的展示属性都走变更通知（XAML 里绑定为 OneWay）。
    /// </summary>
    public sealed class ExtensionRow : INotifyPropertyChanged
    {
        private readonly SolidColorBrush _tileBackground;
        private readonly SolidColorBrush _tileForeground;
        private bool _enabled = true;

        public ExtensionRow(string accent)
        {
            Color color = ParseColor(accent);
            _tileForeground = new SolidColorBrush(color);
            _tileBackground = new SolidColorBrush(Color.FromArgb(0x24, color.R, color.G, color.B));
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>这行指向的磁盘实体。</summary>
        public TavernExtension Source { get; set; } = new();

        public string Name { get; set; } = string.Empty;

        public string Version { get; set; } = string.Empty;

        /// <summary>manifest 里声明的依赖扩展；为空表示不依赖别的扩展。</summary>
        public string RequiresLabel { get; set; } = string.Empty;

        public string Author { get; set; } = string.Empty;

        /// <summary>third-party 下的目录名。</summary>
        public string Folder { get; set; } = string.Empty;

        /// <summary>扩展目录的完整路径，鼠标停到图标座上显示。</summary>
        public string FolderTip { get; set; } = string.Empty;

        public string HomePage { get; set; } = string.Empty;

        public string Glyph { get; set; } = "\uE8F1";

        /// <summary>酒馆自带（不可删除、不可开关）。</summary>
        public bool IsSystem { get; set; }

        public bool HasUpdate { get; set; }

        public bool Broken { get; set; }

        public bool HasHomepage => !string.IsNullOrEmpty(HomePage);

        public bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value)
                {
                    return;
                }

                _enabled = value;
                Raise(nameof(Enabled));
                Raise(nameof(TitleOnVisibility));
                Raise(nameof(TitleOffVisibility));
                Raise(nameof(EnabledLabelVisibility));
                Raise(nameof(DisabledLabelVisibility));
            }
        }

        public SolidColorBrush TileBackground => _tileBackground;

        public SolidColorBrush TileForeground => _tileForeground;

        public string VersionLabel => string.IsNullOrEmpty(Version) ? "—" : "v" + Version;

        public string AuthorLabel => string.IsNullOrEmpty(Author) ? L.Get("Ext.Row.Unsigned") : Author;

        public Visibility TitleOnVisibility => Show(Enabled);

        public Visibility TitleOffVisibility => Show(!Enabled);

        public Visibility EnabledLabelVisibility => Show(Enabled && !IsSystem);

        public Visibility DisabledLabelVisibility => Show(!Enabled);

        public Visibility RequiresVisibility => Show(!string.IsNullOrEmpty(RequiresLabel));

        public Visibility SystemVisibility => Show(IsSystem);

        /// <summary>作用域胶囊：全局 / 当前用户（系统扩展另有自己的胶囊）。</summary>
        public Visibility GlobalVisibility => Show(IsSystem is false && Source.Scope == ExtensionScope.Global);

        public Visibility UserVisibility => Show(IsSystem is false && Source.Scope == ExtensionScope.User);

        /// <summary>行内「转移到另一作用域」链接：按当前所在作用域二选一显示。</summary>
        public Visibility MoveToGlobalVisibility => Show(IsSystem is false && Source.Scope == ExtensionScope.User);

        public Visibility MoveToUserVisibility => Show(IsSystem is false && Source.Scope == ExtensionScope.Global);

        public Visibility MoveToTauriVisibility => Show(!IsSystem && !Broken && Source.Scope == ExtensionScope.Global &&
            !TavernInstances.IsTauri && TavernInstances.Current.IsInstalled);

        public Visibility BridgeVisibility => Show(!IsSystem && !Broken && TavernInstances.Current.IsInstalled &&
            TavernInstances.All.Any(i => i.IsInstalled && i.IsTauri != TavernInstances.IsTauri));

        public Visibility UpdateVisibility => Show(HasUpdate && !IsSystem);

        public Visibility BrokenVisibility => Show(Broken);

        public Visibility HomepageVisibility => Show(HasHomepage && !IsSystem);

        public Visibility SwitchVisibility => Show(!IsSystem);

        public Visibility SystemNoteVisibility => Show(IsSystem);

        public Visibility DeleteVisibility => Show(!IsSystem);

        /// <summary>系统扩展不可开关，行内只保留说明。</summary>
        private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

        private static Color ParseColor(string hex)
        {
            string value = hex.TrimStart('#');
            byte r = Convert.ToByte(value[..2], 16);
            byte g = Convert.ToByte(value.Substring(2, 2), 16);
            byte b = Convert.ToByte(value.Substring(4, 2), 16);
            return Color.FromArgb(0xFF, r, g, b);
        }

        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>
    /// 扩展管理：管当前实例的 third-party 目录，以及酒馆自带的那批扩展。
    ///
    /// 页面上每个数字都对得上磁盘：列表来自真实目录，开关写回
    /// <c>default-user/settings.json</c> 的 <c>disabledExtensions</c>，
    /// 删除走回收站，检查更新真的去比对远端 HEAD。切换实例时整页跟着换目标。
    /// </summary>
    public sealed partial class ExtensionsPage : Page
    {
        private readonly List<ExtensionRow> _all = new();

        private TavernInstance _instance = TavernInstances.Current;
        private string _query = string.Empty;
        private bool _showSystem;
        private bool _busy;
        private int _scan;
        private bool _hooked;

        public ExtensionsPage()
        {
            InitializeComponent();

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        /// <summary>列表数据源；筛选后整表重建。</summary>
        public ObservableCollection<ExtensionRow> Rows { get; } = new();

        private string TargetRoot => TavernExtensions.ThirdPartyRoot(_instance);

        internal bool TourPreview { get; init; }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (TourPreview)
            {
                UpdateTargetChrome();
                RefreshRows();
                return;
            }

            if (!_hooked)
            {
                TavernInstances.Changed += OnInstancesChanged;
                TavernRuntime.Changed += OnRuntimeChanged;
                LanguageSwitch.LanguageChanged += OnLanguageChanged;
                _hooked = true;
            }

            UpdateTargetChrome();
            _ = ReloadAsync();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (!_hooked)
            {
                return;
            }

            TavernInstances.Changed -= OnInstancesChanged;
            TavernRuntime.Changed -= OnRuntimeChanged;
            LanguageSwitch.LanguageChanged -= OnLanguageChanged;
            _hooked = false;
        }

        /// <summary>
        /// 换语言：静态文字由 <c>Loc</c> 重刷，这里重画由状态拼出来的部分——
        /// 目标实例胶囊、已启用计数、空态说明、批量开关的方向词。
        /// </summary>
        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            UpdateTargetChrome();
            RefreshRows();
        }

        private void OnInstancesChanged(object? sender, EventArgs e)
        {
            UpdateTargetChrome();
            _ = ReloadAsync();
        }

        /// <summary>酒馆启停不影响扩展目录，但会影响「改了会不会被覆盖」的提示，所以只刷新说明。</summary>
        private void OnRuntimeChanged(object? sender, EventArgs e) => UpdateTargetChrome();

        // ==================== 数据 ====================

        private void UpdateTargetChrome()
        {
            TavernInstance instance = TavernInstances.Current;
            _instance = instance;

            SystemLabel.Visibility = SystemToggle.Visibility = !instance.Capabilities.SupportsSystemExtensions ? Visibility.Collapsed : Visibility.Visible;
            TargetPathText.Text = L.F("Ext.Target.GlobalPath", TavernExtensions.ThirdPartyRoot(instance));
            UserTargetPathText.Text = L.F("Ext.Target.UserPath", TavernExtensions.UserScopeRoot());
            TargetInstanceChipText.Text = $"{instance.KindLabel} · {instance.KernelLabel}";
        }

        /// <summary>重扫磁盘并整表重建。扫描在后台线程跑，几十个目录也不至于卡一下。</summary>
        private async Task ReloadAsync()
        {
            int scan = ++_scan;
            TavernInstance instance = _instance;
            IReadOnlyList<TavernExtension> items = await Task.Run(() => TavernExtensions.Load(instance));

            // 扫描期间用户可能又换了实例，这批结果就过期了
            if (scan != _scan || !ReferenceEquals(instance, TavernInstances.Current))
            {
                return;
            }

            _all.Clear();
            foreach (TavernExtension item in items)
            {
                _all.Add(ToRow(item));
            }

            RefreshRows();
        }

        private static ExtensionRow ToRow(TavernExtension item)
        {
            string accent = item.Scope switch
            {
                ExtensionScope.Global => "#2B88D8",
                ExtensionScope.User => "#8E44DC",
                _ => "#8A8A8A",
            };

            var row = new ExtensionRow(accent)
            {
                Source = item,
                Name = item.DisplayName,
                Version = item.Version,
                Author = item.Author,
                Folder = item.Folder,
                FolderTip = item.Path,
                HomePage = item.HomePage,
                Glyph = item.IsThirdParty ? "\uE8F1" : "\uE713",
                IsSystem = !item.IsThirdParty,
                Broken = item.Broken,
                HasUpdate = item.HasUpdate,
                Enabled = item.Enabled,
                RequiresLabel = item.Requires.Count == 0
                    ? string.Empty
                    : L.F("Ext.Row.Requires", string.Join("、", item.Requires)),
            };

            return row;
        }

        // ==================== 列表 ====================

        private void RefreshRows()
        {
            var visible = _all
                .Where(row => _showSystem || !row.IsSystem)
                .Where(Matches)
                .ToList();

            Rows.Clear();
            foreach (var row in visible)
            {
                Rows.Add(row);
            }

            bool empty = visible.Count == 0;
            ExtensionList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            EmptyPanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;

            if (empty)
            {
                bool nothingAtAll = _all.Count == 0;
                bool onlySystem = !nothingAtAll && _all.All(row => row.IsSystem);

                EmptyTitleText.Text = L.Get(nothingAtAll
                    ? "Ext.Empty.Title.None"
                    : onlySystem
                        ? "Ext.Empty.Title.SystemOnly"
                        : "Ext.Empty.Title.Search");

                EmptyHintText.Text = nothingAtAll
                    ? L.Get("Ext.Empty.Hint.None")
                    : onlySystem
                        ? L.F("Ext.Empty.Hint.SystemOnly", _all.Count)
                        : L.Get("Ext.Empty.Hint.Search");
            }

            UpdateSummary();
        }

        private bool Matches(ExtensionRow row)
        {
            if (string.IsNullOrEmpty(_query))
            {
                return true;
            }

            return row.Name.Contains(_query, StringComparison.OrdinalIgnoreCase)
                || row.Author.Contains(_query, StringComparison.OrdinalIgnoreCase)
                || row.Folder.Contains(_query, StringComparison.OrdinalIgnoreCase);
        }

        private void UpdateSummary()
        {
            // 顶部的「已启用 x / y」只算第三方：自带扩展不受这里控制，算进去分母会骗人
            var scope = _all.Where(row => _showSystem || !row.IsSystem).ToList();
            var controllable = _all.Where(row => !row.IsSystem).ToList();
            int total = scope.Count;
            int enabled = controllable.Count(row => row.Enabled);
            int pending = _all.Count(row => row.HasUpdate && !row.IsSystem);

            HeaderSummaryText.Text = L.F("Ext.Header.Summary", enabled, controllable.Count);

            int globalCount = controllable.Count(row => row.Source.Scope == ExtensionScope.Global);
            int userCount = controllable.Count(row => row.Source.Scope == ExtensionScope.User);

            string summary = L.F("Ext.Summary.Base", total, globalCount, userCount, enabled);
            if (pending > 0)
            {
                summary += L.F("Ext.Summary.Pending", pending);
            }

            ListSummaryText.Text = summary;
            // 右侧按钮已经写着「全部停用 / 全部启用」，这里只说停用数量，免得两个词并排重复
            int disabled = controllable.Count - enabled;
            FilterHintText.Text = disabled > 0 ? L.F("Ext.Summary.Disabled", disabled) : string.Empty;

            // 批量开关的方向由「现在有没有开着的」决定：有开着的就给「全部停用」
            // 数据没到之前不要先把按钮亮出来：XAML 里的默认文字会是一个错误的方向
            if (ToggleAllText is not null)
            {
                ToggleAllText.Text = L.Get(enabled > 0 ? "Ext.List.ToggleAll.Disable" : "Ext.List.ToggleAll.Enable");
                ToggleAllButton.IsEnabled = controllable.Count > 0;
                ToggleAllButton.Visibility = controllable.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            // 侧栏角标跟着真实待更新数走，没有就整颗隐藏
            if (!TourPreview) App.MainWindow?.SetExtensionsBadge(pending);
        }

        private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
            {
                return;
            }

            _query = sender.Text.Trim();
            RefreshRows();
        }

        private void SystemToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (ExtensionList is null)
            {
                return;
            }

            _showSystem = SystemToggle.IsOn;
            RefreshRows();
        }

        // ==================== 行内动作 ====================

        private void RowToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (sender is not ToggleSwitch { DataContext: ExtensionRow row } toggle || _busy)
            {
                return;
            }

            // 模板实例化时 IsOn 由绑定写入也会触发 Toggled，值没变就当作噪音丢掉。
            if (row.Enabled == toggle.IsOn || row.IsSystem)
            {
                return;
            }

            bool target = toggle.IsOn;

            if (!TavernExtensions.SetEnabled(row.Source, target, out string? error))
            {
                // 写不进去就把开关拨回去，别让界面显示一个磁盘上不存在的状态
                _busy = true;
                toggle.IsOn = row.Enabled;
                _busy = false;

                Notify(
                    L.Get("Ext.Save.Fail.Title"),
                    error ?? L.Get("Ext.Save.Fail.Body"),
                    NotifySeverity.Error);
                return;
            }

            row.Enabled = target;
            UpdateSummary();

            string title = L.Get(target ? "Ext.Notify.Enabled.Title" : "Ext.Notify.Disabled.Title");
            string message = target
                ? L.F("Ext.Notify.Enabled.Body", row.Name)
                : L.F("Ext.Notify.Disabled.Body", row.Name);

            if (TavernRuntime.IsRunning)
            {
                message += L.Get("Ext.Notify.Running");
            }

            Notify(title, message, NotifySeverity.Informational);
        }

        private async void RowMoveToTauri_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || sender is not HyperlinkButton { DataContext: ExtensionRow row } ||
                _instance.IsTauri || row.Source.Scope != ExtensionScope.Global) return;
            if (!TavernInstances.Tauri.IsInstalled)
            {
                var install = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = L.Get("Ext.Bridge.MoveToTauri"),
                    Content = L.Get("Ext.Bridge.InstallTauri"),
                    PrimaryButtonText = L.Get("Shell.Nav.Versions.Content"),
                    CloseButtonText = L.Get("Common.Action.Cancel.Content"),
                };
                if (await install.ShowAsync() == ContentDialogResult.Primary) App.MainWindow?.NavigateTo("versions");
                return;
            }
            await ShowBridgeAsync(row, ExtensionAction.Move);
        }

        private async void RowBridge_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || sender is not HyperlinkButton { DataContext: ExtensionRow row }) return;
            await ShowBridgeAsync(row, ExtensionAction.Configure);
        }

        private async Task ShowBridgeAsync(ExtensionRow row, ExtensionAction initialAction)
        {
            var targets = TavernInstances.All.Where(i => i.IsInstalled && i.IsTauri != _instance.IsTauri).ToArray();
            if (targets.Length == 0) return;
            _busy = true;
            try
            {
                var dialog = new ExtensionBridgeDialog(_instance, targets, row.Source, initialAction) { XamlRoot = XamlRoot };
                if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                    Notify(L.Get("Ext.Bridge.Success"), L.F("Ext.Bridge.Result", row.Name, dialog.Outcome), NotifySeverity.Success);
            }
            catch (Exception ex)
            {
                Notify(L.Get("Ext.Save.Fail.Title"), ex.Message, NotifySeverity.Error);
            }
            finally
            {
                _busy = false;
                await ReloadAsync();
            }
        }

        private async void RowDelete_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { DataContext: ExtensionRow row } || _busy)
            {
                return;
            }

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = L.Get("Ext.Delete.Dialog.Title"),
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = L.F(TavernExtensions.IsShared(row.Source) ? "Ext.Bridge.Delete" : "Ext.Delete.Dialog.Body", row.FolderTip),
                },
                PrimaryButtonText = L.Get("Ext.Delete.Dialog.Confirm"),
                CloseButtonText = L.Get("Common.Action.Cancel.Content"),
                DefaultButton = ContentDialogButton.Close,
            };

            // DefaultButton 会被模板套上框架 AccentButtonStyle，圆角取自 ControlCornerRadius（4）。
            // 在弹窗作用域里把它收到 8，让「取消」这颗强调按钮跟页面按钮同一个圆角。
            dialog.Resources["ControlCornerRadius"] = new CornerRadius(8);

            if (Application.Current.Resources.TryGetValue("DangerDialogButtonStyle", out object dangerStyle)
                && dangerStyle is Style style)
            {
                dialog.PrimaryButtonStyle = style;
            }

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            _busy = true;
            (bool ok, string? error) = await TavernExtensions.DeleteAsync(row.Source);
            _busy = false;

            if (!ok)
            {
                Notify(
                    L.Get("Ext.Delete.Fail.Title"),
                    error ?? L.Get("Ext.Delete.Fail.Body"),
                    NotifySeverity.Error);
                return;
            }

            _all.Remove(row);
            RefreshRows();
            Notify(
                L.Get("Ext.Delete.Ok.Title"),
                L.F("Ext.Delete.Ok.Body", row.Name),
                NotifySeverity.Success);
        }

        private void RowHomepage_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not HyperlinkButton { DataContext: ExtensionRow row } || !row.HasHomepage)
            {
                return;
            }

            if (BrowserLauncher.Open(row.HomePage, TavernSettings.Browser, out string detail))
            {
                Notify(L.Get("Ext.Open.Ok.Title"), $"{row.Name} · {detail}", NotifySeverity.Informational);
            }
            else
            {
                Notify(L.Get("Ext.Open.Fail.Title"), detail, NotifySeverity.Warning);
            }
        }

        private void RowOpenDir_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not HyperlinkButton { DataContext: ExtensionRow row })
            {
                return;
            }

            if (!Directory.Exists(row.FolderTip))
            {
                Notify(L.Get("Ext.Dir.Missing.Title"), row.FolderTip, NotifySeverity.Warning);
                _ = ReloadAsync();
                return;
            }

            ShellFile.Reveal(row.FolderTip);
        }

        private async void RowMoveScope_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not HyperlinkButton { DataContext: ExtensionRow row } || _busy || row.IsSystem)
            {
                return;
            }

            ExtensionScope target = row.Source.Scope == ExtensionScope.Global
                ? ExtensionScope.User
                : ExtensionScope.Global;
            string targetLabel = L.Get(target == ExtensionScope.Global ? "Ext.Scope.Global" : "Ext.Scope.User");
            string destination = Path.Combine(TavernExtensions.ScopeRoot(target, _instance), row.Folder);

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = L.Get("Ext.Move.Dialog.Title"),
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = L.F(LauncherSettings.TauriLocation == DataLocationMode.Global && LauncherSettings.SillyLocation == DataLocationMode.Global && TavernInstances.Tauri.IsInstalled
                        ? (target == ExtensionScope.Global ? "Ext.Bridge.Unshare" : "Ext.Bridge.ToShared")
                        : "Ext.Move.Dialog.Body", targetLabel, destination),
                },
                PrimaryButtonText = L.Get("Ext.Move.Dialog.Confirm"),
                CloseButtonText = L.Get("Common.Action.Cancel.Content"),
                DefaultButton = ContentDialogButton.Close,
            };
            dialog.Resources["ControlCornerRadius"] = new CornerRadius(8);

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            _busy = true;
            (bool ok, string? error) = await TavernExtensions.MoveScopeAsync(row.Source, target, _instance);
            _busy = false;

            if (!ok)
            {
                Notify(
                    L.Get("Ext.Move.Fail.Title"),
                    error ?? L.Get("Ext.Move.SourceMissing"),
                    NotifySeverity.Error);
                return;
            }

            await ReloadAsync();

            string message = L.F("Ext.Move.Ok.Body", row.Name, targetLabel);
            if (TavernRuntime.IsRunning)
            {
                message += L.Get("Ext.Move.Running");
            }

            Notify(L.Get("Ext.Move.Ok.Title"), message, NotifySeverity.Success);
        }

        // ==================== 页级动作 ====================

        private async void Install_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new ExtensionInstallDialog
            {
                XamlRoot = XamlRoot,
                Instance = _instance,
            };

            dialog.Installed += (_, _) =>
            {
                _query = string.Empty;
                SearchBox.Text = string.Empty;
                _ = ReloadAsync();
            };

            await dialog.ShowAsync();
        }

        /// <summary>
        /// 一键开关所有第三方扩展。写法是「一次算好、一次落盘」——
        /// 逐个调 SetEnabled 会把 settings.json 整份重写 N 次，中途失败还会留下半套状态。
        /// </summary>
        private void ToggleAll_Click(object sender, RoutedEventArgs e)
        {
            if (_busy)
            {
                return;
            }

            List<ExtensionRow> controllable = _all.Where(row => !row.IsSystem).ToList();

            if (controllable.Count == 0)
            {
                Notify(
                    L.Get("Ext.ToggleAll.None.Title"),
                    L.Get("Ext.ToggleAll.None.Body"),
                    NotifySeverity.Informational);
                return;
            }

            // 只要还有开着的，就整体停用；全停了才反过来
            bool disable = controllable.Any(row => row.Enabled);
            List<(TavernExtension Extension, bool Enabled)> changes = controllable
                .Select(row => (row.Source, !disable))
                .ToList();

            if (!TavernExtensions.SetEnabledMany(changes, out string? error))
            {
                Notify(
                    L.Get("Ext.Save.Fail.Title"),
                    error ?? L.Get("Ext.Save.Fail.Body"),
                    NotifySeverity.Error);
                return;
            }

            // 行里的 Enabled 是加载时抄下来的一份副本，写盘成功要同步回来，
            // 否则开关与「已启用 x/y」会停在旧状态（批量接口改的是 TavernExtension）
            foreach (ExtensionRow row in controllable)
            {
                row.Enabled = !disable;
            }

            RefreshRows();
            UpdateSummary();

            string message = disable
                ? L.F("Ext.ToggleAll.Done.Disable.Body", controllable.Count)
                : L.F("Ext.ToggleAll.Done.Enable.Body", controllable.Count);

            if (TavernRuntime.IsRunning)
            {
                message += L.Get("Ext.Notify.Running");
            }

            Notify(
                L.Get(disable ? "Ext.ToggleAll.Done.Disable.Title" : "Ext.ToggleAll.Done.Enable.Title"),
                message,
                NotifySeverity.Informational);
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (_busy)
            {
                return;
            }

            _busy = true;
            if (sender is Button button)
            {
                button.IsEnabled = false;
            }

            await ReloadAsync();

            _busy = false;
            if (sender is Button done)
            {
                done.IsEnabled = true;
            }

            int thirdParty = _all.Count(row => !row.IsSystem);
            Notify(
                L.Get("Ext.Rescan.Ok.Title"),
                L.F("Ext.Rescan.Ok.Body", TargetRoot, thirdParty),
                NotifySeverity.Informational);
        }

        private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (_busy)
            {
                return;
            }

            _busy = true;
            if (sender is Button button)
            {
                button.IsEnabled = false;
            }

            var instance = _instance;
            var targets = _all.Select(row => row.Source).ToList();
            (int checkedCount, int pending, string? error) = await TavernExtensions.CheckUpdatesAsync(targets);

            _busy = false;
            if (sender is Button done)
            {
                done.IsEnabled = true;
            }

            if (instance != TavernInstances.Current || !IsLoaded) return;
            if (error is not null)
            {
                if (RuntimeProbe.LocateGit(LauncherSettings.Runtime) == null) { OfferGit(); return; }
                Notify(L.Get("Ext.Check.Fail.Title"), error, NotifySeverity.Error);
                return;
            }

            if (checkedCount == 0)
            {
                Notify(
                    L.Get("Ext.Check.None.Title"),
                    L.Get("Ext.Check.None.Body"),
                    NotifySeverity.Informational);
                return;
            }

            _all.Clear();
            foreach (var target in targets) _all.Add(ToRow(target));
            RefreshRows();
            if (instance.IsTauri && pending > 0)
            {
                var confirm = new ContentDialog
                {
                    XamlRoot = XamlRoot, Title = L.Get("Ext.Check.New.Title"),
                    Content = L.F("Versions.TT.UpdateExtensions", pending),
                    PrimaryButtonText = L.Get("Versions.TT.Update"), CloseButtonText = L.Get("Versions.TT.Cancel")
                };
                if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
                _busy = true;
                try
                {
                    await TavernExtensions.UpdateNativeAsync(targets);
                    AppNotify.Success(L.Get("Ext.Check.UpToDate.Title"), L.F("Versions.TT.UpdatedExtensions", pending));
                }
                catch (Exception ex) { AppNotify.Error(L.Get("Ext.Check.Fail.Title"), ex.Message); }
                finally { _busy = false; await ReloadAsync(); }
                return;
            }

            Notify(
                L.Get(pending > 0 ? "Ext.Check.New.Title" : "Ext.Check.UpToDate.Title"),
                pending > 0
                    ? L.F("Ext.Check.New.Body", checkedCount, pending)
                    : L.F("Ext.Check.UpToDate.Body", checkedCount),
                pending > 0 ? NotifySeverity.Warning : NotifySeverity.Informational);
        }

        internal static void OfferGit() => AppNotify.Warning("Git", L.Get("ExtS.Install.NoGit"),
            L.Get("Settings.Group.Runtime.Title"), () =>
            {
                SettingsPage.OpenRuntimeSection();
                App.MainWindow?.NavigateTo("settings");
            });

        private void CopyTargetPath_Click(object sender, RoutedEventArgs e)
        {
            var package = new DataPackage();
            package.SetText(TargetRoot);
            Clipboard.SetContent(package);
            Notify(L.Get("Ext.CopyOk.Title"), TargetRoot, NotifySeverity.Success);
        }

        private void OpenRoot_Click(object sender, RoutedEventArgs e)
        {
            string root = TargetRoot;

            if (!Directory.Exists(root))
            {
                Notify(
                    L.Get("Ext.Dir.Absent.Title"),
                    L.F("Ext.Dir.Absent.Body", root),
                    NotifySeverity.Warning);
                return;
            }

            ShellFile.Reveal(root);
        }

        /// <summary>页面播报统一走全局消息（窗口右下角），页面里不再挂 InfoBar。</summary>
        private static void Notify(string title, string message, NotifySeverity severity)
            => AppNotify.Post(severity, title, message);
    }
}
