using System;

namespace AstraBrew_Launcher.Services
{
    /// <summary>控制台一行日志的级别；决定等宽行里那个标签与颜色。</summary>
    public enum TavernLogKind
    {
        System,
        Info,
        Success,
        Warning,
        Error,
        Output,
    }

    /// <summary>
    /// 控制台里的一行。
    ///
    /// <para>
    /// 启动器自己写的日志**不存成品文字**，只存资源键与实参（<see cref="Key"/> / <see cref="Args"/>），
    /// 显示时按当前界面语言现取。理由：日志是「记录」不是「快照」——同一份日志在切到英文后
    /// 应该整屏跟着变，而不是上面几行中文、下面几行英文。
    /// </para>
    /// <para>
    /// 酒馆进程自己的 stdout 没有键可存（那是 Node 打印的），走 <see cref="Text"/> 原样显示。
    /// </para>
    /// </summary>
    public sealed record TavernLogEntry(DateTime Time, TavernLogKind Kind, string Text)
    {
        /// <summary>资源键；为空表示这行是外部输出，<see cref="Text"/> 就是最终文字。</summary>
        public string? Key { get; init; }

        /// <summary>与 <see cref="Key"/> 配套的占位符实参。</summary>
        public object?[]? Args { get; init; }

        /// <summary>界面上该显示的文字：有键就按当前语言取，没有就原样。</summary>
        public string Display => Key is { Length: > 0 } key
            ? Args is { Length: > 0 } args ? L.F(key, args) : L.Get(key)
            : Text;
    }
}
