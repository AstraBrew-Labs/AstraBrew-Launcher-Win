using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace AstraBrew_Launcher.Services
{
    /// <summary>实际被选中的 shell。</summary>
    public enum ShellHost
    {
        /// <summary>PowerShell 7+（pwsh.exe）。</summary>
        Pwsh,

        /// <summary>Windows 自带的 Windows PowerShell 5.1（Win10 上通常只有这一个）。</summary>
        WindowsPowerShell,

        /// <summary>命令提示符（cmd.exe）。</summary>
        Cmd,
    }

    /// <summary>
    /// 启动器调用命令行时的唯一出口。
    ///
    /// 两条硬性规则：
    /// 1. **每个要跑的命令都准备两份脚本**（pwsh 版与 cmd 版），由这里按可用性挑一份。
    ///    不要写「一份脚本两种 shell 通用」——语法不同，迟早有一边炸。
    /// 2. **cmd 是兜底**：设置里选 pwsh 但本机没有 PowerShell 时自动降级到 cmd，
    ///    并记一行日志，别让用户对着一条「命令无法执行」发呆。
    ///
    /// Win10 兼容：Win10 默认没有 pwsh 7，只有 <c>System32\WindowsPowerShell\v1.0\powershell.exe</c>（5.1）。
    /// 所以 pwsh 这一档要按 pwsh → 5.1 的顺序找；脚本本身也不要只按 7 的语法写。
    /// </summary>
    public static class ShellRunner
    {
        private static ShellHost? _logged;

        /// <summary>
        /// 按设置与可用性解析实际要用的 shell。
        /// 用户选的那一档优先；它不在本机时按「新 → 旧 → cmd」降级，cb 只在实在没有 PowerShell 时用。
        /// </summary>
        public static ShellHost Resolve()
        {
            ShellHost host;

            switch (LauncherSettings.Terminal)
            {
                case TerminalKind.Cmd:
                    // 用户明确选了 cmd：不再自作主张换成 PowerShell
                    host = ShellHost.Cmd;
                    break;

                case TerminalKind.WindowsPowerShell:
                    host = Locate(ShellHost.WindowsPowerShell) is not null
                        ? ShellHost.WindowsPowerShell
                        : Locate(ShellHost.Pwsh) is not null
                            ? ShellHost.Pwsh
                            : ShellHost.Cmd;
                    break;

                default:
                    host = Locate(ShellHost.Pwsh) is not null
                        ? ShellHost.Pwsh
                        : Locate(ShellHost.WindowsPowerShell) is not null
                            ? ShellHost.WindowsPowerShell
                            : ShellHost.Cmd;
                    break;
            }

            if (_logged != host)
            {
                _logged = host;
                RuntimeLog.Info($"shell.host={host} setting={LauncherSettings.Terminal}");
            }

            return host;
        }

        /// <summary>找某个 shell 的可执行文件；找不到返回 null。</summary>
        public static string? Locate(ShellHost host)
        {
            switch (host)
            {
                case ShellHost.Pwsh:
                    return FindOnPath("pwsh.exe")
                        ?? FirstExisting(
                            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe"),
                            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "PowerShell", "7", "pwsh.exe"));

                case ShellHost.WindowsPowerShell:
                    return FirstExisting(
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"));

                default:
                    string? comspec = Environment.GetEnvironmentVariable("ComSpec");
                    return !string.IsNullOrWhiteSpace(comspec) && File.Exists(comspec)
                        ? comspec
                        : FirstExisting(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"));
            }
        }

        /// <summary>本机有没有可用的 pwsh（7+）。设置页拿它做提示。</summary>
        public static bool HasPwsh => Locate(ShellHost.Pwsh) is not null;

        /// <summary>本机有没有 Windows PowerShell（5.1）。</summary>
        public static bool HasWindowsPowerShell => Locate(ShellHost.WindowsPowerShell) is not null;

        /// <summary>
        /// 跑一段脚本：<paramref name="pwshScript"/> 与 <paramref name="cmdScript"/> 是同一件事的两种写法。
        ///
        /// 调用方负责把两份都写对——PowerShell 里是 <c>Get-ChildItem</c>，cmd 里是 <c>dir /b</c>，
        /// 不存在「一份脚本两端通吃」的写法。
        /// </summary>
        public static ProcessStartInfo Script(string pwshScript, string cmdScript, string? workDirectory = null)
        {
            ShellHost host = Resolve();
            ProcessStartInfo startInfo;

            if (host == ShellHost.Cmd)
            {
                string exe = Locate(ShellHost.Cmd) ?? "cmd.exe";
                startInfo = new ProcessStartInfo(exe);

                startInfo.ArgumentList.Add("/d");
                startInfo.ArgumentList.Add("/s");
                startInfo.ArgumentList.Add("/c");
                startInfo.ArgumentList.Add(cmdScript);
            }
            else
            {
                string exe = Locate(host) ?? "powershell.exe";
                startInfo = new ProcessStartInfo(exe);

                // -NoProfile：不加载用户的 profile，避免被自定义函数/别名改变行为
                // -ExecutionPolicy Bypass：本机策略可能是 Restricted
                startInfo.ArgumentList.Add("-NoProfile");
                startInfo.ArgumentList.Add("-NonInteractive");
                startInfo.ArgumentList.Add("-ExecutionPolicy");
                startInfo.ArgumentList.Add("Bypass");
                startInfo.ArgumentList.Add("-Command");
                startInfo.ArgumentList.Add(pwshScript);
            }

            startInfo.UseShellExecute = false;
            startInfo.RedirectStandardOutput = true;
            startInfo.RedirectStandardError = true;
            startInfo.StandardOutputEncoding = System.Text.Encoding.UTF8;
            startInfo.StandardErrorEncoding = System.Text.Encoding.UTF8;

            if (workDirectory is { Length: > 0 })
            {
                startInfo.WorkingDirectory = workDirectory;
            }

            ApplyWindow(startInfo);

            return startInfo;
        }

        /// <summary>用一个 .ps1 脚本文件启动 PowerShell（没有可用 PowerShell 时抛异常）。</summary>
        public static ProcessStartInfo PowerShellFile(string scriptPath, string? workDirectory = null)
        {
            ShellHost host = Locate(ShellHost.Pwsh) is not null
                ? ShellHost.Pwsh
                : Locate(ShellHost.WindowsPowerShell) is not null
                    ? ShellHost.WindowsPowerShell
                    : ShellHost.Cmd;

            if (host == ShellHost.Cmd)
            {
                // cmd 跑不了 .ps1：这里必须明确失败，别让用户看到一条语焉不详的 cmd 报错
                throw new InvalidOperationException(L.Get("Shell.NoPowerShell"));
            }

            var startInfo = new ProcessStartInfo(Locate(host)!);

            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-ExecutionPolicy");
            startInfo.ArgumentList.Add("Bypass");
            startInfo.ArgumentList.Add("-WindowStyle");
            startInfo.ArgumentList.Add("Hidden");
            startInfo.ArgumentList.Add("-File");
            startInfo.ArgumentList.Add(scriptPath);

            startInfo.UseShellExecute = false;

            if (workDirectory is { Length: > 0 })
            {
                startInfo.WorkingDirectory = workDirectory;
            }

            ApplyWindow(startInfo);

            return startInfo;
        }

        /// <summary>
        /// 统一的窗口策略。正常全部隐藏；开了「调用命令行时显示窗口」才把黑框放出来——
        /// 这个是排错开关，默认必须是关的，否则用户会被一串一闪而过的窗口吓到。
        /// </summary>
        public static void ApplyWindow(ProcessStartInfo startInfo)
        {
            bool show = LauncherSettings.ShowCommandWindows;

            startInfo.CreateNoWindow = !show;
            startInfo.WindowStyle = show ? ProcessWindowStyle.Normal : ProcessWindowStyle.Hidden;
        }

        /// <summary>跑一段脚本并收齐输出。shell 选不了时返回失败，不抛。</summary>
        public static async Task<(int Code, string Stdout, string Stderr)> RunAsync(
            string pwshScript,
            string cmdScript,
            string? workDirectory,
            CancellationToken token)
        {
            try
            {
                ProcessStartInfo startInfo = Script(pwshScript, cmdScript, workDirectory);

                using var process = new Process { StartInfo = startInfo };

                if (!process.Start())
                {
                    return (-1, string.Empty, L.Get("Shell.CannotStart"));
                }

                Task<string> stdout = process.StandardOutput.ReadToEndAsync(token);
                Task<string> stderr = process.StandardError.ReadToEndAsync(token);

                await process.WaitForExitAsync(token).ConfigureAwait(false);

                return (process.ExitCode, (await stdout.ConfigureAwait(false)).Trim(), (await stderr.ConfigureAwait(false)).Trim());
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return (-1, string.Empty, ex.Message);
            }
        }

        private static string? FindOnPath(string fileName)
        {
            string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

            foreach (string raw in path.Split(Path.PathSeparator))
            {
                string dir = raw.Trim().Trim('"');

                if (dir.Length == 0)
                {
                    continue;
                }

                string candidate = Path.Combine(dir, fileName);

                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static string? FirstExisting(params string?[] candidates)
        {
            foreach (string? candidate in candidates)
            {
                if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }
    }
}
