using System;

namespace AstraBrew_Launcher.Services;

// 使用 ContentRoot 缩放后的逻辑坐标，不读屏幕像素或 DPI。
internal readonly record struct TourBounds(double X, double Y, double Width, double Height)
{
    internal double Right => X + Width;
    internal double Bottom => Y + Height;

    internal TourBounds Spotlight(double width, double height, double padding = 6)
    {
        if (Width <= 0 || Height <= 0 || Right <= 0 || Bottom <= 0 || X >= width || Y >= height)
            return default;
        double left = Math.Max(0, X - padding), top = Math.Max(0, Y - padding);
        double right = Math.Min(width, Right + padding), bottom = Math.Min(height, Bottom + padding);
        return right <= left || bottom <= top ? default : new(left, top, right - left, bottom - top);
    }

    private const double Edge = 12, Gap = 16;

    // 矮窗口内横跨整行的目标只能上下避让；将正文限制在较宽裕的一侧。
    internal double CardHeightLimit(double width, double height, double cardWidth)
    {
        if (Width <= 0 || Height <= 0 || Math.Max(X, width - Right) >= Edge + Gap + cardWidth)
            return Math.Max(0, height - Edge * 2);
        return Math.Max(0, Math.Floor(Math.Max(Y, height - Bottom) - Edge - Gap));
    }

    internal (double X, double Y) PlaceCard(double width, double height, double cardWidth, double cardHeight)
    {
        double maxX = Math.Max(Edge, width - Edge - cardWidth), maxY = Math.Max(Edge, height - Edge - cardHeight);
        if (Width > 0 && Height > 0)
        {
            double y = Math.Clamp(Y + (Height - cardHeight) / 2, Edge, maxY);
            if (Right + Gap <= maxX) return (Right + Gap, y);
            if (X >= Edge + Gap + cardWidth) return (X - Gap - cardWidth, y);
            double x = Math.Clamp(X + (Width - cardWidth) / 2, Edge, maxX);
            if (Bottom + Gap <= maxY) return (x, Bottom + Gap);
            if (Y >= Edge + Gap + cardHeight) return (x, Y - Gap - cardHeight);
        }
        return ((width - cardWidth) / 2, (height - cardHeight) / 2);
    }
}
