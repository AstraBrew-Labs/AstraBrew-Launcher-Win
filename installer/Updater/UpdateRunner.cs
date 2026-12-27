using System.Diagnostics;

namespace AstraBrewUpdater;

/// <summary>更新器 → 窗口的进度回填。实现方负责切回界面线程。</summary>
internal interface IProgressSink
{
    /// <summary>
    /// 进入一个阶段。<paramref name="creeping"/> 为真时，窗口会让进度在这段里缓慢爬升，
    /// 但**永远不超过 <paramref name="cap"/>**——执行阶段没有真实进度，走满就会让人以为卡死。
    /// </summary>
    void Stage(string stage, double percent, bool creeping = false, double cap = 0);

    void Complete(string stage);

    void Failed(string message, string? detail, bool canRetry);
}

/// <summary>
/// 更新流程的状态机。跑在工作线程上，只通过 <see cref="IProgressSink"/> 与界面交互。
/// </summary>
internal sealed class UpdateRunner(UpdaterArgs args)
{
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(90);

    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(90);

    public async Task RunAsync(IProgressSink ui, CancellationToken token)
    {
        Text text = Text.For(args);

        using Handshake? handshake = Handshake.TryAcquire();
        if (handshake is null)
        {
            // 已经有一个更新器在换文件了：再换一次只会互相踩
            Log.Warn("another updater is already running; exit");
            ui.Failed(text.ErrGeneric, "another updater holds the mutex", canRetry: false);
            return;
        }

        try
        {
            ui.Stage(text.WaitingExit, 5);
            if (args.Mode == UpdateMode.Migrate)
            {
                await MigrationMode.RunAsync(args, text, handshake.Token, ui, ExitTimeout, token);
            }
            else
            {
                await FileSwap.WaitForExitAsync(args.Pid, args.Exe, ExitTimeout, token);

                ui.Stage(text.Preparing, 10);
                Prepare(text);

                if (args.Mode == UpdateMode.Portable)
                {
                    ui.Stage(text.Swap, 72, creeping: true, cap: 72);

                    // 交换会卡住界面线程一小会儿（改名 + 重试），放到线程池
                    await Task.Run(
                        () => FileSwap.Swap(args.Target, args.Staging, Path.GetFileName(args.Exe), text),
                        token);
                }
                else
                {
                    // 安装版：先卸载旧版本、再按原目录与作用域装新的（用户数据一律保留）。
                    // setup.exe 会在同一次提权里把两步做完，这里只需要一段进度。
                    ui.Stage(text.Reinstall, 55, creeping: true, cap: 88);
                    await InstallerMode.RunAsync(args, text, token);
                }
            }

            ui.Stage(text.Launch, 90, creeping: true, cap: 92);

            using ProcessHandle child = Launch(handshake.Token, text);

            ui.Stage(text.WaitWindow, 96, creeping: true, cap: 96);
            bool ready = handshake.WaitReady(child, ReadyTimeout, token);

            if (!ready)
            {
                // 文件已经换好/装好了，属于「成功但慢」：绝不能回滚
                Log.Warn("new process did not signal ready in time");
                ui.Failed(text.ErrLaunch, "ready event not signaled", canRetry: true);
                return;
            }

            // 新版窗口都出来了，旧目录才算真的用不上了
            if (args.Mode == UpdateMode.Portable) FileSwap.CleanupOld();

            ui.Complete(text.Done);

            // 让「更新完成」露一下脸，再收工
            await Task.Delay(600, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            Log.Warn("cancelled");
        }
        catch (UpdateException ex)
        {
            Log.Error("update failed", ex);

            // 已经没有退路时（文件已换好 / 旧版本已卸载）不能再给「打开启动器」：
            // 那会拉起一个不存在或半新半旧的程序。
            ui.Failed(ex.UserText, ex.Message, canRetry: !FileSwap.AlreadySwapped && !InstallerMode.OldRemoved);
        }
        catch (Exception ex)
        {
            Log.Error("update failed (unexpected)", ex);
            ui.Failed(text.ErrGeneric, ex.ToString(), canRetry: !FileSwap.AlreadySwapped && !InstallerMode.OldRemoved);
        }
    }

    /// <summary>动手前把「要用的东西还在不在」确认一遍，别等改完名才发现包是空的。</summary>
    private void Prepare(Text text)
    {
        if (!File.Exists(args.Package))
        {
            throw new UpdateException(text.ErrCorrupt, "package vanished: " + args.Package);
        }

        if (args.Mode == UpdateMode.Portable)
        {
            string stagedExe = Path.Combine(args.Staging, Path.GetFileName(args.Exe));
            if (!File.Exists(stagedExe))
            {
                throw new UpdateException(text.ErrCorrupt, "staged exe missing: " + stagedExe);
            }

            try
            {
                DriveInfo drive = new(args.Target);
                long needed = 50L * 1024 * 1024;   // 交换本身不占空间，留一点余量给临时文件
                if (drive.AvailableFreeSpace < needed)
                {
                    throw new UpdateException(
                        text.ErrNoSpace.Replace("{0}", "50"),
                        "low disk space: " + drive.AvailableFreeSpace);
                }
            }
            catch (UpdateException)
            {
                throw;
            }
            catch
            {
                // 盘符信息拿不到就算了，不要因为这个挡住更新
            }
        }
    }

    private ProcessHandle Launch(string token, Text text)
    {
        var startInfo = new ProcessStartInfo(args.Exe)
        {
            // Windows App SDK 的依赖解析依赖启动目录
            WorkingDirectory = args.Target,
            UseShellExecute = false,
            ArgumentList = { "--update-token", token },
        };

        try
        {
            Process process = Process.Start(startInfo)
                ?? throw new UpdateException(text.ErrLaunch, "Process.Start returned null");

            Log.Info($"launched launcher: pid={process.Id}");
            return new ProcessHandle(process);
        }
        catch (Exception ex) when (ex is not UpdateException)
        {
            throw new UpdateException(text.ErrLaunch, "launch failed: " + ex.Message);
        }
    }
}
