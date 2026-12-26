using System;

namespace AstraBrew_Launcher.Services;

/// <summary>累积高精度滚轮的小步进；换方向、移出或到达边界时不留反向欠量。</summary>
internal sealed class PageWheel
{
    private const int Notch = 120;
    private int _remainder;

    internal void Reset() => _remainder = 0;

    internal int Move(int current, int count, int delta)
    {
        if (count <= 1 || (current == 0 && delta > 0) || (current == count - 1 && delta < 0))
        {
            Reset();
            return current;
        }
        if (Math.Sign(delta) != Math.Sign(_remainder)) Reset();
        int total = _remainder + delta;
        _remainder = total % Notch;
        return Math.Clamp(current - total / Notch, 0, count - 1);
    }
}
