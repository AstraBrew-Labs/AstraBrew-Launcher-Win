using System;
using System.Threading;
using System.Threading.Tasks;

namespace AstraBrew_Launcher.Services
{
    /// <summary>
    /// 资源快照的内存缓存（L1）。**全应用共用一个加载任务**：页面进来、启动预热、
    /// 换实例重载都调 <see cref="EnsureLoadedAsync"/>，绝不会并发跑第二份扫盘。
    ///
    /// 为什么需要它：机械盘上一次完整扫描要几秒，而用户只是从别的页面切回来——
    /// 数据没变就没有理由重读。失效由调用方显式触发（换语言、导入、删除、监听到文件变动）。
    /// </summary>
    public static class LibraryCache
    {
        private static readonly object Sync = new();

        private static LibrarySnapshot? _snapshot;
        private static Task<LibrarySnapshot>? _inflight;
        private static string? _root;

        /// <summary>快照已更新（预热完成或重新加载完毕）。</summary>
        public static event EventHandler? Updated;

        /// <summary>命中就直接拿，0 次磁盘 IO。</summary>
        public static bool TryGet(string root, out LibrarySnapshot snapshot)
        {
            lock (Sync)
            {
                if (_snapshot is not null && SameRoot(root))
                {
                    snapshot = _snapshot;
                    return true;
                }
            }

            snapshot = default!;
            return false;
        }

        /// <summary>
        /// 单飞加载：同一根目录正在加载时，所有调用方拿到的是**同一个** Task。
        /// 这是「预热 + 进页面 + 换实例」不互相打架的前提。
        /// </summary>
        public static Task<LibrarySnapshot> EnsureLoadedAsync(string root)
        {
            lock (Sync)
            {
                if (_snapshot is not null && SameRoot(root))
                {
                    return Task.FromResult(_snapshot);
                }

                if (_inflight is not null && SameRoot(root))
                {
                    return _inflight;
                }

                _root = root;
                _inflight = LoadAsync(root);

                return _inflight;
            }
        }

        /// <summary>数据可能变了（换语言、导入、删除、文件监听）：下次调用重新扫。</summary>
        public static void Invalidate()
        {
            lock (Sync)
            {
                _snapshot = null;
                _inflight = null;
            }
        }

        /// <summary>
        /// 启动后台预热。失败静默：预热只是把「第一次进页面」的等待提前，
        /// 它失败不该让用户看到任何提示，进页面时照常按需加载。
        /// </summary>
        public static void WarmUp()
        {
            string root = TavernLibrary.UserDirectory();

            _ = Task.Run(async () =>
            {
                try
                {
                    await EnsureLoadedAsync(root).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // 预热失败不影响任何功能
                }
            });
        }

        private static async Task<LibrarySnapshot> LoadAsync(string root)
        {
            try
            {
                LibrarySnapshot snapshot = await TavernLibrary.LoadAsync().ConfigureAwait(false);

                lock (Sync)
                {
                    // 期间若被 Invalidate 过，_inflight 已被清空：这份结果仍然可用，
                    // 只是不要覆盖「已经有人发起的新一轮」
                    if (_inflight is not null)
                    {
                        _snapshot = snapshot;
                        _root = snapshot.UserRoot;
                        _inflight = null;
                    }
                }

                // 根目录确定了才起监听：早于这一步，目录可能还不存在
                LibraryWatcher.EnsureStarted(snapshot.UserRoot);

                // 顺手清掉换实例后留下的旧索引目录
                LibraryIndex.Maintain(snapshot.UserRoot);

                Updated?.Invoke(null, EventArgs.Empty);

                return snapshot;
            }
            catch (Exception)
            {
                lock (Sync)
                {
                    _inflight = null;
                }

                throw;
            }
        }

        private static bool SameRoot(string root) =>
            string.Equals(_root, root, StringComparison.OrdinalIgnoreCase);
    }
}
