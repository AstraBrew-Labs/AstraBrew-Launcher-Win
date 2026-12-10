using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AstraBrewUpdater;

/// <summary>
/// 安装版的更新：**先卸载旧版本，再安装新版本**，全程不动用户数据。
///
/// 为什么不是「直接跑一遍安装包覆盖升级」：
/// · MSI 的 <c>ProductVersion</c> 只取版本号的前三段，<c>0.3.0-Beta.4</c> 与 <c>0.3.0-Beta.5</c>
///   算出来的都是 <c>0.3.0</c>。同版本不算升级，Windows Installer 又不会用同版本文件覆盖已装文件，
///   结果就是「安装成功、退出码 0、文件还是旧的」——更新器据此报「更新完成」，用户打开的却是旧版本。
/// · 旧实现只给 setup.exe 传 <c>/S</c>，装到的是**默认的当前用户目录**。装在 Program Files
///   （为所有人安装）或自定义目录的用户，新版本会落到别处，更新器再去拉原来的 exe，拉起来的还是旧的。
///
/// 现在的链路：
///   1. 记下旧版本号；
///   2. 装新版本——setup.exe 自己会先卸载旧版本再装（一次提权）；只有老包留下的 .msi 才需要
///      更新器自己先按产品码卸一遍；
///   3. 按**原来的目录与作用域**安装；
///   4. 回头核对装出来的版本号——没变就算失败，绝不再报「更新完成」。
///
/// 用户数据为什么安全：MSI 只登记 <c>INSTALLFOLDER</c> 里的程序文件与注册表项；
/// <c>%AppData%\AstraBrew Launcher</c>（设置、实例清单）与 <c>%LocalAppData%\AstraBrew Launcher</c>
/// （缓存、更新包）从来不在安装记录里，卸载不会碰它们。更新器自己与下载的安装包就放在后者下面。
/// </summary>
internal static class InstallerMode
{
    public const int Success = 0;

    public const int RebootRequired = 3010;

    /// <summary>MSI 找不到这个产品：等于「本来就没装」，不算失败。</summary>
    private const int UnknownProduct = 1605;

    private const int ErrorNoMoreItems = 259;

    /// <summary>
    /// 原路径上已经没有可用的启动器了。走到这一步再失败就不能给「打开启动器」：
    /// 那会拉起一个不存在或半新半旧的程序。
    /// </summary>
    public static bool OldRemoved { get; private set; }

    /// <summary>更新前记下的版本号，装完要拿它对比。</summary>
    private static string? PreviousVersion { get; set; }

    public static async Task RunAsync(UpdaterArgs args, Text text, CancellationToken token)
    {
        PreviousVersion = ReadVersion(args.Target, args.Exe);
        bool allUsers = IsMachineScope(args.Target);

        Log.Info($"install: before={PreviousVersion ?? "unknown"} target={args.Target} "
            + $"scope={(allUsers ? "all-users" : "current-user")}");

        try
        {
            int code;

            if (args.Package.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            {
                // 老包只留了 msi：没有引导程序代劳，更新器自己先按产品码卸一遍
                await UninstallByProductCodeAsync(args, text, token);
                await WaitGoneAsync(args.Exe, token);

                code = await RunAsync(
                    new ProcessStartInfo("msiexec.exe")
                    {
                        UseShellExecute = true,
                        Verb = "runas",

                        // 用 Arguments 字符串而不是 ArgumentList：ShellExecute 这条路最终走的是这个字段，
                        // 写成字符串能直接从日志里看出「到底带没带 /qn」，排障时不用再猜。
                        Arguments = $"/i \"{args.Package}\" INSTALLFOLDER=\"{args.Target}\" "
                            + $"INSTALLLOCATION=\"{args.Target}\" REBOOT=ReallySuppress "
                            + (allUsers ? "ALLUSERS=1" : "ALLUSERS=2 MSIINSTALLPERUSER=1")
                            + " /qn /norestart",
                    },
                    text,
                    token);
            }
            else
            {
                // setup.exe：/S 是它的静默开关；/D= 指定目录，/ALLUSERS 保住「为所有人安装」的作用域。
                // 少了这两项，新版本会装到默认的当前用户目录，更新器再拉原路径就还是旧版本。
                // 卸载旧版本由 setup.exe 自己在同一次提权里完成，这里不会再弹第二次 UAC。
                code = await RunAsync(
                    new ProcessStartInfo(args.Package)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = Path.GetDirectoryName(args.Package) ?? Environment.CurrentDirectory,
                        Arguments = "/S"
                            + (allUsers ? " /ALLUSERS" : string.Empty)
                            + $" /D=\"{args.Target}\"",
                    },
                    text,
                    token);
            }

            // 装完必须真的在原路径上见到程序
            if (!File.Exists(args.Exe))
            {
                throw new UpdateException(
                    text.ErrInstallRemoved.Replace("{0}", "missing"),
                    "exe missing after install: " + args.Exe);
            }

            string? installed = ReadVersion(args.Target, args.Exe);
            Log.Info($"install: after={installed ?? "unknown"} (expected {args.Version}, before {PreviousVersion ?? "unknown"})");

            // 版本号和更新前一模一样 = 这次安装没生效（装到了别处，或被同版本文件规则挡掉了）。
            // 宁可报失败，也不能对着旧版本说「更新完成」。
            if (installed is { Length: > 0 } after
                && PreviousVersion is { Length: > 0 } before
                && string.Equals(after, before, StringComparison.OrdinalIgnoreCase))
            {
                throw new UpdateException(text.ErrStillOld, $"version unchanged after install: {after}");
            }

            if (code is not (Success or RebootRequired))
            {
                throw new UpdateException(
                    text.ErrInstallRemoved.Replace("{0}", "0x" + code.ToString("X")),
                    "installer exit code " + code);
            }
        }
        finally
        {
            // 失败界面要不要给「打开启动器」只看一件事：原路径上还有没有程序
            OldRemoved = !File.Exists(args.Exe);
        }
    }

