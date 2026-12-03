using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AstraBrew_Launcher.Services
{
    /// <summary>
    /// 从 git 远端问「最新版本是多少」。
    ///
    /// 为什么需要它：版本号原本只走 GitHub 的 Releases 接口（api.github.com），
    /// 而**下载走的是 git 克隆**——两条完全不同的链路。接口被限流、被中间层拦掉、
    /// 或只是赶上一次超时，界面就显示「查版本失败了」，可用户再点一次「下载」却能装上最新版，
    /// 因为 git 那条路一直是通的。
    ///
    /// 所以在发布接口拿不到列表时，改问克隆要用的那个远端：<c>git ls-remote --tags --refs</c>。
    /// 能下载就一定能拿到版本号，两者从此不会互相打架。
    /// </summary>
    public static class TavernTagProbe
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(25);

        /// <summary>只认 <c>1.12.14</c> / <c>v1.12.14</c> 这种形状，分支名与预发布标签一律不碰。</summary>
        private static readonly Regex TagPattern = new(@"^v?(?<num>\d+(?:\.\d+)+)$", RegexOptions.Compiled);

        public static async Task<string?> TryLatestAsync(
            IReadOnlyList<SourceTarget> targets,
            CancellationToken token)
        {
            string? git = GitCommand.LocateGit();

            if (git is null || targets.Count == 0)
            {
                return null;
            }

            foreach (SourceTarget target in targets)
            {
                token.ThrowIfCancellationRequested();

                string? output = await RunAsync(git, target.Url, token).ConfigureAwait(false);
                string? tag = Pick(output);

                if (tag is not null)
                {
                    RuntimeLog.Info($"res.tag source={target.Name} tag={tag}");
                    return tag;
                }
            }

            RuntimeLog.Info("res.tag failed");

            return null;
        }

        private static async Task<string?> RunAsync(string git, string url, CancellationToken token)
        {
            try
            {
                var startInfo = GitCommand.CreateBase(git);
                startInfo.ArgumentList.Add("ls-remote");
                startInfo.ArgumentList.Add("--tags");
                startInfo.ArgumentList.Add("--refs");
                startInfo.ArgumentList.Add(url);

                using var process = new Process { StartInfo = startInfo };

                if (!process.Start())
                {
                    return null;
                }

                Task<string> stdout = process.StandardOutput.ReadToEndAsync();
                _ = process.StandardError.ReadToEndAsync();

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(Timeout);

                try
                {
                    await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    GitCommand.Kill(process);
                    return null;
                }

                return process.ExitCode == 0 ? await stdout.ConfigureAwait(false) : null;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
            {
                return null;
            }
        }

        /// <summary>从 <c>ls-remote</c> 输出里挑最大的版本号（按数字段逐段比较，不按字符串）。</summary>
        private static string? Pick(string? output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return null;
            }

            string? best = null;
            int[]? bestParts = null;

            foreach (string line in output.Split('\n'))
            {
                int at = line.IndexOf("refs/tags/", StringComparison.Ordinal);

                if (at < 0)
                {
                    continue;
                }

                string tag = line[(at + "refs/tags/".Length)..].Trim();
                Match match = TagPattern.Match(tag);

                if (!match.Success)
                {
                    continue;
                }

                int[] parts = match.Groups["num"].Value
                    .Split('.')
                    .Select(part => int.TryParse(part, out int value) ? value : 0)
                    .ToArray();

                if (bestParts is null || Compare(parts, bestParts) > 0)
                {
                    best = tag;
                    bestParts = parts;
                }
            }

            return best;
        }

        private static int Compare(int[] left, int[] right)
        {
            int length = Math.Max(left.Length, right.Length);

            for (int i = 0; i < length; i++)
            {
                int a = i < left.Length ? left[i] : 0;
                int b = i < right.Length ? right[i] : 0;

                if (a != b)
                {
                    return a.CompareTo(b);
                }
            }

            return 0;
        }
    }
}
