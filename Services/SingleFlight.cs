using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace AstraBrew_Launcher.Services;

// One active context per cache. Replacing the entry revokes publication rights
// without cancelling a task still awaited by a different consumer.
internal sealed class SingleFlight<TKey, TValue>(TimeSpan lifetime) where TKey : notnull
{
    private readonly object _gate = new();
    private TKey? _key;
    private Task<TValue>? _current;
    private long _completed;
    private bool _cacheable;

    public Task<TValue> GetAsync(TKey key, bool force, Func<Task<TValue>> load,
        out bool reused, Func<TValue, bool>? cacheable = null)
    {
        lock (_gate)
        {
            reused = _current != null && key.Equals(_key) && (!_current.IsCompleted ||
                (!force && _cacheable && _current.IsCompletedSuccessfully && Stopwatch.GetElapsedTime(_completed) < lifetime));
            if (reused) return _current!;
            var source = new TaskCompletionSource<TValue>(TaskCreationOptions.RunContinuationsAsynchronously);
            _key = key;
            _current = source.Task;
            _ = Task.Run(async () =>
            {
                try
                {
                    TValue value = await load().ConfigureAwait(false);
                    lock (_gate)
                    {
                        if (_current == source.Task)
                        {
                            // 失败结果仍属于本轮请求，等待它的界面需要结束加载；下次请求不复用。
                            _cacheable = cacheable?.Invoke(value) != false;
                            _completed = Stopwatch.GetTimestamp();
                        }
                        source.TrySetResult(value);
                    }
                }
                catch (OperationCanceledException ex) { source.TrySetCanceled(ex.CancellationToken); }
                catch (Exception ex) { source.TrySetException(ex); }
            });
            return source.Task;
        }
    }

    public bool IsCurrent(Task<TValue> task) { lock (_gate) return _current == task; }
    public void Invalidate() { lock (_gate) _current = null; }
}
