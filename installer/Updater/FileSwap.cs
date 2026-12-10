namespace AstraBrewUpdater;

/// <summary>
/// 便携版的换文件：等旧进程退出 → 旧目录改名 .old → .new 顶上 → 后台删 .old。
///
/// 只做「目录整体改名」而不是逐文件覆盖：要么全换、要么不动，
/// 不会留下「一半新一半旧」的目录（这种目录最难排查）。
/// </summary>
internal static class FileSwap
{
    /// <summary>是否已经完成交换。失败界面据此决定要不要提供「回滚」。</summary>
    public static bool AlreadySwapped { get; private set; }

    /// <summary>
    /// 交换后被换下来的旧目录（`.old`）。
    ///
    /// **不立刻删**：新版能不能起来还没验证过。等新版本真的把窗口显示出来之后再删；
    /// 起不来就把这里改回去——用户遇到「更新完打不开」时还有退路，不用卸载重装。
    /// </summary>
    public static string? OldDirectory { get; private set; }

    /// <summary>
    /// 等启动器退出，并等它真的放开 exe 的文件句柄。
    ///
    /// 只看进程有没有退出不够：杀软扫描、资源管理器预览都可能继续持有句柄几百毫秒，
    /// 这时候改名会失败。用一个「独占打开 exe」的探测来确认真放开了。
    /// </summary>
    public static async Task WaitForExitAsync(
        int pid,
        string exePath,
        TimeSpan timeout,
        CancellationToken token)
    {
        DateTime deadline = DateTime.UtcNow + timeout;

        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);

            // PID 可能已经被系统复用给别的程序：名字对不上就别等了
            string expected = Path.GetFileNameWithoutExtension(exePath);
            if (!string.Equals(process.ProcessName, expected, StringComparison.OrdinalIgnoreCase))
            {
                Log.Warn($"pid {pid} is '{process.ProcessName}', not the launcher; skip waiting");
                return;
            }

            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();

                if (process.HasExited)
                {
                    break;
                }

