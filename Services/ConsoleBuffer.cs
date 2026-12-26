using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace AstraBrew_Launcher.Services;

// UI thread only. Limit unrendered entries to the same window as the service history.
internal sealed class ConsoleBuffer<T>(int capacity)
{
    private readonly Queue<T> _pending = new();
    public int Count => _pending.Count;
    public void Enqueue(T entry)
    {
        if (_pending.Count >= capacity) _pending.Dequeue();
        _pending.Enqueue(entry);
    }
    public bool TryDequeue([MaybeNullWhen(false)] out T entry) => _pending.TryDequeue(out entry);
    public void Clear() => _pending.Clear();
}
