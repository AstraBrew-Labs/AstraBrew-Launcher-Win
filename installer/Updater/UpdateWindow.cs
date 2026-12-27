using System.Diagnostics;
using System.Reflection;

namespace AstraBrewUpdater;

/// <summary>
/// 更新进度窗口：一个无标题栏的 Win32 窗口，全部内容用 GDI 自绘。
///
/// 线程模型：
/// · UI 线程只跑消息循环与绘制；
/// · <see cref="UpdateRunner"/> 在工作线程上跑，通过 <see cref="IProgressSink"/> 回填状态，
///   实现里改完字段就 PostMessage(WM_APP_STATE)，不跨线程碰任何 GDI 对象。
///
/// 关闭策略：更新过程中不允许关闭（用户点叉也忽略）；成功或失败后放行，
/// 成功时等进度条走满再自己关，避免「窗口先没了、新版还没起来」的空档。
/// </summary>
internal sealed class UpdateWindow : IProgressSink, IDisposable
{
    private const string ClassName = "AstraBrewUpdaterWindow";

    private const int DesignWidth = 432;

    private const int DesignHeight = 176;

    private static readonly IntPtr AnimTimer = 1;

    private static readonly IntPtr TopmostTimer = 2;

    private readonly UpdaterArgs _args;

    private readonly Text _text;

    private readonly ThemeColors _theme;

    private readonly CancellationTokenSource _cts = new();

    private readonly NativeMethods.WndProcDelegate _wndProc;

    private readonly object _gate = new();

    private readonly List<(NativeMethods.RECT Rect, Action Action)> _buttons = [];

    private IntPtr _hwnd;

    private UiFonts? _fonts;

    private BackBuffer? _buffer;

    private IntPtr _icon;

    private float _dpi = 1f;

    private float _scale = 1f;

    private string _stage;

    private double _display;

    private double _target;

    private double _cap;

    private bool _creeping;

    private bool _failed;

    private string? _failure;

    private bool _canRetry;

    private bool _complete;

    private bool _disposed;

    private DateTime _startedAt = DateTime.UtcNow;

    private DateTime? _closeAt;

    public UpdateWindow(UpdaterArgs args)
    {
        _args = args;
        _text = Text.For(args);
        _theme = Theme.Load(args.Mode == UpdateMode.Migrate ? args.Source : null);
        _stage = _text.WaitingExit;
        _wndProc = WindowProc;   // 委托必须被字段引用住，否则回调会打到已回收的地址上
    }

    /// <summary>建窗并进入消息循环，直到窗口销毁。</summary>
    public int Run()
    {
        Log.Info("window: run begin");
        IntPtr instance = NativeMethods.GetModuleHandleW(null);
        Log.Info($"window: instance=0x{instance.ToInt64():X}");

        var wc = new NativeMethods.WNDCLASSEX
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
            style = NativeMethods.CS_HREDRAW | NativeMethods.CS_VREDRAW | NativeMethods.CS_DROPSHADOW,
            lpfnWndProc = System.Runtime.InteropServices.Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = instance,
            hCursor = NativeMethods.LoadCursorW(IntPtr.Zero, (IntPtr)NativeMethods.IDC_ARROW),
            hbrBackground = IntPtr.Zero,
            lpszClassName = ClassName,
            hIcon = LoadAppIcon(),
        };

        ushort atom = NativeMethods.RegisterClassExW(ref wc);
        Log.Info($"window: register atom={atom} err={System.Runtime.InteropServices.Marshal.GetLastWin32Error()}");

        _scale = (float)_theme.Scale;
        (int width, int height) = Scaled(DesignWidth, DesignHeight);
        (int x, int y) = CenterOnCursorMonitor(width, height);

        _hwnd = NativeMethods.CreateWindowExW(
            NativeMethods.WS_EX_APPWINDOW | NativeMethods.WS_EX_TOPMOST,
            ClassName,
            _text.WindowTitle + " · " + ProductName(),
            NativeMethods.WS_POPUP | NativeMethods.WS_CLIPCHILDREN,
            x,
            y,
            width,
            height,
            IntPtr.Zero,
            IntPtr.Zero,
            instance,
            IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
        {
            int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            Log.Error($"CreateWindowExW failed: {error}");
            return 1;
        }

        Log.Info($"window: created hwnd=0x{_hwnd.ToInt64():X} {width}x{height} scale={_scale:0.00}");
        NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOWNORMAL);
        NativeMethods.UpdateWindow(_hwnd);
        NativeMethods.SetForegroundWindow(_hwnd);

