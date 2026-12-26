using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace AstraBrew_Launcher.Services
{
    /// <summary>
    /// 启动器设置的落盘层：<c>%AppData%\AstraBrew Launcher\settings.toml</c>。
    ///
    /// 职责边界：
    ///   · 只有这里碰文件；<see cref="LauncherSettings"/> 是内存里的唯一状态，
    ///     页面改状态、这里监听变更并写回，页面不直接读写配置。
    ///   · 值一律以「人能读懂的字符串」存（theme = "dark"、mode = "desktop"），
    ///     不存枚举数字 —— 枚举顺序一变，配置文件就全错位了。
    ///   · 写盘走「先写 .tmp 再改名」，避免掉电/崩溃留下半截文件。
    ///   · 变更后 400ms 防抖：拖缩放滑杆时每 5% 都会触发一次通知，
    ///     即时落盘等于一秒内重写几十次文件。
    ///
    /// 读文件容错原则：任何一个键读不懂都只影响它自己，其余照常生效；
    /// 整份文件坏掉时按默认值启动，绝不让设置文件挡住启动。
    /// </summary>
    public static class SettingsStore
    {
        /// <summary>配置文件结构版本；将来字段有破坏性调整时用它做迁移。</summary>
        public const int SchemaVersion = 1;

        /// <summary>设置文件完整路径（界面上要显示时直接用它，不要显示 %AppData%）。</summary>
        public static string FilePath => Path.Combine(AppPaths.RoamingRoot, "settings.toml");

        /// <summary>一次写盘成功。</summary>
        public static event EventHandler? Saved;
        internal static event EventHandler? SaveFailed;
        internal static bool LastSaveFailed { get; private set; }
        internal static bool IsPending { get { lock (Gate) return _pending != null || _writing; } }
        private static bool _writing;
        private static readonly object WriteGate = new();

        private const int SaveDelay = 400;

        private static readonly UTF8Encoding Utf8 = new(false);
        private static readonly object Gate = new();

        private static Timer? _timer;
        private static string? _pending;
        private static bool _attached;

        /// <summary>
        /// 数据根迁移期间暂停落盘：旧 settings.toml 要先被搬走，期间不能再往旧路径写，
        /// 否则旧位置会凭空长出一个新的 settings.toml。挂起的写入等 <see cref="Resume"/> 后落到新根目录。
        /// </summary>
        private static bool _suspended;

        // ==================== 枚举 ↔ 文本 ====================
        // 顺序即设置页里分段选择器的顺序，改顺序会同时改掉旧配置的含义，别动。

        private static readonly (AppTheme Value, string Id)[] Themes =
        {
            (AppTheme.System, "system"),
            (AppTheme.Light, "light"),
            (AppTheme.Dark, "dark"),
        };

        private static readonly (AppLanguage Value, string Id)[] Languages =
        {
            (AppLanguage.System, "system"),
            (AppLanguage.SimplifiedChinese, "zh-CN"),
            (AppLanguage.English, "en-US"),
        };

        private static readonly (CpuCorePreference Value, string Id)[] CpuCores =
        {
            (CpuCorePreference.Auto, "auto"),
            (CpuCorePreference.Half, "half"),
            (CpuCorePreference.All, "all"),
        };

        private static readonly (QuickStartMode Value, string Id)[] StartModes =
        {
            (QuickStartMode.Normal, "browser"),
            (QuickStartMode.Desktop, "desktop"),
            (QuickStartMode.Server, "server"),
        };

        private static readonly (ServiceScopeSetting Value, string Id)[] ServiceScopes =
        {
            (ServiceScopeSetting.Lan, "lan"),
            (ServiceScopeSetting.Internet, "internet"),
        };

        private static readonly (DataLocationMode Value, string Id)[] DataLocations =
        {
            (DataLocationMode.Global, "global"),
            (DataLocationMode.CurrentInstance, "instance"),
        };

        private static readonly (RuntimeSource Value, string Id)[] RuntimeSources =
        {
            (RuntimeSource.Builtin, "builtin"),
            (RuntimeSource.System, "system"),
        };

        private static readonly (NpmRegistrySource Value, string Id)[] NpmRegistries =
        {
            (NpmRegistrySource.Npmmirror, "npmmirror"),
            (NpmRegistrySource.HuaweiCloud, "huawei"),
            (NpmRegistrySource.Tencent, "tencent"),
            (NpmRegistrySource.Official, "official"),
        };

        private static readonly (DownloadChannel Value, string Id)[] Channels =
        {
            (DownloadChannel.Gitee, "gitee"),
            (DownloadChannel.GitCode, "gitcode"),
            (DownloadChannel.Github, "github"),
        };

        /// <summary>更新渠道的落盘标识。auto = 跟随当前版本，稳定版沿用 "stable"。</summary>
        private static readonly (UpdateChannelSetting Value, string Id)[] UpdateChannels =
        {
            (UpdateChannelSetting.Auto, "auto"),
            (UpdateChannelSetting.Stable, "stable"),
            (UpdateChannelSetting.Beta, "beta"),
            (UpdateChannelSetting.Alpha, "alpha"),
        };

        private static readonly (ProxyModeSetting Value, string Id)[] Proxies =
        {
            (ProxyModeSetting.None, "none"),
            (ProxyModeSetting.System, "system"),
            (ProxyModeSetting.Custom, "custom"),
        };

        /// <summary>设置页版本。顺序即分段切换器里「小白 → 高手」的顺序。</summary>
        private static readonly (SettingsLevel Value, string Id)[] Levels =
        {
            (SettingsLevel.Simple, "simple"),
            (SettingsLevel.Advanced, "advanced"),
        };

        // ==================== 读 ====================

        /// <summary>
        /// 启动时调用一次：把 settings.toml 读进 <see cref="LauncherSettings"/>。
        /// 文件不存在时按默认值生成一份，之后监听变更自动写回。
        /// </summary>
        public static void Load()
        {
            if (!File.Exists(FilePath))
            {
                LauncherSettings.Reset();
                Attach();
                SaveNow();
                return;
            }

            TomlDocument document;
            try
            {
                document = TomlDocument.Parse(File.ReadAllText(FilePath, Encoding.UTF8));
            }
            catch (Exception ex)
            {
                // 权限、被别的程序独占、编码坏了——都按「没有配置」处理
                Log(ex);
                document = TomlDocument.Parse(null);
            }

            LauncherSettings.BeginUpdate();
            try
            {
                LauncherSettings.Reset();
                ApplyUi(document);
                ApplyWindow(document);
                ApplyTavernWindow(document);
                ApplyStartup(document);
                ApplyDesktop(document);
                ApplyTavern(document);
                ApplyConsole(document);
                ApplyLogging(document);
                ApplyRuntime(document);
                ApplyNetwork(document);
                ApplyUpdate(document);
                ApplyPaths(document);
            }
            finally
            {
                LauncherSettings.EndUpdate();
            }

            // 读完再挂监听：否则 EndUpdate 的那一次通知会立刻把文件重写一遍，
            // 把用户手写的注释和未知键抹掉。
            Attach();
        }

        private static void ApplyUi(TomlDocument document)
        {
            if (ParseId(Themes, document.String("ui", "theme")) is { } theme)
            {
                LauncherSettings.SetTheme(theme);
            }

            if (ParseId(Languages, document.String("ui", "language")) is { } language)
            {
                LauncherSettings.SetLanguage(language);
            }

            if (ParseId(Levels, document.String("ui", "level")) is { } level)
            {
                LauncherSettings.SetLevel(level);
            }

            if (document.Number("ui", "scale") is { } scale)
            {
                LauncherSettings.SetUiScale(scale);
            }

            // 字体存的是字体族名，不是下标：换机器或卸载字体后还能判断出「这个字体没了」
            LauncherSettings.SetFontFamily(FontCatalog.FromStorage(document.String("ui", "font")));

            if (document.Bool("ui", "remember_window") is { } remember)
            {
                LauncherSettings.SetRememberWindow(remember);
            }
        }

        private static void ApplyWindow(TomlDocument document)
        {
            var x = document.Int("window", "x");
            var y = document.Int("window", "y");
            var width = document.Int("window", "width");
            var height = document.Int("window", "height");
            var dpi = document.Int("window", "dpi");

            if (x is null || y is null || width is null || height is null || width <= 0 || height <= 0)
            {
                return;
            }

            LauncherSettings.SetWindowRect(new WindowBounds(
                x.Value,
                y.Value,
                width.Value,
                height.Value,
                dpi is > 0 ? dpi.Value : 96));
        }

        /// <summary>
        /// 酒馆桌面窗口的几何。读不到就保持 null —— 第一次开窗照旧居中 1600×900。
        /// 这里只负责存值，用不用由 startup.remember_tavern_window 决定（见 <see cref="DesktopWindow"/>）。
        /// </summary>
        private static void ApplyTavernWindow(TomlDocument document)
        {
            var x = document.Int("tavern_window", "x");
            var y = document.Int("tavern_window", "y");
            var width = document.Int("tavern_window", "width");
            var height = document.Int("tavern_window", "height");

            if (x is null || y is null || width is null || height is null || width <= 0 || height <= 0)
            {
                return;
            }

            LauncherSettings.SetTavernWindowRect(
                new TavernWindowRect(x.Value, y.Value, width.Value, height.Value),
                persist: false);
        }

        private static void ApplyStartup(TomlDocument document)
        {
            if (document.Bool("startup", "auto_launch") is { } autoLaunch)
            {
                LauncherSettings.SetAutoLaunch(autoLaunch);
            }

            if (ParseId(StartModes, document.String("startup", "mode")) is { } mode)
            {
                LauncherSettings.SetStartMode(mode);
            }

            // 旧版「关闭窗口时停止酒馆」已并入「关闭启动器后继续运行」：
            // 只有新键缺失、且用户当年明确选了「不停止」时，才迁移成「要后台常驻」——
            // 否则升级一次，用户当年那个「关窗不停」的选择就白设了。
            if (document.Bool("tavern", "allow_background") is null
                && document.Bool("startup", "stop_tavern_on_close") == false)
            {
                LauncherSettings.SetAllowBackground(true);
            }

            if (document.Bool("startup", "remember_tavern_window") is { } rememberTavern)
            {
                LauncherSettings.SetRememberTavernWindow(rememberTavern);
            }

            if (ParseId(CpuCores, document.String("startup", "cpu_cores")) is { } cores)
            {
                LauncherSettings.SetCpuCores(cores);
            }
        }

        /// <summary>
        /// 桌面模式（WebView2）自身的偏好。内存上限在这里只是读进来，
        /// 取值会被 <see cref="LauncherSettings.SetWebViewMemoryMb"/> 夹到本机允许的区间。
        /// </summary>
        private static void ApplyDesktop(TomlDocument document)
        {
            if (document.Int("desktop", "webview_memory_mb") is { } limit)
            {
                LauncherSettings.SetWebViewMemoryMb(limit);
            }
        }

        private static void ApplyTavern(TomlDocument document)
        {
            // 「服务器模式」不再是独立开关，它是启动方式的一种。旧文件里可能两个值互相矛盾
            // （mode = browser 但 server_mode = true），以「用户当初确实开了服务器模式」为准做一次迁移：
            // 只把普通模式升到服务器模式，不反向降级——桌面模式有自己的含义，不动它。
            if (document.Bool("tavern", "server_mode") == true
                && LauncherSettings.StartMode == QuickStartMode.Normal)
            {
                LauncherSettings.SetStartMode(QuickStartMode.Server);
            }

            if (ParseId(ServiceScopes, document.String("tavern", "scope")) is { } scope)
            {
                LauncherSettings.SetServiceScope(scope);
            }

            if (document.String("tavern", "user_whitelist") is { Length: > 0 } userWhitelist)
            {
                LauncherSettings.SetUserWhitelist(userWhitelist);
            }

            string? backgroundChoice = document.String("tavern", "background_choice");

            if (document.Bool("tavern", "allow_background") is { } background)
            {
                LauncherSettings.SetAllowBackground(background);

                // 老配置只有开关值、没有 background_choice：把它当成用户当年的选择。
                // 否则升级后第一次切进服务器模式，「默认打开」会覆盖掉用户当初手动关掉的决定。
                if (string.IsNullOrEmpty(backgroundChoice))
                {
                    LauncherSettings.AdoptBackgroundChoice(background);
                }
            }

            if (backgroundChoice == "on" || backgroundChoice == "off")
            {
                LauncherSettings.AdoptBackgroundChoice(backgroundChoice == "on");
            }

            if (ParseId(DataLocations, document.String("tavern", "data_location")) is { } location)
            {
                LauncherSettings.SetDataLocation(location);
            }
        }

        private static void ApplyConsole(TomlDocument document)
        {
            if (document.Bool("console", "show_startup_command") is { } show)
            {
                LauncherSettings.SetShowStartupCommand(show);
            }

            if (document.String("console", "terminal") is { Length: > 0 } terminal)
            {
                // 旧配置只有 pwsh | cmd；winps 是后加的一档
                LauncherSettings.SetTerminal(terminal.ToLowerInvariant() switch
                {
                    "cmd" => TerminalKind.Cmd,
                    "winps" => TerminalKind.WindowsPowerShell,
                    _ => TerminalKind.Pwsh,
                });
            }

            if (document.Bool("dev", "show_command_windows") is { } showWindows)
            {
                LauncherSettings.SetShowCommandWindows(showWindows);
            }

            // 全部读完再算一次「关闭启动器后继续运行」：它由启动方式与用户选择共同决定，
            // 逐项读取时谁先谁后会导致不同结论（迁移代码里就有一条先设模式的路径）。
            LauncherSettings.ApplyBackgroundPolicy();
        }

        /// <summary>日志策略。缺键即出厂值（只保留当天 / 10 MB），不需要迁移。</summary>
        private static void ApplyLogging(TomlDocument document)
        {
            if (document.Bool("logging", "keep_latest_only") is { } keepLatest)
            {
                LauncherSettings.SetKeepLatestLogsOnly(keepLatest);
            }

            if (document.Int("logging", "max_size_mb") is { } maxSize)
            {
                LauncherSettings.SetLogMaxSizeMb(maxSize); // 夹取在 SetXxx 里做
            }
        }

        private static void ApplyRuntime(TomlDocument document)
        {
            if (ParseId(RuntimeSources, document.String("runtime", "source")) is { } runtime)
            {
                LauncherSettings.SetRuntime(runtime);
            }

            if (ParseId(NpmRegistries, document.String("runtime", "npm_registry")) is { } registry)
            {
                LauncherSettings.SetNpmRegistry(registry);
            }
        }

        private static void ApplyNetwork(TomlDocument document)
        {
            if (ParseId(Channels, document.String("network", "download_channel")) is { } channel)
            {
                LauncherSettings.SetChannel(channel);
            }

            if (document.Bool("network", "github_acceleration") is { } acceleration)
            {
                LauncherSettings.SetGithubAcceleration(acceleration);
            }

            if (ParseId(Proxies, document.String("network", "proxy")) is { } proxy)
            {
                LauncherSettings.SetProxy(proxy);
            }

            // 空字符串是合法值（用户清空了代理地址），只有「键不存在」才回落到默认
            if (document.String("network", "custom_proxy") is { } customProxy)
            {
                LauncherSettings.SetCustomProxy(customProxy);
            }

            if (document.Int("network", "github_best_latency") is { } latency)
            {
                LauncherSettings.SetGithubTestResult(latency);
            }
        }

        /// <summary>
        /// 更新渠道：默认「跟随当前版本」。
        ///
        /// <c>channel_explicit</c> 是后加的标记。老配置里只有 <c>channel</c>，
        /// 而且是**每次落盘都会写**（连默认值也写），分不清是用户选的还是默认值——
        /// 所以缺这个标记时一律按「没定过」处理写成跟随，否则从 Beta.0 升级上来的
        /// 测试版用户会一直卡在稳定版这条线上，看着就像「修了跟没修一样」。
        /// </summary>
        private static void ApplyUpdate(TomlDocument document)
        {
            bool explicitSet = document.Bool("update", "channel_explicit") == true;

            if (explicitSet && ParseId(UpdateChannels, document.String("update", "channel")) is { } channel)
            {
                LauncherSettings.RestoreUpdateChannel(channel, true);
                return;
            }

            LauncherSettings.RestoreUpdateChannel(UpdateChannelSetting.Auto, false);
        }

        private static void ApplyPaths(TomlDocument document)
        {
            if (document.String("paths", "export") is { Length: > 0 } export)
            {
                LauncherSettings.SetExportPath(export);
            }

            // paths.data 已废弃：全局数据目录由配置文件位置推导（见 GlobalTavernConfig.GlobalDataRoot），
            // 旧配置里残留这个键也没人读，留着只会让人以为能改
        }

        // ==================== 写 ====================

        /// <summary>状态变更 → 防抖落盘。</summary>
        public static void Save()
        {
            string text;
            try
            {
                text = Build();
            }
            catch (Exception ex)
            {
                LastSaveFailed = true;
                Log(ex);
                SaveFailed?.Invoke(null, EventArgs.Empty);
                return;
            }

            lock (Gate)
            {
                _pending = text;

                if (_suspended)
                {
                    // 迁移期间挂起：只记下待写内容，Resume 时统一刷到新根目录
                    return;
                }

                _timer ??= new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
                _timer.Change(SaveDelay, Timeout.Infinite);
            }
        }

        /// <summary>迁移数据根前暂停写盘：停掉防抖定时器，之后的写入只挂起不落盘。</summary>
        public static void Suspend()
        {
            lock (WriteGate)
            lock (Gate)
            {
                _suspended = true;
                _timer?.Change(Timeout.Infinite, Timeout.Infinite);
            }
        }

        /// <summary>迁移完成（或失败回滚）后恢复：已挂起的写入立刻刷到当前生效的根目录。</summary>
        public static void Resume()
        {
            lock (Gate)
            {
                _suspended = false;

                if (_pending is not null)
                {
                    _timer ??= new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
                    _timer.Change(0, Timeout.Infinite);
                }
            }
        }

        /// <summary>
        /// 立刻把当前状态落盘（不等防抖）。退出窗口前必须调一次：
        /// 窗口位置是静默写入的，不会进保存队列，只能靠这里刷出去。
        /// </summary>
        public static void SaveNow()
        {
            Save();
            Flush();
        }

        public static void Flush()
        {
            lock (WriteGate)
            {
                string text;
                lock (Gate)
                {
                    if (_suspended || _pending == null) return;
                    text = _pending;
                    _pending = null;
                    _writing = true;
                }
                try { Write(text); }
                finally { lock (Gate) _writing = false; }
                if (LastSaveFailed) SaveFailed?.Invoke(null, EventArgs.Empty);
                else Saved?.Invoke(null, EventArgs.Empty);
            }
        }

        private static void Attach()
        {
            if (_attached)
            {
                return;
            }

            _attached = true;
            LauncherSettings.Changed += (_, _) => Save();
        }

        private static string Build()
        {
            var writer = new TomlWriter();

            writer.Raw("# ============================================================");
            writer.Raw("#  " + L.Get("Store.Header"));
            writer.Raw($"#  {FilePath}");
            writer.Raw("#");
            writer.Raw("#  " + L.Get("Store.Managed"));
            writer.Raw("#  " + L.Get("Store.Editable"));
            writer.Raw("#  " + L.Get("Store.UnknownIgnored"));
            writer.Raw("# ============================================================");
            writer.Blank();
            writer.Int("schema_version", SchemaVersion, L.Get("Store.SchemaVersion"));

            writer.Section("ui");
            writer.String("theme", IdOf(Themes, LauncherSettings.Theme), "system | light | dark");
            writer.Double("scale", LauncherSettings.UiScale, "0.90 - 1.40");
            writer.String("font", FontCatalog.ToStorage(LauncherSettings.FontFamily), L.Get("Store.FontHint"));
            writer.String("language", IdOf(Languages, LauncherSettings.Language), "system | zh-CN | en-US");
            writer.String("level", IdOf(Levels, LauncherSettings.Level), L.Get("Store.LevelHint"));
            writer.Bool("remember_window", LauncherSettings.RememberWindow);

            writer.Blank();
            if (LauncherSettings.WindowRect is { } bounds)
            {
                writer.Raw(L.Get("Store.WindowHint1"));
                writer.Raw(L.Get("Store.WindowHint2"));
                writer.Section("window");
                writer.Int("x", bounds.X);
                writer.Int("y", bounds.Y);
                writer.Int("width", bounds.Width);
                writer.Int("height", bounds.Height);
                writer.Int("dpi", bounds.Dpi);
            }
            else
            {
                writer.Raw(L.Get("Store.WindowAbsent"));
            }

            writer.Blank();
            if (LauncherSettings.TavernWindowRect is { } tavernWindow)
            {
                writer.Raw(L.Get("Store.TavernWindowHint1"));
                writer.Raw(L.Get("Store.TavernWindowHint2"));
                writer.Section("tavern_window");
                writer.Int("x", tavernWindow.X);
                writer.Int("y", tavernWindow.Y);
                writer.Int("width", tavernWindow.Width);
                writer.Int("height", tavernWindow.Height);
            }
            else
            {
                writer.Raw(L.Get("Store.TavernWindowAbsent"));
            }

            writer.Section("startup");
            writer.Bool("auto_launch", LauncherSettings.AutoLaunch, L.Get("Store.AutoLaunch"));
            writer.String("mode", IdOf(StartModes, LauncherSettings.StartMode), "browser | desktop | server");
            writer.Bool(
                "remember_tavern_window",
                LauncherSettings.RememberTavernWindow,
                L.Get("Store.RememberTavernWindow"));
            writer.String("cpu_cores", IdOf(CpuCores, LauncherSettings.CpuCores), "auto | half | all");

            writer.Section("desktop");
            writer.Int(
                "webview_memory_mb",
                LauncherSettings.WebViewMemoryMb,
                L.F("Store.WebViewMemory", LauncherSettings.MinWebViewMemoryMb, LauncherSettings.MaxWebViewMemoryMb));

            writer.Section("tavern");
            writer.Bool("server_mode", LauncherSettings.ServerMode, L.Get("Store.ServerModeDerived"));
            writer.String("scope", IdOf(ServiceScopes, LauncherSettings.ServiceScope), "lan | internet");
            writer.String(
                "user_whitelist",
                LauncherSettings.UserWhitelist,
                L.Get("Store.UserWhitelist"));
            writer.Bool("allow_background", LauncherSettings.AllowBackground);

            // 只写「用户选过的那一档」，没选过就留空：
            // allow_background 是当前生效值（非服务器模式会被强制关），不能拿它反推用户意愿
            if (LauncherSettings.BackgroundChoice is { } backgroundChoice)
            {
                writer.String("background_choice", backgroundChoice ? "on" : "off", "on | off");
            }
            writer.String(
                "data_location",
                IdOf(DataLocations, LauncherSettings.DataLocation),
                "global | instance");

            writer.Section("console");
            writer.Bool("show_startup_command", LauncherSettings.ShowStartupCommand);
            writer.String(
                "terminal",
                LauncherSettings.Terminal switch
                {
                    TerminalKind.Cmd => "cmd",
                    TerminalKind.WindowsPowerShell => "winps",
                    _ => "pwsh",
                },
                "pwsh | winps | cmd");

            writer.Section("dev");
            writer.Bool(
                "show_command_windows",
                LauncherSettings.ShowCommandWindows,
                L.Get("Store.ShowCommandWindows"));

            writer.Section("logging");
            writer.Bool("keep_latest_only", LauncherSettings.KeepLatestLogsOnly, L.Get("Store.KeepLatestLogs"));
            writer.Int(
                "max_size_mb",
                LauncherSettings.LogMaxSizeMb,
                L.F("Store.LogMaxSize", LauncherSettings.MinLogMaxSizeMb, LauncherSettings.MaxLogMaxSizeMb));

            writer.Section("runtime");
            writer.String("source", IdOf(RuntimeSources, LauncherSettings.Runtime), "builtin | system");
            writer.String(
                "npm_registry",
                IdOf(NpmRegistries, LauncherSettings.NpmRegistry),
                "npmmirror | huawei | tencent | official");

            writer.Section("network");
            writer.String("download_channel", IdOf(Channels, LauncherSettings.Channel), "gitee | gitcode | github");
            writer.Bool("github_acceleration", LauncherSettings.GithubAcceleration, L.Get("Store.GithubAcceleration"));

            if (LauncherSettings.GithubBestLatency is { } latency)
            {
                writer.Int("github_best_latency", latency, L.Get("Store.Milliseconds"));
            }

            writer.String("proxy", IdOf(Proxies, LauncherSettings.Proxy), "none | system | custom");
            writer.String("custom_proxy", LauncherSettings.CustomProxy);

            writer.Section("update");
            writer.String("channel", IdOf(UpdateChannels, LauncherSettings.UpdateChannel), "auto | stable | beta | alpha");
            writer.Bool("channel_explicit", LauncherSettings.UpdateChannelExplicit, L.Get("Store.UpdateChannelExplicit"));

            writer.Section("paths");
            writer.String("export", LauncherSettings.ExportPath, L.Get("Store.ExportPath"));

            return writer.ToString();
        }

        private static void Write(string text)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.RoamingRoot);
                var temporary = FilePath + ".tmp";
                File.WriteAllText(temporary, text, Utf8);
                File.Move(temporary, FilePath, true);
                LastSaveFailed = false;
            }
            catch (Exception ex)
            {
                LastSaveFailed = true;
                Log(ex);
            }
        }

        // ==================== 工具 ====================

        private static string IdOf<T>(IReadOnlyList<(T Value, string Id)> map, T value)
        {
            for (var i = 0; i < map.Count; i++)
            {
                if (EqualityComparer<T>.Default.Equals(map[i].Value, value))
                {
                    return map[i].Id;
                }
            }

            return map[0].Id;
        }

        private static T? ParseId<T>(IReadOnlyList<(T Value, string Id)> map, string? id)
            where T : struct
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            var trimmed = id.Trim();
            for (var i = 0; i < map.Count; i++)
            {
                if (string.Equals(map[i].Id, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return map[i].Value;
                }
            }

            return null;
        }

        /// <summary>落一份诊断日志到 %Temp%\astrabrew-launcher\settings.log（尽力而为）。</summary>
        private static void Log(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.TempRoot);
                File.AppendAllText(
                    Path.Combine(AppPaths.TempRoot, "settings.log"),
                    $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff}] {ex.GetType().Name}: {ex.Message}{Environment.NewLine}");
            }
            catch
            {
                // 日志写不进去也不能影响设置逻辑
            }
        }
    }
}
