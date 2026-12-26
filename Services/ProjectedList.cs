using System;
using System.Collections;
using System.Collections.Generic;

namespace AstraBrew_Launcher.Services;

// UI-thread view of an immutable snapshot. Counting or restoring a path must
// not allocate the detail models of an unopened category.
internal sealed class ProjectedList<T, TDetail>(IReadOnlyList<T> source, Func<T, TDetail> map)
    : IReadOnlyList<TDetail> where TDetail : class
{
    private TDetail?[]? _items;
    public int Count => source.Count;
    public TDetail this[int index] => (_items ??= new TDetail?[Count])[index] ??= map(source[index]);
    public IEnumerator<TDetail> GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return this[i];
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
