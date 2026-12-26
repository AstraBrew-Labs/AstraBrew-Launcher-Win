namespace AstraBrew_Launcher.Services;

// Real cache + file watchers, controllable reads and no production data paths.
internal static class L
{
    public static string CurrentTag = "zh-CN";
    public static string Get(string key) => CurrentTag + ":" + key;
    public static string F(string key, params object?[] args) => Get(key) + ":" + string.Join(",", args);
}
internal static class RuntimeLog
{
    public static string FolderPath { get; set; } = null!;
    public static void Info(string message) { }
    public static void Warn(string message) => Console.WriteLine(message);
}
public record ChatArchive(int ReadNumber);
public record LibrarySnapshot(string UserRoot, string? Error = null, int Characters = 0, int Worlds = 0)
{
    public IReadOnlyList<ChatArchive> Chats { get; init; } = [];
}
internal static class TavernLibrary
{
    public static string UserDirectory() => throw new InvalidOperationException("Use a fixture path");
    public static string Prefer(string path) => path;
    private static int _reads;
    public static IReadOnlyList<ChatArchive> LoadChats(LibraryLoadContext context, CancellationToken ct) => [new(Interlocked.Increment(ref _reads))];
    public static Func<LibraryLoadContext, Task<LibrarySnapshot>> Read = c => Task.FromResult(new LibrarySnapshot(c.Root));
    public static CancellationToken ScanToken;
    public static async Task<LibrarySnapshot> LoadAsync(LibraryLoadContext context, IReadOnlyList<ChatArchive>? chats, CancellationToken ct)
    {
        ScanToken = ct;
        // 故意忽略取消，模拟不支持中断的磁盘操作，检查晚到的结果也被拒绝。
        return (await Read(context)) with { Chats = chats ?? LoadChats(context, ct) };
    }
}
internal static class LibraryIndex
{
    public static int Writes;
    public static void SaveCharacters(string root, int count, LibraryLoadContext context) =>
        LibraryCache.Commit(context, () => Writes++);
    public static void SaveWorlds(string root, int count, LibraryLoadContext context) =>
        LibraryCache.Commit(context, () => Writes++);
}
