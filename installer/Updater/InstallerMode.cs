using System.ComponentModel;
using System.Diagnostics;

namespace AstraBrewUpdater;

/// <summary>
/// 安装版的更新：跑下载下来的 setup.exe（它内部调 MsiInstallProduct），或者旧包留下的 .msi。
///
/// 提权交给对方：setup.exe 的清单是 requireAdministrator，用 ShellExecute 启动它
/// 由系统弹一次 UAC 就够；更新器自己再声明 runas 只会多一层判断。
/// </summary>
internal static class InstallerMode
{
    /// <summary>返回进程退出码；0 与 3010（需要重启才能完成）都算成功。</summary>
    public static async Task<int> RunAsync(string package, Text text, CancellationToken token)
    {
        ProcessStartInfo startInfo;

        if (package.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
        {
            // 老包可能只有 msi：per-machine 安装必须提权，这里只能显式 runas
            startInfo = new ProcessStartInfo("msiexec.exe")
            {
                UseShellExecute = true,
                Verb = "runas",

                // 用 Arguments 字符串而不是 ArgumentList：ShellExecute 这条路最终走的是这个字段，
                // 写成字符串能直接从日志里看出「到底带没带 /qn」，排障时不用再猜。
                Arguments = $"/i \"{package}\" /qn /norestart",
            };
        }
        else
        {
            // setup.exe：/S 是它的静默开关（/quiet 是同义），不需要再给 runas
            startInfo = new ProcessStartInfo(package)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(package) ?? Environment.CurrentDirectory,

                // 同上：用字符串，日志里能直接看到 /S；丢了 /S 会走图形向导，
                // 而向导被取消时 setup.exe 照样返回 0，更新器就会误以为装好了。
                Arguments = "/S",
            };
        }

        Log.Info($"install: {startInfo.FileName} {startInfo.Arguments}");

        Process process;
        try
        {
            process = Process.Start(startInfo)
                ?? throw new UpdateException(text.ErrGeneric, "Process.Start returned null");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // 用户在 UAC 上点了「否」
            throw new UpdateException(text.ErrUac, "UAC cancelled (1223)");
        }

        using (process)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);

            try
            {
                await process.WaitForExitAsync(linked.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                throw new UpdateException(text.ErrInstall.Replace("{0}", "timeout"), "installer timed out");
            }

            Log.Info($"install exit code = {process.ExitCode}");
            return process.ExitCode;
        }
    }
}
