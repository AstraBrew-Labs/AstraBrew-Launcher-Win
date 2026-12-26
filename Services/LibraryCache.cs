using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AstraBrew_Launcher.Services;

// Identity (not just the path) is the generation: A -> B -> A must reject the first A.
internal sealed class LibraryLoadContext(string root, string language)
{
    internal string Root { get; } = root;
    internal string Language { get; } = language;
    internal bool SaveCharacters, SaveWorlds;
    internal bool Matches(string path) => Language == L.CurrentTag && StringComparer.OrdinalIgnoreCase.Equals(path, Root);
}

public static class LibraryCache
{
    private static readonly object Gate = new();
    private static LibraryLoadContext? _current;
    private static Task<LibrarySnapshot>? _request;
    private static CancellationTokenSource? _scan;
    private static LibrarySnapshot? _staticData;
    // 静态目录变化不意味着聊天变了。只保留同一根、同一语言的一份聊天列表，
    // 时间戳只在真正读过聊天后更新，连续编辑角色卡不会延长一分钟的窗口。
    private sealed record ChatRead(LibraryLoadContext Context, IReadOnlyList<ChatArchive> Items, long At);
    private static ChatRead? _chats;
    internal static bool ChatsFresh(long readAt, long now) => now - readAt < 60_000;

    internal static bool OnFilesChanged(LibraryWatcher source)
    {
        lock (Gate)
        {
            if (!ReferenceEquals(source, LibraryWatcher.Current) ||
                (_current != null && !StringComparer.OrdinalIgnoreCase.Equals(source.Root, _current.Root))) return false;
            if (source.NeedsRebind) _chats = null;
            ResetRequest();
            return true;
        }
    }

    public static bool TryGet(string root, out LibrarySnapshot snapshot)
    {
        lock (Gate)
        {
            if (_current?.Matches(root) == true && _request is { IsCompletedSuccessfully: true } task && task.Result.Error == null)
            {
                snapshot = task.Result;
                return true;
            }
            snapshot = default!;
            return false;
        }
    }

    internal static bool Current(Task<LibrarySnapshot> request)
    {
        lock (Gate) return _request == request && _current?.Language == L.CurrentTag;
    }

    public static Task<LibrarySnapshot> EnsureLoadedAsync(string root)
    {
        lock (Gate)
        {
            if (_current?.Matches(root) == true && _request is { } existing &&
                (!existing.IsCompleted || existing.IsCompletedSuccessfully && existing.Result.Error == null))
                return existing;

            var context = new LibraryLoadContext(root, L.CurrentTag);
            var reuse = _current?.Matches(root) == true ? _staticData : null;
            if (_chats is { } read && (!read.Context.Matches(root) || !ChatsFresh(read.At, Environment.TickCount64)))
                _chats = null;
            var chats = _chats?.Items;
            ResetRequest();
            _current = context;
            var scan = _scan = new CancellationTokenSource();
            return _request = Task.Run(async () =>
            {
                try { return await LoadAsync(context, reuse, chats, scan.Token).ConfigureAwait(false); }
                finally
                {
                    lock (Gate) { if (_scan == scan) _scan = null; }
                    scan.Dispose();
                }
            });
        }
    }

    public static void Invalidate()
    {
        lock (Gate)
        {
            _chats = null;
            ResetRequest();
        }
    }

    private static void ResetRequest()
    {
        // 只有服务代次失效才中断物理扫描。离开页面仅取消该页自己的 WaitAsync。
        var obsolete = _scan;
        _scan = null;
        _current = null;
        _request = null;
        obsolete?.Cancel();
        _staticData = null;
    }

    internal static void RefreshChats(bool onlyIfStale = false)
    {
        lock (Gate)
        {
            if (onlyIfStale && (_chats == null || ChatsFresh(_chats.At, Environment.TickCount64))) return;
            _chats = null;
            if (_request == null) return;
            // 启停可能恰好撞上正在进行的静态重扫，旧任务不能把复用的聊天写回来。
            if (_request.IsCompletedSuccessfully && _request.Result.Error == null)
            {
                _staticData = _request.Result;
                _request = null;
            }
            else ResetRequest();
        }
    }

    internal static void Commit(LibraryLoadContext context, Action action)
    {
        lock (Gate)
        {
            if (ReferenceEquals(_current, context) && context.Language == L.CurrentTag) action();
        }
    }

    public static void WarmUp() => _ = WarmAsync(TavernLibrary.UserDirectory());

    private static async Task WarmAsync(string root)
    {
        try { await EnsureLoadedAsync(root).ConfigureAwait(false); }
        catch (OperationCanceledException) { /* 已切换目录或代次 */ }
        catch (Exception ex) { RuntimeLog.Warn($"library.warm {ex.GetType().Name}"); }
    }

    private static async Task<LibrarySnapshot> LoadAsync(LibraryLoadContext context,
        LibrarySnapshot? reuse, IReadOnlyList<ChatArchive>? chats, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Commit(context, () => LibraryWatcher.EnsureStarted(context.Root));
        var snapshot = reuse == null ? await TavernLibrary.LoadAsync(context, chats, ct).ConfigureAwait(false)
            : reuse with { Chats = TavernLibrary.LoadChats(context, ct) };
        if (!ct.IsCancellationRequested && snapshot.Error == null)
        {
            if (context.SaveCharacters) LibraryIndex.SaveCharacters(context.Root, snapshot.Characters, context);
            if (context.SaveWorlds) LibraryIndex.SaveWorlds(context.Root, snapshot.Worlds, context);
            if (chats == null)
                Commit(context, () => _chats = new ChatRead(context, snapshot.Chats, Environment.TickCount64));
        }
        return snapshot;
    }
}
