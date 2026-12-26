using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace AstraBrew_Launcher.Services
{
    /// <summary>
    /// 盯着「静态资源」目录，文件一变就通知页面刷新——内存缓存不能变成过期数据。
    ///
    /// 只监听角色卡、世界书、预设：**对话不监听**。聊天时 jsonl 每秒都在追加，
    /// 实时刷新会让列表在用户打字过程中反复跳动，还持续占磁盘 IO；
    /// 对话的更新时机改为「进页面且距上次超过一分钟」或手动刷新。
    ///
    /// 600 ms 合并：一次导入会连发几十条事件，逐条处理等于把整页重建几十遍。
    /// </summary>
    public sealed class LibraryWatcher : IDisposable
    {
        private const int DebounceMs = 600;

        private readonly List<FileSystemWatcher> _watchers = new();
        private readonly Timer _debounce;
        private int _pending;
        private volatile bool _disposed;
        private volatile bool _rebind;
        internal bool NeedsRebind => _rebind;
        internal string Root { get; }

        private LibraryWatcher(string root)
        {
            _debounce = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);

            Root = root;
            // 新实例可能连 data/default-user 的上级都还没有。只监听最近存在目录的
            // 下一段名字，不要把整棵父目录或磁盘上的无关变化变成资源重扫。
            string ancestor = root;
            while (!Directory.Exists(ancestor) && Path.GetDirectoryName(ancestor) is { Length: > 0 } parent)
                ancestor = parent;
            // 只关心相关目录的创建、删除和改名，其他 Settings 目录不触发重新扫描。
            if (ancestor == root)
                Watch(root, true, "characters", "worlds", "chats", LibraryFiles.PresetFolder);
            else if (ancestor == Path.GetDirectoryName(root))
                Watch(ancestor, true, Path.GetFileName(root), "characters", "worlds", "chats"); // 兼容旧布局
            else
                Watch(ancestor, true, Path.GetRelativePath(ancestor, root).Split(Path.DirectorySeparatorChar)[0]);
            Watch(TavernLibrary.Prefer(Path.Combine(root, "characters")));
            Watch(TavernLibrary.Prefer(Path.Combine(root, "worlds")));
            Watch(LibraryFiles.PresetDirectory(root), false, "*.json");
        }

        /// <summary>目录变了（换实例）要整个换掉，所以只留一个当前实例。</summary>
        public static LibraryWatcher? Current { get; private set; }

        /// <summary>资源文件发生变动（已合并到一次）。**在后台线程触发**。</summary>
        public event EventHandler? Changed;

        /// <summary>
        /// 静态订阅口：页面只关心「有没有变」，不关心当前是哪个 watcher 实例
        /// （换实例会重建 watcher，实例事件订不上）。
        /// </summary>
        public static event EventHandler? AnyChanged;

        /// <summary>
        /// 确保在盯 <paramref name="root"/>。**必须在数据目录已经确定之后调**
        /// （App.OnLaunched 那个时点实例可能还没解析，目录不存在会导致一个 watcher 都建不起来）。
        /// 根没变就什么都不做，避免每次都重建、丢掉进行中的防抖。
        /// </summary>
        public static void EnsureStarted(string root)
        {
            lock (Gate)
            {
                if (Current is { _rebind: false } && string.Equals(_root, root, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                Current?.Dispose();
                _root = root;
                Current = new LibraryWatcher(root);
            }
        }

        private static readonly object Gate = new();

        private static string? _root;

        public static void Stop()
        {
            lock (Gate)
            {
                Current?.Dispose();
                Current = null;
                _root = null;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            foreach (FileSystemWatcher watcher in _watchers)
            {
                try
                {
                    watcher.EnableRaisingEvents = false;
                    watcher.Dispose();
                }
                catch (Exception)
                {
                    // 目录已经被删：句柄自己会失效
                }
            }

            _watchers.Clear();
            _debounce.Dispose();
        }

        private void Watch(string folder, bool directoriesOnly = false, params string[] filters)
        {
            if (!Directory.Exists(folder))
            {
                // 目录还没建，等待上级目录的创建通知后再绑定
                return;
            }

            try
            {
                var watcher = new FileSystemWatcher(folder)
                {
                    NotifyFilter = directoriesOnly ? NotifyFilters.DirectoryName : NotifyFilters.FileName
                        | NotifyFilters.DirectoryName
                        | NotifyFilters.LastWrite
                        | NotifyFilters.Size,
                    IncludeSubdirectories = false,

                    // 默认 8 KB 缓冲，批量导入时容易溢出；溢出后我们会走一次全量重扫
                    InternalBufferSize = 64 * 1024,
                };

                foreach (string filter in filters) watcher.Filters.Add(filter);

                if (directoriesOnly)
                {
                    watcher.Created += Rebind;
                    watcher.Deleted += Rebind;
                    watcher.Renamed += Rebind;
                }
                watcher.Changed += OnChanged;
                watcher.Created += OnChanged;
                watcher.Deleted += OnChanged;
                watcher.Renamed += OnChanged;
                watcher.Error += OnError;
                watcher.EnableRaisingEvents = true;

                _watchers.Add(watcher);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // 没有权限或路径太长：放弃监听，页面仍有手动刷新
            }
        }

        private void OnChanged(object sender, FileSystemEventArgs e) => Schedule();

        private void Rebind(object sender, FileSystemEventArgs e) => _rebind = true;
        private void OnError(object sender, ErrorEventArgs e) { _rebind = true; Schedule(); }

        private void Schedule()
        {
            if (_disposed)
            {
                return;
            }

            Interlocked.Exchange(ref _pending, 1);
            try { _debounce.Change(DebounceMs, Timeout.Infinite); }
            catch (ObjectDisposedException) { /* root changed during callback */ }
        }

        private void Flush()
        {
            if (_disposed || Interlocked.Exchange(ref _pending, 0) == 0)
            {
                return;
            }

            RuntimeLog.Info("res.watch change");
            if (!LibraryCache.OnFilesChanged(this)) return;
            Changed?.Invoke(this, EventArgs.Empty);
            AnyChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
