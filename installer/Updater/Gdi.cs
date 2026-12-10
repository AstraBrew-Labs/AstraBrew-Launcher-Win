using System.Runtime.InteropServices;

namespace AstraBrewUpdater;

/// <summary>
/// 字体与双缓冲。
///
/// 字体：启动器默认用的是随包分发的「有爱魔兽圆体」。那个 ttf 没有装进系统，
/// GDI 必须先 <c>AddFontResourceExW(FR_PRIVATE)</c> 才能按族名建出来；
/// 注册失败（文件缺失/损坏）就回退到 <c>Microsoft YaHei UI</c>，绝不空着。
/// </summary>
internal sealed class UiFonts : IDisposable
{
    private const string EmbeddedFamily = "有爱魔兽圆体 CN";

    private const string FallbackFamily = "Microsoft YaHei UI";

    private readonly List<IntPtr> _handles = [];

    private UiFonts(string family, float scale)
    {
        Family = family;

        Title = Create(20, NativeMethods.FW_BOLD, scale);
        Body = Create(13, NativeMethods.FW_NORMAL, scale);
        Stage = Create(12, NativeMethods.FW_NORMAL, scale);
        Percent = Create(14, NativeMethods.FW_BOLD, scale);
        Small = Create(11, NativeMethods.FW_NORMAL, scale);
        Button = Create(12, NativeMethods.FW_NORMAL, scale);
    }

    public string Family { get; }

    public IntPtr Title { get; }

    public IntPtr Body { get; }

    public IntPtr Stage { get; }

    public IntPtr Percent { get; }

    public IntPtr Small { get; }

    public IntPtr Button { get; }

    public static UiFonts Create(float scale, string programDir)
    {
        string? ttf = FindEmbeddedFont(programDir);

        if (ttf is not null)
        {
            try
            {
                int added = NativeMethods.AddFontResourceExW(ttf, NativeMethods.FR_PRIVATE, IntPtr.Zero);
                Log.Info($"font registered: {Path.GetFileName(ttf)} (faces={added})");

                if (added > 0 && FaceExists(EmbeddedFamily, scale))
                {
                    return new UiFonts(EmbeddedFamily, scale);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("font registration failed: " + ex.Message);
            }
        }

        return new UiFonts(FallbackFamily, scale);
    }

    public void Dispose()
    {
        foreach (IntPtr handle in _handles)
        {
            try
            {
                NativeMethods.DeleteObject(handle);
            }
            catch
            {
                // ignore
            }
        }

        _handles.Clear();
    }

    private static string? FindEmbeddedFont(string programDir)
    {
        // 主程序目录里那份；更新器自己目录可能没有（单文件发布不带 Assets）
        string candidate = Path.Combine(programDir, "Assets", "Fonts", "Nowar-Warcraft-Rounded-CN-Regular.ttf");
        if (!File.Exists(candidate))
        {
            string local = Path.Combine(
                AppContext.BaseDirectory, "Assets", "Fonts", "Nowar-Warcraft-Rounded-CN-Regular.ttf");

            candidate = File.Exists(local) ? local : string.Empty;
        }

        if (candidate.Length == 0)
        {
            return null;
        }

        // 必须先复制到临时目录再注册。
        // AddFontResourceExW 会把字体文件映射进本进程，并一直持有到进程退出；
        // 直接从程序目录加载，就等于把这个目录钉死——而更新做的第一件事正是给目录改名。
        // （实测：不复制的话，改名 60 次 × 500ms 全部 Access denied。）
        try
        {
            string temp = Path.Combine(Path.GetTempPath(), "astrabrew-updater", "ui-font.ttf");
            Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
            File.Copy(candidate, temp, overwrite: true);
            return temp;
        }
        catch
        {
            // 复制失败就别注册字体，回退系统字体，绝不能因此锁住程序目录
            return null;
        }
    }

    /// <summary>建一个临时字体，问 GDI「实际给你的是哪个族」——注册失败时它会悄悄换成别的。</summary>
    private static bool FaceExists(string family, float scale)
    {
        IntPtr hdc = NativeMethods.GetDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero)
        {
            return true;   // 问不出来就别拦着，按成功处理
        }

        IntPtr font = IntPtr.Zero;
        IntPtr previous = IntPtr.Zero;

        try
        {
            font = NativeMethods.CreateFontW(
                -(int)MathF.Round(14 * scale), 0, 0, 0, NativeMethods.FW_NORMAL,
                0, 0, 0, NativeMethods.DEFAULT_CHARSET, 0, 0,
                NativeMethods.CLEARTYPE_QUALITY, 0, family);

            previous = NativeMethods.SelectObject(hdc, font);

            var buffer = new char[64];
            int length = NativeMethods.GetTextFaceW(hdc, buffer.Length, buffer);
            string actual = length > 0 ? new string(buffer, 0, Math.Max(0, length - 1)) : string.Empty;

            return actual.Contains("魔兽", StringComparison.Ordinal)
                || actual.Contains("魔獸", StringComparison.Ordinal);
        }
        finally
        {
            if (previous != IntPtr.Zero)
            {
                NativeMethods.SelectObject(hdc, previous);
            }

            if (font != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(font);
            }

            NativeMethods.ReleaseDC(IntPtr.Zero, hdc);
        }
    }

