using System;
using System.IO;

namespace AstraBrew_Launcher.Services
{
    /// <summary>
    /// 数据子目录（角色卡、预设、世界书、酒馆配置、实例清单、扫描统计、专属 gitconfig）的落点。
    ///
    /// 它固定是根目录下的 <c>data</c>：用户的默认数据根目录由 <see cref="AppPaths.RoamingRoot"/>
    /// （注册表 <c>HKCU\Software\AstraBrew Launcher\DataDir</c>）统一管理，
    /// 所以这里不再自己读注册表，只负责从根目录派生。
    /// </summary>
    public static class DataPaths
    {
        /// <summary>数据子目录：<c>&lt;根目录&gt;\data</c>。</summary>
        public static string Root => Path.Combine(AppPaths.RoamingRoot, "data");

        /// <summary>出厂默认的数据子目录：<c>%AppData%\AstraBrew Launcher\data</c>。</summary>
        public static string DefaultRoot => Path.Combine(AppPaths.DefaultRoot, "data");

        /// <summary>当前是否在用自定义根目录。</summary>
        public static bool IsCustom => AppPaths.IsCustomRoot;

        /// <summary>去掉末尾分隔符并展开成绝对路径。</summary>
        public static string Normalize(string path) => AppPaths.NormalizePath(path);
    }
}
