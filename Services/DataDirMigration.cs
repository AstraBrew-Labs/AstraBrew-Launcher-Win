using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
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
    /// 迁移期间启动器**保持打开**并显示进度：
    /// · 先暂停日志落盘（<see cref="RuntimeLog.Suspend"/>）与设置写盘（<see cref="SettingsStore.Suspend"/>），
    ///   旧目录里不再有被本进程占着的文件；
    /// · 目标有写权限时就在后台线程直接搬，进度实时回传界面；
    /// · 目标需要管理员权限时以 UAC 拉起无界面助手（同一 exe 带 <c>--data-root-move</c>），
    ///   主进程不退出，轮询助手写的进度文件并更新界面；
    /// · 搬完由主进程写注册表（<see cref="AppPaths.WriteRoot"/>），随后恢复日志与设置写入、
    ///   刷新依赖路径的缓存；写注册表失败则把数据搬回旧位置并恢复现场。
    /// </summary>
    public static class DataDirMigration
    {
        private const string MoveSwitch = "--data-root-move";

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
        /// 返回 true 表示需要管理员权限（供设置页决定是否直接以 UAC 拉起助手）。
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

        // ==================== 移动（剪切） ====================

        /// <summary>
        /// 把 <paramref name="oldRoot"/> 的内容整体移动到 <paramref name="newRoot"/>。
        /// 旧目录为空 / 不存在时只确保新目录存在；目标里已有同名项时抛异常，不覆盖。
        /// 中途失败按相反顺序把已移动的条目搬回去。
        /// <paramref name="progress"/> 可选：按字节权重汇报进度（同盘改名瞬间完成时只会看到条目级跳动）。
        /// </summary>
        public static void MoveContents(string oldRoot, string newRoot, Action<MoveProgress>? progress = null)
        {
            string oldPath = AppPaths.NormalizePath(oldRoot);
            string newPath = AppPaths.NormalizePath(newRoot);

            Directory.CreateDirectory(newPath);

            if (!Directory.Exists(oldPath) || IsSame(oldPath, newPath))
            {
                progress?.Invoke(new MoveProgress(100, string.Empty));
                return;
            }

            string[] entries = Directory.GetFileSystemEntries(oldPath);
            if (entries.Length == 0)
            {
                progress?.Invoke(new MoveProgress(100, string.Empty));
                return;
            }

            var reporter = new MoverReporter(progress, entries);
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
                    foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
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

        // ==================== 提权迁移助手 ====================

        /// <summary>本次进程是不是被作为「迁移助手」拉起来的。</summary>
        public static bool IsMoveRequest(string[] args) => Array.IndexOf(args, MoveSwitch) >= 0;

        /// <summary>
        /// 以管理员身份（UAC）拉起无界面迁移助手；主进程留在原地等它并轮询进度文件。
        /// 返回的 <c>Process</c> 非空表示已启动，<c>Canceled</c> 表示用户在 UAC 上点了「否」。
        /// </summary>
        public static (Process? Process, bool Canceled, string? Error) StartElevatedHelper(
            string oldRoot,
            string newRoot,
            string progressFile,
            string resultFile)
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath))
            {
                return (null, false, "找不到启动器可执行文件");
            }

            var startInfo = new ProcessStartInfo(exePath)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory,
                Arguments =
                    $"{MoveSwitch} {QuoteArgument(oldRoot)} {QuoteArgument(newRoot)} {QuoteArgument(progressFile)} {QuoteArgument(resultFile)}",
            };

            try
            {
                Process? process = Process.Start(startInfo);
                return process is null
                    ? (null, false, "无法启动迁移进程")
                    : (process, false, null);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                // 用户在 UAC 提示上点了「否」
                return (null, true, null);
            }
            catch (Exception ex)
            {
                return (null, false, ex.Message);
            }
        }

        /// <summary>
        /// 迁移助手入口。在 <c>App.OnLaunched</c> 最前面调用，之后直接 <c>Environment.Exit</c>，不建窗口。
        ///
        /// 参数：<c>--data-root-move "旧根" "新根" "进度文件" "结果文件"</c>。
        /// 只负责搬文件：搬完 / 失败（已回滚）写结果文件并返回退出码，注册表由主进程写。
        /// 启动前主进程已暂停日志与设置写入，所以这里不需要等主进程退出。
        /// </summary>
        public static int RunHelper(string[] args)
        {
            int index = Array.IndexOf(args, MoveSwitch);
            if (index < 0 || index + 4 >= args.Length)
            {
                return 2;
            }

            string oldRoot = args[index + 1];
            string newRoot = args[index + 2];
            string progressFile = args[index + 3];
            string resultFile = args[index + 4];

            var clock = Stopwatch.StartNew();
            long lastWriteMs = -1000;

            void Report(MoveProgress progress)
            {
                long now = clock.ElapsedMilliseconds;
                if (progress.Percent < 100 && now - lastWriteMs < 80)
                {
                    return;
                }

                lastWriteMs = now;
                WriteProgressFile(progressFile, progress);
            }

            try
            {
                MoveContents(oldRoot, newRoot, Report);
            }
            catch (Exception ex)
            {
                TryWriteFile(resultFile, ex.Message);
                return 1;
            }

            TryWriteFile(resultFile, string.Empty);
            return 0;
        }

        // ==================== 进度 / 结果文件 ====================

        /// <summary>把进度写到约定文件（临时文件改名，避免主进程读到半截）。写不进去不影响迁移。</summary>
        public static void WriteProgressFile(string path, MoveProgress progress)
        {
            try
            {
                string temp = path + ".tmp";
                File.WriteAllText(
                    temp,
                    progress.Percent.ToString("0.0", CultureInfo.InvariantCulture) + "|" + progress.Item);
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception)
            {
                // 进度文件只是给界面看的，写不进去也要继续搬
            }
        }

        /// <summary>读取进度文件；不存在 / 正在改名 / 格式不对都返回 null。</summary>
        public static MoveProgress? ReadProgressFile(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                string raw = File.ReadAllText(path);
                int bar = raw.IndexOf('|');
                if (bar < 0)
                {
                    return null;
                }

                if (!double.TryParse(
                        raw[..bar],
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out double percent))
                {
                    return null;
                }

                return new MoveProgress(percent, raw[(bar + 1)..]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static void TryWriteFile(string path, string text)
        {
            try
            {
                File.WriteAllText(path, text);
            }
            catch (Exception)
            {
                // 结果文件写不进去时主进程会退回按退出码判断
            }
        }

        /// <summary>
        /// 给命令行参数加引号。末尾带反斜杠的路径（例如盘符根目录 D: 后跟反斜杠）要多写一个反斜杠，
        /// 否则 Windows 的命令行解析会把结束引号当成转义字符吞掉。
        /// </summary>
        private static string QuoteArgument(string value)
        {
            string escaped = value.EndsWith("\\", StringComparison.Ordinal)
                ? value + "\\"
                : value;

            return "\"" + escaped + "\"";
        }
    }
}
