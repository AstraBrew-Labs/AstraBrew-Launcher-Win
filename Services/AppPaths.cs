using System;
using System.IO;
using Microsoft.Win32;

namespace AstraBrew_Launcher.Services
{
    /// <summary>
    /// 面向用户的路径取值点。
    ///
    /// 界面、ToolTip、反馈条、控制台日志、剪贴板里出现的路径一律是展开后的真实路径
    /// （<c>C:/Users/…/AppData/Roaming/AstraBrew Launcher\…</c>），不出现
    /// <c>%AppData%</c> / <c>%Temp%</c> 这类变量名——用户没法把变量粘进资源管理器。
    ///
    /// 变量形式只保留在存储值（配置文件里记的默认目录）与注释 / 文档示意中，
    /// 这类值读出后必须先经 <see cref="Expand"/> 再交给界面。
    ///
    /// <c>RoamingRoot</c> 是**整个启动器的默认数据根目录**（设置、内置环境、内置酒馆实例、data、logs 都在其下），
    /// 路径由注册表 <c>HKCU\Software\AstraBrew Launcher\DataDir</c> 统一管理；
    /// 没配或值无效时回落到出厂默认 <c>%AppData%\AstraBrew Launcher</c>。
    /// 所有派生路径（settings.toml、bin、logs、data、sillytavern、pm2、staging…）都跟着它走。
    /// </summary>
    public static class AppPaths
    {
        /// <summary>保存默认数据根目录的注册表键（HKCU）。</summary>
        public const string RegistryKeyPath = @"Software\AstraBrew Launcher";

        /// <summary>保存默认数据根目录的注册表值名。</summary>
        public const string RegistryValueName = "DataDir";

        /// <summary>出厂默认根目录：<c>%AppData%\AstraBrew Launcher</c>。</summary>
        public static string DefaultRoot =>
            Path.TrimEndingDirectorySeparator(Combine(Environment.SpecialFolder.ApplicationData, "AstraBrew Launcher"));

        private static string? _roamingRoot;

        /// <summary>
        /// 当前生效的根目录（注册表值优先，否则默认目录）。
        /// 改动后由新进程重新读取：迁移完成会重启启动器，旧进程不再继续使用旧路径。
        /// </summary>
        public static string RoamingRoot
        {
            get
            {
                string? cached = _roamingRoot;
                if (cached is { Length: > 0 })
                {
                    return cached;
                }

                _roamingRoot = LoadRoot();
                return _roamingRoot;
            }
        }

        /// <summary>当前用的是不是自定义目录。</summary>
        public static bool IsCustomRoot =>
            !string.Equals(NormalizePath(RoamingRoot), NormalizePath(DefaultRoot), StringComparison.OrdinalIgnoreCase);

        /// <summary>清掉内存缓存，下次读取重新查注册表。</summary>
        public static string ReloadRoot()
        {
            _roamingRoot = null;
            return RoamingRoot;
        }

        /// <summary>从注册表读出根目录；没配 / 值无效时回落到默认目录。</summary>
        private static string LoadRoot()
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath);
                if (key?.GetValue(RegistryValueName) is string stored && !string.IsNullOrWhiteSpace(stored))
                {
                    string expanded = Expand(stored.Trim());
                    if (Path.IsPathFullyQualified(expanded))
                    {
                        return NormalizePath(expanded);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // 注册表读不了就按默认目录继续，不能因为一个偏好值让整个启动器起不来
            }

            return DefaultRoot;
        }

        /// <summary>
        /// 写入新的根目录并立刻更新内存缓存。只写 <see cref="RegistryKeyPath"/> 下的一个值，其它设置不动。
        /// </summary>
        public static void WriteRoot(string path)
        {
            string normalized = NormalizePath(path);

            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryKeyPath, writable: true);
            key.SetValue(RegistryValueName, normalized, RegistryValueKind.String);

            _roamingRoot = normalized;
        }

        /// <summary>去掉末尾分隔符并展开成绝对路径（根目录如 <c>D:/</c> 保留反斜杠）。</summary>
        public static string NormalizePath(string path) =>
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim().Trim('"')));

        /// <summary>本地程序目录：<c>%LocalAppData%\AstraBrew Launcher</c>。</summary>
        public static string LocalRoot { get; } =
            Combine(Environment.SpecialFolder.LocalApplicationData, "AstraBrew Launcher");

        /// <summary>临时目录：<c>%Temp%\astrabrew-launcher</c>。</summary>
        public static string TempRoot { get; } =
            Path.Combine(Path.GetTempPath(), "astrabrew-launcher");

        /// <summary>
        /// 可重建的缓存目录：<c>%Temp%\astrabrew-launcher\caches</c>。
        ///
        /// 放发布列表这类「删了只会多请求一次」的数据，属于中间产物而不是用户资产：
        /// 和临时下载放在一起，被磁盘清理或重启清掉也只是下次重新请求一次，
        /// 不让它在 AppData 里占着用户的备份与同步体积。
        /// </summary>
        public static string CacheRoot { get; } = Path.Combine(TempRoot, "caches");

        /// <summary>把 <c>%APPDATA%</c> 之类的变量换成实际目录，供显示与文件操作使用。</summary>
        public static string Expand(string path) => Environment.ExpandEnvironmentVariables(path);

        private static string Combine(Environment.SpecialFolder folder, string child)
        {
            string root = Environment.GetFolderPath(folder);
            return root.Length > 0 ? Path.Combine(root, child) : AppContext.BaseDirectory;
        }
    }
}
