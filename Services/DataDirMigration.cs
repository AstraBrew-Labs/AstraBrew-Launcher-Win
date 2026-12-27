using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace AstraBrew_Launcher.Services
{
    /// <summary>迁移进度：<see cref="Percent"/> 0–100，<see cref="Item"/> 是当前正在搬的顶层条目名。</summary>
    public readonly record struct MoveProgress(double Percent, string Item);

    /// <summary>
    /// 启动器根目录（<see cref="AppPaths.RoamingRoot"/>）的迁移。
    ///
    /// 迁移的是整个默认数据根目录（设置、内置环境、内置酒馆实例、data、logs、pm2 等全部内容），
    /// 语义是**剪切**：旧位置不留副本，旧位置存在同名项时失败并回滚。
    ///
    /// 独立更新器等待启动器退出后，通过无窗口助手调用这份搬运逻辑。
    /// 只有资源映射和运行配置恢复成功，才在同一把锁内提交新路径。
    /// </summary>
    public static class DataDirMigration
    {
        /// <summary>目标目录是否等于当前目录。</summary>
        public static bool IsSame(string left, string right) =>
            string.Equals(AppPaths.NormalizePath(left), AppPaths.NormalizePath(right), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// <paramref name="child"/> 是否在 <paramref name="parent"/> 里面（不是相等）。
        /// 用于拦住「把数据目录设到自己里面」这种搬着搬着就丢数据的选法。
        /// </summary>
        public static bool IsNested(string child, string parent)
        {
            string normalizedChild = AppPaths.NormalizePath(child);
            string normalizedParent = AppPaths.NormalizePath(parent);

            if (string.Equals(normalizedChild, normalizedParent, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string prefix = normalizedParent.EndsWith(Path.DirectorySeparatorChar)
                ? normalizedParent
                : normalizedParent + Path.DirectorySeparatorChar;

            return normalizedChild.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>目录存在且里面有内容（文件或子目录都算）。</summary>
        public static bool HasEntries(string path)
        {
            try
            {
                return Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        /// 目标目录当前有没有写权限。会尝试创建目录并写删一个探测文件；
        /// 返回 true 表示需要管理员权限（由当前用户在启动独立窗口前授权）。
        /// </summary>
        public static bool NeedsElevation(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                string probe = Path.Combine(path, ".astrabrew-write-test-" + Guid.NewGuid().ToString("N"));
                using (File.Create(probe))
                {
                }

                File.Delete(probe);
                return false;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
            {
                return true;
            }
            catch (Exception)
            {
                // 其它错误（路径非法等）不算权限问题，让真正的迁移步骤去报原因
                return false;
            }
        }

        // 在交接前与旧进程退出后各检查一次；不能把正在运行的程序或迁移锁一起搬走。
        internal static void Validate(string source, string destination)
        {
            if (!Path.IsPathFullyQualified(source) || !Path.IsPathFullyQualified(destination) ||
                !IsSame(source, AppPaths.RoamingRoot) || !Directory.Exists(source) ||
                IsSame(source, destination) || IsNested(destination, source) || IsNested(source, destination))
                throw new IOException(L.Get("DataDir.Notify.Nested.Body"));
            foreach (string root in new[] { source, destination })
            {
                // 文件夹选择器也可能返回联接，不能只依靠字符串前缀判断是否互相嵌套。
                for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent)
                    if (dir.LinkTarget != null) throw new IOException(L.F("Versions.TT.Conflict", dir.FullName));
                if (IsSame(root, Path.GetPathRoot(root)!) ||
                    new[] { AppContext.BaseDirectory, AppPaths.LocalRoot, AppPaths.TempRoot }
                        .Any(path => IsSame(path, root) || IsNested(path, root)))
                    throw new IOException(L.Get("Settings.Migration.Reserved.Hint"));
            }
            if (IsNested(destination, AppPaths.TempRoot) || IsNested(destination, AppContext.BaseDirectory))
                throw new IOException(L.Get("Settings.Migration.Reserved.Hint"));
            if (HasEntries(destination)) throw new IOException(L.Get("DataDir.Notify.NotEmpty.Body"));
            using var self = Process.GetCurrentProcess();
            bool busy = false;
            foreach (var process in Process.GetProcessesByName(self.ProcessName))
            {
                using (process)
                {
                    try { if (process.Id != self.Id && process.SessionId == self.SessionId && !process.HasExited) busy = true; }
                    catch (InvalidOperationException) { }
                }
            }
            if (busy) throw new IOException(L.Get("Settings.Migration.OtherWindow.Hint"));
        }

        // ==================== 移动（剪切） ====================

        /// <summary>
        /// 把 <paramref name="oldRoot"/> 的内容整体移动到 <paramref name="newRoot"/>。
        /// 源必须存在，目标必须为空；注册表提交失败也按搬运失败处理。
        /// 中途失败按相反顺序把已移动的条目搬回去。
        /// <paramref name="progress"/> 可选：按字节权重汇报进度（同盘改名瞬间完成时只会看到条目级跳动）。
        /// </summary>
        public static void MoveContents(string oldRoot, string newRoot, Action<MoveProgress>? progress = null, Action<string>? commit = null)
        {
            string oldPath = AppPaths.NormalizePath(oldRoot);
            string newPath = AppPaths.NormalizePath(newRoot);

            if (IsSame(oldPath, newPath) || IsNested(newPath, oldPath) || IsNested(oldPath, newPath))
                throw new IOException(L.Get("DataDir.Notify.Nested.Body"));
            using var lease = TavernLease.Enter();
            TavernLease.CheckIdle();
            Pm2Migration.CheckRootIdle(oldPath);
            Directory.CreateDirectory(newPath);
            if (Directory.EnumerateFileSystemEntries(newPath).Any())
                throw new IOException(L.Get("DataDir.Notify.NotEmpty.Body"));
            string[] entries = Directory.GetFileSystemEntries(oldPath);
            if (entries.Length == 0)
            {
                commit?.Invoke(newPath);
                progress?.Invoke(new MoveProgress(100, string.Empty));
                return;
            }

            var reporter = new MoverReporter(progress, entries);
            string source = ShellFile.ToShellPath(oldPath);
            var restoreConfigs = new TauriData(source).CaptureRuntimeConfigs();
            var restoreLinks = new SharedTavernData(source).DetachForMove();
            void Restore(string path)
            {
                string destination = ShellFile.ToShellPath(path);
                restoreConfigs(new TauriData(destination));
                restoreLinks(new SharedTavernData(destination));
            }
            var moved = new List<(string From, string To)>();

            try
            {
                for (int index = 0; index < entries.Length; index++)
                {
                    string from = entries[index];
                    string name = Path.GetFileName(from);
                    string to = Path.Combine(newPath, name);

                    if (File.Exists(to) || Directory.Exists(to))
                    {
                        throw new IOException($"目标目录已存在同名项：{name}");
                    }

                    reporter.Begin(index, name);

                    if (Directory.Exists(from))
                    {
                        long copied = 0;
                        DirectoryMover.MoveDirectory(from, to, bytes =>
                        {
                            copied += bytes;
                            reporter.ReportCopied(copied, name);
                        });
                    }
                    else
                    {
                        long length = 0;
                        try
                        {
                            length = new FileInfo(from).Length;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                        }

                        DirectoryMover.MoveFile(from, to);
                        reporter.ReportCopied(length, name);
                    }

                    moved.Add((from, to));
                    reporter.End(index, name);
                }
                Restore(newPath);
                try { commit?.Invoke(newPath); }
                catch
                {
                    // 写 HKCU 失败时先拆掉刚重建的联接，再按原顺序反向搬回。
                    new SharedTavernData(ShellFile.ToShellPath(newPath)).DetachForMove();
                    throw;
                }
            }
            catch
            {
                var rollbackErrors = new List<string>();

                for (int index = moved.Count - 1; index >= 0; index--)
                {
                    (string from, string to) = moved[index];
                    try
                    {
                        MoveEntry(to, from);
                    }
                    catch (Exception rollbackError)
                    {
                        rollbackErrors.Add($"{Path.GetFileName(to)}: {rollbackError.Message}");
                    }
                }

                if (rollbackErrors.Count == 0) Restore(oldPath);
                if (rollbackErrors.Count > 0)
                {
                    throw new IOException(
                        "移动失败，且部分条目未能回滚：" + string.Join("; ", rollbackErrors));
                }

                throw;
            }

            // 全部搬完后旧目录应该是空的：试着删掉空壳，删不掉（杀软 / 索引占用）也不影响新路径
            try
            {
                if (!Directory.EnumerateFileSystemEntries(oldPath).Any())
                {
                    Directory.Delete(oldPath, recursive: false);
                }
            }
            catch (Exception)
            {
                // 留着空目录无伤大雅
            }

            progress?.Invoke(new MoveProgress(100, string.Empty));
        }

        private static void MoveEntry(string from, string to)
        {
            if (Directory.Exists(from))
            {
                DirectoryMover.MoveDirectory(from, to);
            }
            else
            {
                DirectoryMover.MoveFile(from, to);
            }
        }

        /// <summary>
        /// 进度换算：按各顶层条目的字节数加权，跨盘复制时用当前条目的已复制字节数细化；
        /// 目标全是空目录（总字节为 0）时退化成按条目数计。节流到约 12 次/秒。
        /// </summary>
        private sealed class MoverReporter
        {
            private readonly Action<MoveProgress>? _sink;
            private readonly long[] _sizes;
            private readonly long _total;
            private readonly int _count;
            private readonly Stopwatch _clock = Stopwatch.StartNew();

            private long _completedBytes;
            private long _copied;
            private int _index;
            private string _item = string.Empty;
            private long _lastMs = -1000;

            public MoverReporter(Action<MoveProgress>? sink, string[] entries)
            {
                _sink = sink;
                _count = Math.Max(1, entries.Length);
                _sizes = new long[entries.Length];

                for (int index = 0; index < entries.Length; index++)
                {
                    long size = Measure(entries[index]);
                    _sizes[index] = size;
                    _total += size;
                }
            }

            public void Begin(int index, string name)
            {
                _index = index;
                _item = name;
                _copied = 0;
                Emit(force: true);
            }

            public void ReportCopied(long copiedInCurrent, string name)
            {
                _item = name;
                _copied = copiedInCurrent;
                Emit(force: false);
            }

            public void End(int index, string name)
            {
                _completedBytes += _sizes[index];
                _copied = 0;
                _item = name;
                Emit(force: true);
            }

            private void Emit(bool force)
            {
                if (_sink is null)
                {
                    return;
                }

                long now = _clock.ElapsedMilliseconds;
                if (!force && now - _lastMs < 80)
                {
                    return;
                }

                _lastMs = now;

                double fraction = _total > 0
                    ? (_completedBytes + _copied) / (double)_total
                    : _index / (double)_count;

                double percent = Math.Clamp(fraction * 100.0, 0, 99.5);
                _sink(new MoveProgress(percent, _item));
            }

            private static long Measure(string path)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        return new FileInfo(path).Length;
                    }

                    long sum = 0;
                    foreach (string file in Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }))
                    {
                        try
                        {
                            sum += new FileInfo(file).Length;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                        }
                    }

                    return sum;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return 0;
                }
            }
        }
    }
}
