namespace AstraBrewUpdater;

/// <summary>
/// 更新器入口。
///
/// 只做三件事：解析参数 → （探测模式直接返回）→ 建窗跑状态机。
/// 不碰主程序的任何代码：它是独立进程，主程序这时候已经退出了。
///
/// 退出码：0 正常；1 意外错误；2 参数不合法；3 协议不匹配（probe 用）。
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] argv)
    {
        if (!UpdaterArgs.TryParse(argv, out UpdaterArgs args, out string error))
        {
            Log.Init(null);
            Log.Error("invalid arguments: " + error);

            // 参数不对时不要弹窗：这个进程多半是被旧版本按旧约定启动的，
            // 弹一个「更新器参数错误」给用户看毫无意义，写日志然后安静退出。
            return 2;
        }

        if (args.Probe)
        {
            // 主程序用它判断「这个更新器认不认我的参数」，只校验不动作
            return 0;
        }

        Log.Init(args.LogPath);

        try
        {
            using var window = new UpdateWindow(args);
            return window.Run();
        }
        catch (Exception ex)
        {
            Log.Error("fatal", ex);

            try
            {
                NativeMethods.MessageBoxW(
                    IntPtr.Zero,
                    Text.For(args).ErrGeneric + Environment.NewLine + Environment.NewLine + Log.Path,
                    "AstraBrew Launcher",
                    NativeMethods.MB_OK | NativeMethods.MB_ICONINFORMATION);
            }
            catch
            {
                // ignore
            }

            return 1;
        }
    }
}