                await Task.Delay(120, token);
            }

            if (!process.HasExited)
            {
                throw new UpdateException(Text.For(true).ErrTimeout, $"pid {pid} still alive");
            }

            await process.WaitForExitAsync(token);
        }
        catch (ArgumentException)
        {
            // 已经退出了，正常
        }

        for (var attempt = 0; attempt < 24; attempt++)
        {
            token.ThrowIfCancellationRequested();

            try
            {
                using var probe = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.None);
                Log.Info($"file handle released after {attempt} probe(s)");
                return;
            }
            catch (IOException)
            {
                await Task.Delay(250, token);
            }
            catch (UnauthorizedAccessException)
            {
                await Task.Delay(250, token);
            }
        }

        Log.Warn("exe still locked after probes; will try to move anyway");
    }

    /// <summary>把 <paramref name="staging"/> 顶替 <paramref name="target"/>，失败自动回滚。</summary>
    public static void Swap(string target, string staging, string exeName, Text text)
    {
        string parent = Path.GetDirectoryName(target) ?? target;
        string old = Path.Combine(parent, Path.GetFileName(target) + ".old");

        if (!Directory.Exists(staging))
        {
            throw new UpdateException(text.ErrCorrupt, "staging missing: " + staging);
        }

        // 上次残留的 .old 先清掉，否则两次旧目录会叠在一起
        TryDelete(old);

        // 重试 60 次 × 500ms ≈ 30 秒。
        // 启动器退出后，杀软/索引器常会把这个目录再扫一遍，扫描期间目录改不了名；
        // 只给 10 秒的话，一次正常的更新会被误判成「目录被占用」。
        Exception? renameOld = null;
        for (var attempt = 0; attempt < 60; attempt++)
        {
            try
            {
                Directory.Move(target, old);
                renameOld = null;

                if (attempt > 0)
                {
                    Log.Info($"rename succeeded after {attempt} retr(ies)");
                }

                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                renameOld = ex;

                if (attempt % 10 == 9)
                {
                    Log.Warn($"rename still blocked ({attempt + 1}/60): {ex.Message}");
                }

                Thread.Sleep(500);
            }
        }

        if (renameOld is not null)
        {
            Log.Error("rename target -> .old failed", renameOld);
            throw new UpdateException(text.ErrBusy, "rename old: " + renameOld.Message);
        }

        try
        {
            Directory.Move(staging, target);
        }
        catch (Exception ex)
        {
            Log.Error("rename .new -> target failed, rolling back", ex);

            try
            {
                Directory.Move(old, target);
                Log.Info("rollback done");
            }
            catch (Exception rollback)
            {
                Log.Error("rollback failed; .old kept for manual recovery", rollback);
            }

            throw new UpdateException(text.ErrRolledBack, "rename new: " + ex.Message);
        }

        // 交换完先验收，再决定要不要删旧版。
        //
        // 这一步是为「更新完反而打不开」准备的：zip 解压中断、杀软把新 exe 当可疑文件删掉、
        // 磁盘写满——都可能得到一个「看着像新版本、其实缺文件」的目录。
        // 这种目录一旦留着，用户双击就是没反应，只能卸载重装。
        // 判定用「主 exe + 同名程序集」两个文件：它们缺任何一个都不可能启动。
        string mainExe = Path.Combine(target, exeName);
        string mainAssembly = Path.Combine(
            target, Path.GetFileNameWithoutExtension(exeName) + ".dll");

        if (!File.Exists(mainExe) || !File.Exists(mainAssembly))
        {
            Log.Error(
                $"new tree incomplete: exe={File.Exists(mainExe)} dll={File.Exists(mainAssembly)} " +
                $"({target})");

            // 残缺的新目录直接删掉，再把旧版换回来——宁可版本没变，也不能留个打不开的目录
            TryDelete(target);

            try
            {
                Directory.Move(old, target);
                Log.Info("rollback done (incomplete new tree)");
            }
            catch (Exception rollback)
            {
                Log.Error("rollback failed; .old kept at " + old, rollback);
            }

            throw new UpdateException(text.ErrRolledBack, "incomplete new tree: " + target);
        }

        AlreadySwapped = true;
        OldDirectory = old;

        Log.Info($"swap done; old tree kept at {old} until the new version reports ready");
    }

    /// <summary>新版确认起来了，才真正删掉旧目录（约 375 MB，不急着删但也不能一直留着）。</summary>
    public static void CleanupOld()
    {
        string? old = OldDirectory;
        OldDirectory = null;

        if (old is not null)
        {
            _ = Task.Run(() => TryDelete(old));
        }
    }

    /// <summary>
    /// 把旧目录换回来，用于「新版起不来」时的一键恢复。
    /// 返回 false 表示没救回来，<paramref name="error"/> 里是原因。
    /// </summary>
    public static bool TryRestoreOld(string target, out string error)
    {
        error = string.Empty;
        string? old = OldDirectory;

        if (old is null || !Directory.Exists(old))
        {
            error = "no .old directory";
            return false;
        }

        try
        {
            // 新目录可能是残缺的（正是因为起不来才要回滚），先移开再删，
            // 保证「旧目录改名」这步不会被半个新目录挡住
            if (Directory.Exists(target))
            {
                string discard = target + ".broken";

                if (Directory.Exists(discard))
                {
                    TryDelete(discard);
                }

                Directory.Move(target, discard);
                _ = Task.Run(() => TryDelete(discard));
            }

            Directory.Move(old, target);
            OldDirectory = null;
            AlreadySwapped = false;
            Log.Info("restored previous version");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("restore failed", ex);
            error = ex.Message;
            return false;
        }
    }

    private static void TryDelete(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        for (var attempt = 0; attempt < 12; attempt++)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(700);
            }
        }

        Log.Warn("could not delete " + directory + "; next launch will clean it");
    }
}
