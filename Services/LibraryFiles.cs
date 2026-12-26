using System;
using System.Collections.Generic;
using System.IO;

namespace AstraBrew_Launcher.Services;

internal static class LibraryFiles
{
    // 扫描、监听、打开目录和导入共用同一路径；即使目录尚不存在也不回退到其他预设目录。
    internal const string PresetFolder = "OpenAI Settings";
    internal static string PresetDirectory(string userRoot) => Path.Combine(userRoot, PresetFolder);
    internal static IEnumerable<string> Presets(string userRoot) => SafeFiles(PresetDirectory(userRoot), "*.json");

    /// <summary>只枚举文件，目录不存在或没权限都返回空——页面按「没有资源」显示。</summary>
    internal static IEnumerable<string> SafeFiles(string folder, params string[] patterns)
    {
        foreach (string pattern in patterns)
        {
            string[] files;

            try
            {
                files = Directory.GetFiles(folder, pattern, SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string file in files)
            {
                yield return file;
            }
        }
    }
}