    // ==================== 卸载（仅 .msi 这条路） ====================

    private static async Task UninstallByProductCodeAsync(UpdaterArgs args, Text text, CancellationToken token)
    {
        List<string> codes = FindProductCodes(args.Target);

        if (codes.Count == 0)
        {
            Log.Warn("uninstall: no installed product record found; nothing to remove");
            return;
        }

        foreach (string code in codes)
        {
            Log.Info("uninstall: removing product " + code);

            int exit = await RunAsync(
                new ProcessStartInfo("msiexec.exe")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    Arguments = $"/x {code} /qn /norestart",
                },
                text,
                token);

            if (exit is not (Success or RebootRequired or UnknownProduct))
            {
                throw new UpdateException(
                    text.ErrUninstall.Replace("{0}", "0x" + exit.ToString("X")),
                    "uninstall exit code " + exit);
            }
        }
    }

    /// <summary>
    /// 找出「装在目标目录里的本产品」的产品码。
    /// 用 msi.dll 直接枚举，不读注册表：更新器是单文件裁剪发布，少一个依赖就少一分启动失败的可能。
    /// </summary>
    private static List<string> FindProductCodes(string target)
    {
        var result = new List<string>();

        for (var index = 0; ; index++)
        {
            var buffer = new StringBuilder(39);   // GUID 38 个字符 + 结尾 0
            int rc = MsiEnumProducts(index, buffer);

            if (rc == ErrorNoMoreItems)
            {
                break;
            }

            if (rc != 0)
            {
                Log.Warn($"MsiEnumProducts({index}) failed: 0x{rc:X}");
                break;
            }

            string code = buffer.ToString();
            string? name = GetProductInfo(code, "ProductName");

            if (name is null || !name.StartsWith("AstraBrew Launcher", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? location = GetProductInfo(code, "InstallLocation");

            // 目录对不上的不是这一份（换过目录、装过别的渠道包都会留下记录），别去动它
            if (location is { Length: > 0 }
                && !string.Equals(location.TrimEnd('\\'), target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            result.Add(code);
        }

        return result;
    }

    private static string? GetProductInfo(string productCode, string property)
    {
        int size = 512;
        var buffer = new StringBuilder(size);

        int rc = MsiGetProductInfo(productCode, property, buffer, ref size);

        return rc == 0 ? buffer.ToString() : null;
    }

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern int MsiEnumProducts(int index, StringBuilder productCode);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern int MsiGetProductInfo(string productCode, string property, StringBuilder value, ref int valueSize);

    // ==================== 小工具 ====================

    private static async Task<int> RunAsync(ProcessStartInfo startInfo, Text text, CancellationToken token)
    {
        Log.Info($"run: {startInfo.FileName} {startInfo.Arguments}");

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

            Log.Info($"exit code = {process.ExitCode}");
            return process.ExitCode;
        }
    }

    /// <summary>等旧程序文件真的消失；到点还在就只记一条警告，交给后面的版本核对兜底。</summary>
    private static async Task WaitGoneAsync(string exe, CancellationToken token)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            token.ThrowIfCancellationRequested();

            if (!File.Exists(exe))
            {
                Log.Info($"uninstall: program file removed after {attempt} probe(s)");
                return;
            }

            await Task.Delay(250, token);
        }

        Log.Warn("uninstall: program file still present: " + exe);
    }

    /// <summary>
    /// 读装在目标目录里的版本号。读 dll 而不是 exe：apphost 的版本信息不可靠，
    /// 打包脚本取的也是 dll 的 ProductVersion。
    /// </summary>
    private static string? ReadVersion(string target, string exe)
    {
        try
        {
            string dll = Path.Combine(target, Path.GetFileNameWithoutExtension(exe) + ".dll");
            string probe = File.Exists(dll) ? dll : exe;

            if (!File.Exists(probe))
            {
                return null;
            }

            string? version = FileVersionInfo.GetVersionInfo(probe).ProductVersion;
            return string.IsNullOrWhiteSpace(version) ? null : version.Trim();
        }
        catch (Exception ex)
        {
            Log.Warn("read version failed: " + ex.Message);
            return null;
        }
    }

    /// <summary>
    /// 装在机器级目录（Program Files / ProgramData）就是「为所有人安装」，其余按当前用户处理。
    /// 作用域必须和原来一致：装到 Program Files 的用户被降成当前用户安装，新版本就落到别处去了。
    /// </summary>
    private static bool IsMachineScope(string target)
    {
        string normalized = target.TrimEnd(Path.DirectorySeparatorChar);

        foreach (Environment.SpecialFolder folder in new[]
        {
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData,
        })
        {
            string root = Environment.GetFolderPath(folder);

            if (root.Length == 0)
            {
                continue;
            }

            if (normalized.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
