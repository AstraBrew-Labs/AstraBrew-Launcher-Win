using System;
using System.Threading;
using System.Threading.Tasks;

namespace AstraBrew_Launcher.Services;

internal sealed class StartupCoordinator : IDisposable
{
    private readonly CancellationTokenSource _shutdown = new();
    private readonly TaskCompletionSource _setup = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task Ready => _ready.Task;
    internal void CompleteSetup() => _setup.TrySetResult();

    internal async Task<bool> StartAsync()
    {
        try
        {
            var token = _shutdown.Token;
            await Task.WhenAll(_setup.Task, Task.Delay(350, token));
            token.ThrowIfCancellationRequested();
            await AppReadiness.RefreshAsync();
            token.ThrowIfCancellationRequested();
            _ready.TrySetResult();
            _ = WarmAsync(token);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (ObjectDisposedException) { return false; }
        catch (Exception ex)
        {
            RuntimeLog.Warn($"startup refresh {ex.GetType().Name}");
            _ready.TrySetResult();
            return false;
        }
    }

    private static async Task WarmAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(650, token);
            token.ThrowIfCancellationRequested();
            LibraryCache.WarmUp();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { RuntimeLog.Warn($"warmup {ex.GetType().Name}"); }
    }

    public void Dispose()
    {
        _shutdown.Cancel();
        _shutdown.Dispose();
        _setup.TrySetCanceled();
        _ready.TrySetCanceled();
    }
}
