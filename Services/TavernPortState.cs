using System.Collections.Generic;

namespace AstraBrew_Launcher.Services;

/// <summary>配置页的端口策略。停止后快照仍可能保留上一次监听的端口。</summary>
internal readonly record struct TavernPortState(TavernRunState State, int Port)
{
    internal bool Locked => State is TavernRunState.Starting or TavernRunState.Running or TavernRunState.Stopping;

    // 整份配置替换不能绕过端口锁，也不能误把 browserLaunch.port 当成监听端口。
    internal bool AllowsReplacement(string? current, string replacement)
    {
        if (!Locked) return true;
        string? before = current is null ? Port.ToString() : YamlConfig.ReadScalars(current).GetValueOrDefault("port");
        return before == YamlConfig.ReadScalars(replacement).GetValueOrDefault("port");
    }

    // 启停过程中端口可能尚未绑定或尚未释放，不与酒馆抢绑。运行时只豁免实际监听的端口。
    internal bool ShouldProbe(int configuredPort) => State switch
    {
        TavernRunState.Starting or TavernRunState.Stopping => false,
        TavernRunState.Running => Port != configuredPort,
        _ => true,
    };
}