    private IntPtr Create(int logicalPx, int weight, float scale)
    {
        IntPtr font = NativeMethods.CreateFontW(
            -(int)MathF.Round(logicalPx * scale),
            0,
            0,
            0,
            weight,
            0,
            0,
            0,
            NativeMethods.DEFAULT_CHARSET,
            0,
            0,
            NativeMethods.CLEARTYPE_QUALITY,
            0,
            Family);

        if (font != IntPtr.Zero)
        {
            _handles.Add(font);
        }

        return font;
    }
}

/// <summary>窗口背后的内存位图：所有绘制先落在它上面，最后一次 BitBlt 上去，避免闪烁。</summary>
internal sealed class BackBuffer : IDisposable
{
    private IntPtr _dc;

    private IntPtr _bitmap;

    private IntPtr _previous;

    private int _width;

    private int _height;

    public IntPtr Dc => _dc;

    public void Ensure(IntPtr windowDc, int width, int height)
    {
        if (_dc != IntPtr.Zero && _width == width && _height == height)
        {
            return;
        }

        Dispose();

        _width = width;
        _height = height;
        _dc = NativeMethods.CreateCompatibleDC(windowDc);
        _bitmap = NativeMethods.CreateCompatibleBitmap(windowDc, width, height);
        _previous = NativeMethods.SelectObject(_dc, _bitmap);
    }

    public void Dispose()
    {
        if (_dc != IntPtr.Zero)
        {
            if (_previous != IntPtr.Zero)
            {
                NativeMethods.SelectObject(_dc, _previous);
            }

            if (_bitmap != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(_bitmap);
            }

            NativeMethods.DeleteDC(_dc);
        }

        _dc = IntPtr.Zero;
        _bitmap = IntPtr.Zero;
        _previous = IntPtr.Zero;
        _width = 0;
        _height = 0;
    }
}

/// <summary>GDI 绘制小工具：画实心矩形、圆角条、单行文字。</summary>
internal static class Gdi
{
    public static void Fill(IntPtr hdc, uint rgb, int x, int y, int width, int height)
    {
        IntPtr brush = NativeMethods.CreateSolidBrush(Theme.ToColorRef(rgb));
        if (brush == IntPtr.Zero)
        {
            return;
        }

        var rect = new NativeMethods.RECT { Left = x, Top = y, Right = x + width, Bottom = y + height };
        NativeMethods.FillRect(hdc, ref rect, brush);
        NativeMethods.DeleteObject(brush);
    }

    /// <summary>圆角条：宽不足一个圆角时就画成圆点，避免 RoundRect 退化成一个奇怪的椭圆。</summary>
    public static void RoundedBar(IntPtr hdc, uint rgb, int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        IntPtr brush = NativeMethods.CreateSolidBrush(Theme.ToColorRef(rgb));
        if (brush == IntPtr.Zero)
        {
            return;
        }

        IntPtr previousBrush = NativeMethods.SelectObject(hdc, brush);
        IntPtr previousPen = NativeMethods.SelectObject(hdc, NativeMethods.GetStockObject(NativeMethods.NULL_PEN));

        int diameter = Math.Min(height, width);
        NativeMethods.RoundRect(hdc, x, y, x + width, y + height, diameter, diameter);

        NativeMethods.SelectObject(hdc, previousPen);
        NativeMethods.SelectObject(hdc, previousBrush);
        NativeMethods.DeleteObject(brush);
    }

    public static void Text(
        IntPtr hdc,
        string text,
        IntPtr font,
        uint rgb,
        int x,
        int y,
        int width,
        int height,
        uint flags)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        IntPtr previousFont = NativeMethods.SelectObject(hdc, font);
        NativeMethods.SetBkMode(hdc, NativeMethods.TRANSPARENT);
        NativeMethods.SetTextColor(hdc, Theme.ToColorRef(rgb));

        var rect = new NativeMethods.RECT { Left = x, Top = y, Right = x + width, Bottom = y + height };
        NativeMethods.DrawTextW(hdc, text, text.Length, ref rect, flags | NativeMethods.DT_NOPREFIX);

        NativeMethods.SelectObject(hdc, previousFont);
    }

    /// <summary>量一段文字占多宽（用于右对齐百分比、按文字排按钮）。</summary>
    public static int Measure(IntPtr hdc, string text, IntPtr font)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        IntPtr previousFont = NativeMethods.SelectObject(hdc, font);
        var rect = new NativeMethods.RECT { Left = 0, Top = 0, Right = 4000, Bottom = 400 };
        NativeMethods.DrawTextW(
            hdc, text, text.Length, ref rect, NativeMethods.DT_CALCRECT | NativeMethods.DT_SINGLELINE);

        NativeMethods.SelectObject(hdc, previousFont);
        return rect.Width;
    }
}
