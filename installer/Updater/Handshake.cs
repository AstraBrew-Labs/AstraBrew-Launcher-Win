namespace AstraBrewUpdater;

using System.Diagnostics;

/// <summary>工作线程 → 界面线程的进度快照。</summary>
internal sealed record ProgressState(
    double Percent,
    string Stage,
    bool Failed = false,
    string? FailureText = null,
    bool CanRetry = false)
{
    public static ProgressState Initial(string stage) => new(0, stage);
}

/// <summary>
/// 更新器与两个进程的握手：
/// · <see cref="MutexName"/> —— 告诉启动器「正在更新，别开第二份」；
/// · 就绪事件 —— 新版本窗口出来后通知更新器收工。
///
/// 事件名里带一次性 token（更新器自己生成），所以不需要写任何 token 文件，
/// 也不会出现「上次留下的旧 token 把这次放行」的问题：进程一退出，事件对象就没了。
/// </summary>
internal sealed class Handshake : IDisposable
{
    public const string MutexName = @"Local\AstraBrewLauncher.Updating";

    private const string ReadyPrefix = @"Local\AstraBrewLauncher.UpdateReady.";

    private readonly Mutex _mutex;

    private readonly bool _owned;

    private readonly EventWaitHandle _ready;

    private Handshake(Mutex mutex, bool owned, EventWaitHandle ready, string token)
    {
        _mutex = mutex;
        _owned = owned;
        _ready = ready;
        Token = token;
    }

    public string Token { get; }

    public static string ReadyEventName(string token) => ReadyPrefix + token;

    /// <summary>
    /// 抢互斥量。抢不到说明已经有一个更新器在跑（用户连点两次「安装」），
    /// 这里直接退出，避免两个进程同时换同一份文件。
    /// </summary>
    public static Handshake? TryAcquire()
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName, out bool created);

        if (!created)
        {
            mutex.Dispose();
            return null;
        }

        string token = Guid.NewGuid().ToString("N");
        Log.Info("handshake token=" + token);
        var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyEventName(token));

        return new Handshake(mutex, owned: true, ready, token);
    }

    /// <summary>等新版本把主窗口显示出来；超时返回 false（此时不回滚，只提示）。</summary>
    public bool WaitReady(ProcessHandle child, TimeSpan timeout, CancellationToken token)
    {
        DateTime deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            if (token.IsCancellationRequested)
            {
                return false;
            }

            if (_ready.WaitOne(150))
            {
                return true;
            }

            // 新进程自己先挂了：没必要再等满 90 秒
            if (child.HasExited)
            {
                return _ready.WaitOne(600);
            }
        }

        return _ready.WaitOne(0);
    }

    public void Dispose()
    {
        _ready.Dispose();

        if (_owned)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch
            {
                // 已经释放过 / 线程不对，都无所谓
            }
        }

        _mutex.Dispose();
    }
}

/// <summary>对已启动子进程的薄包装：只需要「还在不在」这一件事。</summary>
internal sealed class ProcessHandle(Process process) : IDisposable
{
    public bool HasExited
    {
        get
        {
            try
            {
                return process.HasExited;
            }
            catch
            {
                return true;
            }
        }
    }

    public void Dispose()
    {
        try
        {
            process.Dispose();
        }
        catch
        {
            // ignore
        }
    }
}
