using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace AstraBrew_Launcher.Services
{
    /// <summary>
    /// 缩略图与刷子的共享缓存。**只能在 UI 线程调用**：<see cref="BitmapImage"/> 与
    /// <see cref="SolidColorBrush"/> 都是 DependencyObject，有线程亲和性，后台映射层不能碰。
    ///
    /// 之前每建一行就 <c>File.Exists</c> + <c>new BitmapImage</c> + <c>new SolidColorBrush</c> × 3，
    /// 35 张卡就是 70 个 BitmapImage（其中 264 px 那批几乎永不显示）与 105 个刷子。
    /// 现在：图片按 (路径, 解码宽度, 修改时间) 缓存，刷子按颜色值共享。
    /// </summary>
    public static class ThumbnailCache
    {
        /// <summary>条目上限。一屏只有六到八张封面，512 条足够覆盖来回滚动。</summary>
        private const int MaxImages = 512;

        private static readonly object Gate = new();
        private static readonly Dictionary<(string Path, int Width), ImageSource?> Images = new();
        private static readonly Dictionary<string, SolidColorBrush> Fills = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<(string Hex, byte Alpha), SolidColorBrush> Tints = new();

        /// <summary>
        /// 取缩略图。<paramref name="modifiedTicks"/> 进键：卡面被换掉后 mtime 变，
        /// 缓存自然失效，不用靠 <c>IgnoreImageCache</c> 这种全局开关。
        /// </summary>
        public static ImageSource? Get(string path, int width, long modifiedTicks = 0, bool ignoreCache = false)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            AssertUiThread();

            // 强制重解（换卡面的即时预览用）：不走缓存，也不写缓存
            if (ignoreCache)
            {
                return Load(path, width);
            }

            (string Path, int Width) key = (path, width);

            lock (Gate)
            {
                if (Images.TryGetValue(key, out ImageSource? cached))
                {
                    return cached;
                }
            }

            ImageSource? image = Load(path, width);

            lock (Gate)
            {
                if (Images.Count >= MaxImages)
                {
                    Images.Clear();
                }

                Images[key] = image;
            }

            return image;
        }

        /// <summary>纯色刷：同一个 hex 全应用共用一个实例。</summary>
        public static SolidColorBrush Brush(string hex)
        {
            AssertUiThread();

            lock (Gate)
            {
                if (!Fills.TryGetValue(hex, out SolidColorBrush? brush))
                {
                    brush = new SolidColorBrush(Parse(hex));
                    Fills[hex] = brush;
                }

                return brush;
            }
        }

        /// <summary>带透明度的同色刷（底色用）。</summary>
        public static SolidColorBrush Tint(string hex, byte alpha)
        {
            AssertUiThread();

            (string Hex, byte Alpha) key = (hex, alpha);

            lock (Gate)
            {
                if (!Tints.TryGetValue(key, out SolidColorBrush? brush))
                {
                    Color color = Parse(hex);
                    brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
                    Tints[key] = brush;
                }

                return brush;
            }
        }

        public static Color Parse(string hex)
        {
            string value = hex.TrimStart('#');
            return Color.FromArgb(
                0xFF,
                Convert.ToByte(value.Substring(0, 2), 16),
                Convert.ToByte(value.Substring(2, 2), 16),
                Convert.ToByte(value.Substring(4, 2), 16));
        }

        /// <summary>换实例 / 删文件后清一遍，避免旧图一直挂在内存里。</summary>
        public static void Clear()
        {
            lock (Gate)
            {
                Images.Clear();
            }
        }

        private static ImageSource? Load(string path, int width)
        {
            try
            {
                var image = new BitmapImage
                {
                    DecodePixelWidth = width,
                    DecodePixelType = DecodePixelType.Logical,
                };

                image.UriSource = new Uri(path);
                return image;
            }
            catch (Exception ex) when (ex is IOException or UriFormatException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        }

        [Conditional("DEBUG")]
        private static void AssertUiThread() => Debug.Assert(IsUiThread, "ThumbnailCache 只能在 UI 线程调用");

        private static bool IsUiThread =>
            Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread() is not null;
    }
}