        // 前 6 秒置顶，之后主动取消：安装可能几分钟，长期挡住别人才是问题
        NativeMethods.SetTimer(_hwnd, TopmostTimer, 6000, IntPtr.Zero);

        var runner = new UpdateRunner(_args);
        _ = Task.Run(async () =>
        {
            await runner.RunAsync(this, _cts.Token);

            // 成功/取消时才兜底关窗；失败态必须留着，否则用户根本看不到错误原因
            await Task.Delay(1500);

            bool failed;
            lock (_gate)
            {
                failed = _failed;
            }

            if (!failed)
            {
                Post(NativeMethods.WM_CLOSE);
            }
        });

        while (NativeMethods.GetMessageW(out NativeMethods.MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessageW(ref msg);
        }

        return 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _buffer?.Dispose();
        _fonts?.Dispose();

        if (_icon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_icon);
            _icon = IntPtr.Zero;
        }

        _cts.Dispose();
    }

    // ==================== IProgressSink（工作线程调用） ====================

    public void Stage(string stage, double percent, bool creeping = false, double cap = 0)
    {
        lock (_gate)
        {
            _stage = stage;
            _target = percent;

            if (creeping)
            {
                _creeping = true;
                _cap = cap > 0 ? cap : percent;
            }
        }

        Post(NativeMethods.WM_APP_STATE);
    }

    public void Complete(string stage)
    {
        lock (_gate)
        {
            _stage = stage;
            _target = 100;
            _creeping = false;
            _complete = true;
            _closeAt = DateTime.UtcNow.AddMilliseconds(1100);
        }

        Post(NativeMethods.WM_APP_STATE);
    }

    public void Failed(string message, string? detail, bool canRetry)
    {
        Log.Warn("ui failure: " + message + " | " + detail);

        lock (_gate)
        {
            _failed = true;
            _stage = _text.Failed;
            _failure = message;
            _canRetry = canRetry;
            _creeping = false;
        }

        Post(NativeMethods.WM_APP_STATE);
        Post(NativeMethods.WM_APP_STATE);   // 一条用于重绘，一条用于闪烁提醒
    }

    // ==================== 窗口过程 ====================

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeMethods.WM_CREATE:
                OnCreate(hWnd);
                return IntPtr.Zero;

            case NativeMethods.WM_ERASEBKGND:
                return (IntPtr)1;   // 全部自绘，别让系统先刷一遍白底

            case NativeMethods.WM_PAINT:
                OnPaint(hWnd);
                return IntPtr.Zero;

            case NativeMethods.WM_TIMER:
                OnTimer(wParam);
                return IntPtr.Zero;

            case NativeMethods.WM_DPICHANGED:
                OnDpiChanged(lParam);
                return IntPtr.Zero;

            case NativeMethods.WM_APP_STATE:
                OnStateChanged(hWnd);
                return IntPtr.Zero;

            case NativeMethods.WM_LBUTTONUP:
                OnClick(lParam);
                return IntPtr.Zero;

            case NativeMethods.WM_CLOSE:
                // 更新中不让关：这时候退出会留下半换好的目录
                lock (_gate)
                {
                    if (!_failed && !_complete)
                    {
                        return IntPtr.Zero;
                    }
                }

                NativeMethods.DestroyWindow(hWnd);
                return IntPtr.Zero;

            case NativeMethods.WM_DESTROY:
                NativeMethods.KillTimer(hWnd, AnimTimer);
                NativeMethods.KillTimer(hWnd, TopmostTimer);
                NativeMethods.PostQuitMessage(0);
                return IntPtr.Zero;

            default:
                return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
        }
    }

    private void OnCreate(IntPtr hWnd)
    {
        Log.Info("window: WM_CREATE");
        uint dpi = NativeMethods.GetDpiForWindow(hWnd);
        _dpi = dpi > 0 ? dpi / 96f : 1f;

        RebuildFonts();

        _icon = LoadAppIcon();

        NativeMethods.SetTimer(hWnd, AnimTimer, 33, IntPtr.Zero);
        ApplyRoundedCorners();
        ResizeToDesign();
    }

    private void RebuildFonts()
    {
        _fonts?.Dispose();

        string programDir = _args.Target.Length > 0 ? _args.Target : AppContext.BaseDirectory;
        _fonts = UiFonts.Create(_scale, programDir);
    }

    private void OnDpiChanged(IntPtr lParam)
    {
        var rect = System.Runtime.InteropServices.Marshal.PtrToStructure<NativeMethods.RECT>(lParam);

        uint dpi = NativeMethods.GetDpiForWindow(_hwnd);
        _dpi = dpi > 0 ? dpi / 96f : 1f;

        _scale = _dpi * (float)_theme.Scale;
        RebuildFonts();

        NativeMethods.SetWindowPos(
            _hwnd, 0, rect.Left, rect.Top, rect.Width, rect.Height,
            NativeMethods.SWP_NOACTIVATE);

        ApplyRoundedCorners();
        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, true);
    }

    private void OnTimer(IntPtr timer)
    {
        if (timer == TopmostTimer)
        {
            // 不再压着别的窗口，但保留任务栏按钮
            NativeMethods.SetWindowPos(
                _hwnd, NativeMethods.HWND_NOTOPMOST, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);

            NativeMethods.KillTimer(_hwnd, TopmostTimer);
            return;
        }

        double target;
        double cap;
        bool creeping;
        bool close;

        lock (_gate)
        {
            target = _target;
            cap = _cap;
            creeping = _creeping;
            close = _closeAt is { } at && DateTime.UtcNow >= at;
        }

        if (close)
        {
            NativeMethods.DestroyWindow(_hwnd);
            return;
        }

        double next = _display;

        if (next < target - 0.5)
        {
            // 阶段推进：先快速追上这个阶段的起点，不然会出现「文案说在等新版本、数字还 5%」
            next = Math.Min(target, next + Math.Max(0.8, (target - next) * 0.2));
        }
        else if (next > target + 0.5)
        {
            next = Math.Max(target, next - Math.Max(0.8, (next - target) * 0.2));
        }
        else if (creeping)
        {
            // 停在阶段起点后缓慢逼近上限（指数逼近：越接近越慢，永远到不了封顶值）
            next = Math.Min(cap, next + Math.Max(0.02, (cap - next) * 0.006));
        }

        if (Math.Abs(next - _display) > 0.005)
        {
            _display = next;
            NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
        }
    }

    private void OnStateChanged(IntPtr hWnd)
    {
        bool failed;
        lock (_gate)
        {
            failed = _failed;
        }

        if (failed)
        {
            NativeMethods.SetForegroundWindow(hWnd);
            Flash(hWnd);
        }

        NativeMethods.InvalidateRect(hWnd, IntPtr.Zero, true);
    }

    private void OnClick(IntPtr lParam)
    {
        int x = (short)(lParam.ToInt64() & 0xFFFF);
        int y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);

        foreach ((NativeMethods.RECT rect, Action action) in _buttons)
        {
            if (x >= rect.Left && x <= rect.Right && y >= rect.Top && y <= rect.Bottom)
            {
                action();
                return;
            }
        }
    }

    // ==================== 绘制 ====================

    private void OnPaint(IntPtr hWnd)
    {
        NativeMethods.BeginPaint(hWnd, out NativeMethods.PAINTSTRUCT paint);

        try
        {
            NativeMethods.GetClientRect(hWnd, out NativeMethods.RECT rc);

            _buffer ??= new BackBuffer();
            _buffer.Ensure(paint.hdc, rc.Width, rc.Height);

            Draw(_buffer.Dc, rc.Width, rc.Height);

            NativeMethods.BitBlt(
                paint.hdc, 0, 0, rc.Width, rc.Height, _buffer.Dc, 0, 0, NativeMethods.SRCCOPY);
        }
        finally
        {
            NativeMethods.EndPaint(hWnd, ref paint);
        }
    }

    private void Draw(IntPtr hdc, int width, int height)
    {
        UiFonts fonts = _fonts ??= UiFonts.Create(_scale, _args.Target);

        bool failed;
        bool complete;
        string stage;
        string? failure;
        bool canRetry;
        double percent;

        lock (_gate)
        {
            failed = _failed;
            complete = _complete;
            stage = _stage;
            failure = _failure;
            canRetry = _canRetry;
            percent = _display;
        }

        _buttons.Clear();

        int S(int logical) => (int)MathF.Round(logical * _scale);

        // 背景
        Gdi.Fill(hdc, _theme.WindowBg, 0, 0, width, height);

        // 顶部品牌色细带：和启动器卡片的强调色呼应
        Gdi.Fill(hdc, _theme.Accent, 0, 0, width, Math.Max(2, S(2)));

        // 图标（没有就画一个圆角色块）
        int iconSize = S(28);
        int iconX = S(20);
        int iconY = S(16);

        if (_icon != IntPtr.Zero)
        {
            NativeMethods.DrawIconEx(hdc, iconX, iconY, _icon, iconSize, iconSize, 0, IntPtr.Zero, 3);
        }
        else
        {
            Gdi.RoundedBar(hdc, _theme.Accent, iconX, iconY, iconSize, iconSize);
        }

        int textX = iconX + iconSize + S(12);
        int textWidth = width - textX - S(20);
        uint titleColor = failed ? _theme.Danger : _theme.TextPrimary;

        string title = failed ? _text.Failed : complete ? _text.Done : _text.WindowTitle;
        Gdi.Text(hdc, title, fonts.Title, titleColor, textX, S(12), textWidth, S(28),
            NativeMethods.DT_LEFT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_END_ELLIPSIS);

        string versionLabel = "v" + (string.IsNullOrEmpty(_args.Version) ? ProductVersion() : _args.Version);

        // 失败时窗口是可以关的，别再写「请勿关闭此窗口」；只留版本号，方便对日志
        string subtitle = failed ? versionLabel : versionLabel + " · " + _text.Subtitle;

        Gdi.Text(hdc, subtitle, fonts.Body, _theme.TextSecondary, textX, S(42), textWidth, S(20),
            NativeMethods.DT_LEFT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_END_ELLIPSIS);

        if (failed)
        {
            DrawFailure(hdc, fonts, width, height, failure, canRetry, percent, S);
            return;
        }

        // 进度条
        int barX = S(20);
        int barY = S(84);
        int barW = width - S(40);
        int barH = S(8);

        Gdi.RoundedBar(hdc, _theme.Track, barX, barY, barW, barH);

        int fillW = (int)Math.Round(barW * Math.Clamp(percent, 0, 100) / 100.0);
        if (fillW > 0)
        {
            // 端点也要圆角：先按整条画，再把右端裁掉，避免短进度被画成胶囊
            int saved = NativeMethods.SaveDC(hdc);
            NativeMethods.IntersectClipRect(hdc, barX, barY, barX + fillW, barY + barH);
            Gdi.RoundedBar(hdc, _theme.Accent, barX, barY, barW, barH);
            NativeMethods.RestoreDC(hdc, saved);
        }

        // 阶段文案 + 百分比
        string label = stage;

        if (complete)
        {
            label = _text.Done;
        }
        else if (DateTime.UtcNow - _startedAt > TimeSpan.FromSeconds(20))
        {
            // 长任务给个「还在动」的证据
            TimeSpan elapsed = DateTime.UtcNow - _startedAt;
            label += " · " + _text.Elapsed.Replace("{0}", $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}");
        }

        Gdi.Text(hdc, label, fonts.Stage, _theme.TextSecondary, barX, barY + S(14), barW - S(64), S(18),
            NativeMethods.DT_LEFT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_END_ELLIPSIS);

        string percentText = $"{(int)Math.Floor(percent)}%";
        int percentWidth = Gdi.Measure(hdc, percentText, fonts.Percent) + S(6);

        Gdi.Text(hdc, percentText, fonts.Percent, _theme.Accent,
            width - S(20) - percentWidth, barY + S(12), percentWidth, S(22),
            NativeMethods.DT_RIGHT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE);

        // 底部小字
        Gdi.Text(hdc, _text.Footer, fonts.Small, _theme.TextSecondary,
            barX, height - S(28), barW, S(18),
            NativeMethods.DT_LEFT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_END_ELLIPSIS);
    }

    private void DrawFailure(
        IntPtr hdc,
        UiFonts fonts,
        int width,
        int height,
        string? failure,
        bool canRetry,
        double percent,
        Func<int, int> s)
    {
        int left = s(20);
        int textWidth = width - s(40);

        // 进度条保留（红色，停在失败时的位置），让「卡在哪一步」一目了然
        Gdi.RoundedBar(hdc, _theme.Track, left, s(78), textWidth, s(6));
        int fillW = (int)Math.Round(textWidth * Math.Clamp(percent, 0, 100) / 100.0);
        if (fillW > 0)
        {
            int saved = NativeMethods.SaveDC(hdc);
            NativeMethods.IntersectClipRect(hdc, left, s(78), left + fillW, s(84));
            Gdi.RoundedBar(hdc, _theme.Danger, left, s(78), textWidth, s(6));
            NativeMethods.RestoreDC(hdc, saved);
        }

        // 失败原因：最多两行，超出省略
        Gdi.Text(hdc, failure ?? _text.ErrGeneric, fonts.Body, _theme.TextSecondary,
            left, s(90), textWidth, s(38),
            NativeMethods.DT_LEFT | NativeMethods.DT_WORDBREAK | NativeMethods.DT_END_ELLIPSIS);

        // 按钮：从右往左
        int buttonY = height - s(40);
        int buttonH = s(28);

        void AddButton(string label, int minWidth, Action action, bool primary = false)
        {
            int w = Math.Max(minWidth, Gdi.Measure(hdc, label, fonts.Button) + s(24));
            int x = _nextButtonX - w;
            _nextButtonX = x - s(8);

            uint background = primary ? _theme.Accent : _theme.Dark ? 0x2E2E33u : 0xFFFFFFu;
            uint foreground = primary ? 0xFFFFFFu : _theme.TextPrimary;

            Gdi.RoundedBar(hdc, background, x, buttonY, w, buttonH);
            Gdi.Text(hdc, label, fonts.Button, foreground, x, buttonY, w, buttonH,
                NativeMethods.DT_CENTER | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE);

            _buttons.Add((new NativeMethods.RECT
            {
                Left = x,
                Top = buttonY,
                Right = x + w,
                Bottom = buttonY + buttonH,
            }, action));
        }

        _nextButtonX = width - s(20);

        AddButton(_text.ButtonClose, s(56), () => NativeMethods.DestroyWindow(_hwnd));

        AddButton(_text.ButtonLog, s(72), OpenLog);

        // 新版已经换上去了、但起不来：旧版还在 .old 里，给一条退路，
        // 别让用户只能卸载重装。
        if (FileSwap.OldDirectory is not null)
        {
            AddButton(_text.ButtonRestore, s(112), RestorePrevious, primary: true);
        }
        else if (canRetry)
        {
            AddButton(_text.ButtonRestart, s(96), RestartLauncher, primary: true);
        }
    }

    private int _nextButtonX;

    private void OpenLog()
    {
        try
        {
            // 用外壳 API 定位日志文件：拼 explorer.exe /select, 这种命令行在部分机器上会被无视参数
            IntPtr pidl = NativeMethods.ILCreateFromPathW(Log.Path);
            if (pidl != IntPtr.Zero)
            {
                try
                {
                    if (NativeMethods.SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0) == 0)
                    {
                        return;
                    }
                }
                finally
                {
                    NativeMethods.ILFree(pidl);
                }
            }

            // 定位不了就直接打开日志所在目录
            string? dir = System.IO.Path.GetDirectoryName(Log.Path);
            if (!string.IsNullOrEmpty(dir))
            {
                Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true, Verb = "open" });
            }
        }
        catch (Exception ex)
        {
            Log.Error("open log failed", ex);
        }
    }

    /// <summary>把 .old 换回来并启动它——「新版打不开」时最后一条活路。</summary>
    private void RestorePrevious()
    {
        if (!FileSwap.TryRestoreOld(_args.Target, out string error))
        {
            Log.Error("restore previous version failed: " + error);

            NativeMethods.MessageBoxW(
                _hwnd,
                (Chinese() ? "恢复失败：" : "Restore failed: ") + error
                    + Environment.NewLine + Environment.NewLine + Log.Path,
                _text.Failed,
                NativeMethods.MB_OK | NativeMethods.MB_ICONINFORMATION);

            return;
        }

        RestartLauncher();
    }

    private bool Chinese() => _args.Chinese;

    private void RestartLauncher()
    {
        try
        {
            Process.Start(new ProcessStartInfo(_args.Exe)
            {
                WorkingDirectory = _args.Target,
                UseShellExecute = false,
            });
        }
        catch (Exception ex)
        {
            Log.Error("restart launcher failed", ex);
        }

        NativeMethods.DestroyWindow(_hwnd);
    }

    // ==================== 小工具 ====================

    /// <summary>工作线程只投消息，不碰窗口句柄以外的任何东西。</summary>
    private void Post(uint message)
    {
        IntPtr hwnd = _hwnd;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.PostMessageW(hwnd, message, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private (int Width, int Height) Scaled(int width, int height) =>
        ((int)MathF.Round(width * _scale), (int)MathF.Round(height * _scale));

    private void ResizeToDesign()
    {
        (int width, int height) = Scaled(DesignWidth, DesignHeight);
        (int x, int y) = CenterOnCursorMonitor(width, height);

        NativeMethods.SetWindowPos(
            _hwnd, 0, x, y, width, height,
            NativeMethods.SWP_NOACTIVATE);
    }

    private static (int X, int Y) CenterOnCursorMonitor(int width, int height)
    {
        try
        {
            NativeMethods.GetCursorPos(out NativeMethods.POINT cursor);

            // MONITOR_DEFAULTTONEAREST = 2
            IntPtr monitor = NativeMethods.MonitorFromPoint(cursor, 2);
            var info = new NativeMethods.MONITORINFO
            {
                cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>(),
            };

            if (monitor != IntPtr.Zero && NativeMethods.GetMonitorInfoW(monitor, ref info))
            {
                int workWidth = info.rcWork.Width;
                int workHeight = info.rcWork.Height;

                return (
                    info.rcWork.Left + Math.Max(0, (workWidth - width) / 2),
                    info.rcWork.Top + Math.Max(0, (workHeight - height) / 2));
            }
        }
        catch
        {
            // 掉到下面的兜底
        }

        return (200, 200);
    }

    private void ApplyRoundedCorners()
    {
        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT rc);

        int preference = NativeMethods.DWMWCP_ROUND;
        int hr = NativeMethods.DwmSetWindowAttribute(
            _hwnd,
            NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
            ref preference,
            sizeof(int));

        if (hr != 0)
        {
            // Win10：DWM 不认这个属性，退回区域裁剪（没有抗锯齿，但形状是对的）
            int radius = (int)MathF.Round(8 * _scale);
            IntPtr region = NativeMethods.CreateRoundRectRgn(
                0, 0, rc.Width + 1, rc.Height + 1, radius * 2, radius * 2);

            if (region != IntPtr.Zero)
            {
                NativeMethods.SetWindowRgn(_hwnd, region, true);
            }
        }
    }

    private static void Flash(IntPtr hwnd)
    {
        try
        {
            var info = new NativeMethods.FLASHWINFO
            {
                cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.FLASHWINFO>(),
                hwnd = hwnd,
                dwFlags = NativeMethods.FLASHW_ALL | NativeMethods.FLASHW_TIMERNOFG,
                uCount = 3,
                dwTimeout = 0,
            };

            NativeMethods.FlashWindowEx(ref info);
        }
        catch
        {
            // 闪不了就算了
        }
    }

    private static IntPtr LoadAppIcon()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe))
            {
                return IntPtr.Zero;
            }

            if (NativeMethods.ExtractIconExW(exe, 0, out IntPtr large, out IntPtr small, 1) > 0)
            {
                if (small != IntPtr.Zero)
                {
                    NativeMethods.DestroyIcon(small);
                }

                return large;
            }
        }
        catch
        {
            // 图标拿不到就用默认的
        }

        return IntPtr.Zero;
    }

    private static string ProductName()
    {
        try
        {
            return Assembly.GetExecutingAssembly()
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "ProductDisplayName")?
                .Value ?? "AstraBrew Launcher";
        }
        catch
        {
            return "AstraBrew Launcher";
        }
    }

    /// <summary>产品版本（显示用）。启动器传进来优先，没传就读打包时写进程序集的元数据。</summary>
    private static string ProductVersion()
    {
        try
        {
            return Assembly.GetExecutingAssembly()
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "ProductVersionLabel")?
                .Value ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
