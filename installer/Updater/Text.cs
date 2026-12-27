namespace AstraBrewUpdater;

/// <summary>
/// 窗口文案。不走 MRT：更新器要能独立运行（主程序的资源包可能正在被替换），
/// 而且这里总共十几句，按 <c>--lang</c> 选一张表最省事、也最不容易在文件被锁时出错。
/// </summary>
internal sealed record Text
{
    public static Text For(bool chinese) => chinese ? Chinese : English;

    public static Text For(UpdaterArgs args)
    {
        var text = For(args.Chinese);
        if (args.Mode != UpdateMode.Migrate) return text;
        string T(string zh, string en) => args.Chinese ? zh : en;
        return text with
        {
            WindowTitle = T("正在迁移数据", "Moving launcher data"),
            Footer = T("迁移完成后会自动重新打开启动器", "The launcher will reopen when the move is complete"),
            Preparing = T("正在检查数据目录和文件占用…", "Checking data folders and open files…"),
            Launch = T("正在重新打开启动器…", "Reopening the launcher…"),
            WaitWindow = T("正在等待启动器就绪…", "Waiting for the launcher…"),
            Done = T("数据迁移完成", "Data move complete"),
            Failed = T("数据迁移未完成", "Data move interrupted"),
            ErrLaunch = T("数据已迁移，但启动器未能正常打开。请手动打开启动器。", "Data moved, but the launcher did not open. Please open it manually."),
            ErrGeneric = T("无法完成迁移，请查看日志。", "Could not move your data. See the log for details."),
        };
    }

    private static readonly Text Chinese = new()
    {
        WindowTitle = "正在更新",
        Subtitle = "请勿关闭此窗口",
        Footer = "更新期间启动器会自动重启",
        WaitingExit = "正在等待启动器退出…",
        Preparing = "正在准备更新…",
        Swap = "正在替换程序文件…",
        Uninstall = "正在卸载旧版本（保留你的数据）…",
        Reinstall = "正在卸载旧版本并安装新版本（保留你的数据）…",
        Install = "正在安装新版本，可能需要 1–3 分钟…",
        Launch = "正在启动新版本…",
        WaitWindow = "正在等待新版本就绪…",
        Done = "更新完成",
        Failed = "更新失败",
        Elapsed = "已用时 {0}",
        ButtonRestart = "打开启动器",
        ButtonRestore = "恢复旧版本",
        ButtonLog = "查看日志",
        ButtonClose = "关闭",
        ErrNoSpace = "磁盘空间不足，还需要约 {0} MB",
        ErrCorrupt = "更新包已损坏，请重新下载",
        ErrBusy = "无法替换程序文件：目录被占用。请关闭资源管理器窗口，或暂时停用杀毒软件后重试。",
        ErrRolledBack = "替换失败，已回滚到原版本",
        ErrInstall = "安装失败（退出码 {0}）",
        ErrUninstall = "卸载旧版本失败（退出码 {0}），程序仍是旧版本",
        ErrInstallRemoved = "新版本安装失败（退出码 {0}），旧版本已卸载。请手动运行下载好的安装包重新安装。",
        ErrStillOld = "安装已结束，但检测到的仍是旧版本，更新没有生效。请手动运行下载好的安装包完成更新。",
        ErrUac = "已取消管理员授权，程序仍是旧版本",
        ErrLaunch = "新版本没能启动。可以退回更新前的版本，或手动打开启动器。",
        ErrTimeout = "启动器没有在预期时间内退出",
        ErrGeneric = "更新过程中出现意外错误",
        ErrTargetReadOnly = "程序目录不可写。请把它移到有写权限的位置，或改用安装版。",
    };

    private static readonly Text English = new()
    {
        WindowTitle = "Updating",
        Subtitle = "Please keep this window open",
        Footer = "The launcher restarts automatically when done",
        WaitingExit = "Waiting for the launcher to close…",
        Preparing = "Preparing the update…",
        Swap = "Replacing program files…",
        Uninstall = "Removing the previous version (your data is kept)…",
        Reinstall = "Removing the previous version and installing the new one (your data is kept)…",
        Install = "Installing the new version, this may take 1–3 minutes…",
        Launch = "Starting the new version…",
        WaitWindow = "Waiting for the new version…",
        Done = "Update complete",
        Failed = "Update failed",
        Elapsed = "Elapsed {0}",
        ButtonRestart = "Open launcher",
        ButtonRestore = "Restore previous version",
        ButtonLog = "View log",
        ButtonClose = "Close",
        ErrNoSpace = "Not enough disk space — about {0} MB more needed",
        ErrCorrupt = "The update package is damaged. Please download it again.",
        ErrBusy = "Can't replace the program files: the folder is in use. Close Explorer windows or pause your antivirus, then try again.",
        ErrRolledBack = "Replacement failed; rolled back to the previous version",
        ErrInstall = "Installation failed (exit code {0})",
        ErrUninstall = "Could not remove the previous version (exit code {0}); you're still on the old version",
        ErrInstallRemoved = "The new version failed to install (exit code {0}) and the previous version was removed. Please run the downloaded installer manually.",
        ErrStillOld = "The install finished but the old version is still there, so the update did not take effect. Please run the downloaded installer manually.",
        ErrUac = "Administrator permission was cancelled; you're still on the old version",
        ErrLaunch = "The new version didn't start. Go back to the previous version, or open the launcher manually.",
        ErrTimeout = "The launcher didn't exit in time",
        ErrGeneric = "Something went wrong during the update",
        ErrTargetReadOnly = "The program folder isn't writable. Move it somewhere writable, or use the installer version.",
    };

    public required string WindowTitle { get; init; }

    public required string Subtitle { get; init; }

    public required string Footer { get; init; }

    public required string WaitingExit { get; init; }

    public required string Preparing { get; init; }

    public required string Swap { get; init; }

    public required string Uninstall { get; init; }

    public required string Reinstall { get; init; }

    public required string Install { get; init; }

    public required string Launch { get; init; }

    public required string WaitWindow { get; init; }

    public required string Done { get; init; }

    public required string Failed { get; init; }

    public required string Elapsed { get; init; }

    public required string ButtonRestart { get; init; }

    public required string ButtonRestore { get; init; }

    public required string ButtonLog { get; init; }

    public required string ButtonClose { get; init; }

    public required string ErrNoSpace { get; init; }

    public required string ErrCorrupt { get; init; }

    public required string ErrBusy { get; init; }

    public required string ErrRolledBack { get; init; }

    public required string ErrInstall { get; init; }

    public required string ErrUninstall { get; init; }

    public required string ErrInstallRemoved { get; init; }

    public required string ErrStillOld { get; init; }

    public required string ErrUac { get; init; }

    public required string ErrLaunch { get; init; }

    public required string ErrTimeout { get; init; }

    public required string ErrGeneric { get; init; }

    public required string ErrTargetReadOnly { get; init; }
}

/// <summary>更新过程中的异常：<see cref="UserText"/> 会原样显示在失败界面上。</summary>
internal sealed class UpdateException(string userText, string detail) : Exception(detail)
{
    public string UserText { get; } = userText;
}
