using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace AstraBrew_Launcher.Services;

// Keep the on-disk shape of existing complete.json snapshots.
internal sealed record LibrarySnapshotInfo(DateTimeOffset at, long bytes, int count);
[JsonSerializable(typeof(LibrarySnapshotInfo))]
internal partial class SharedDataJson : JsonSerializerContext { }

// Only these resource folders are shared. Neither engine owns the other engine's profile.
internal sealed class SharedTavernData(string root)
{
    internal static SharedTavernData Current => new(ShellFile.ToShellPath(AppPaths.RoamingRoot));
    internal string Resources => Path.Combine(root, "data", "shared");
    internal string SillyProfile => Path.Combine(root, "data", "sillytavern");
    internal string TauriProfile => Path.Combine(root, "data", "tauritavern", "shared");
    internal string Profile(TavernInstance instance, DataLocationMode mode) => instance.IsTauri
        ? (mode == DataLocationMode.Global ? TauriProfile : TauriIsolated)
        : (mode == DataLocationMode.Global ? SillyProfile : Path.Combine(instance.Path, "data"));
    internal string TauriIsolated => Path.Combine(root, "data", "tauritavern", "isolated");
    internal string Library(TavernInstance instance, DataLocationMode mode) =>
        mode == DataLocationMode.Global ? Resources : Profile(instance, mode);

    private string Backups => Path.Combine(root, "backups", "shared");
    private string LegacyBackup => Path.Combine(root, "backups", "tauritavern", "initial");
    internal string InitialBackup => HasSnapshot(LegacyBackup) ? LegacyBackup : Path.Combine(Backups, "initial");
    internal bool BackedUp => HasSnapshot(InitialBackup);

    private static readonly string[] Leaves = ["characters", "chats", "groups", "group chats", "worlds",
        "OpenAI Settings", "KoboldAI Settings", "NovelAI Settings", "TextGen Settings", "themes", "backgrounds",
        "QuickReplies", "instruct", "context", "sysprompt", "reasoning", "extensions", "assets", @"user\images", @"user\files", @"user\workflows"];
    private static string User(string profile) => Path.Combine(profile, "default-user");
    private static bool Same(string? left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    private static IOException Conflict(string path) => new(L.F("Versions.TT.Conflict", path));
    internal void CheckParents(string path)
    {
        for (var dir = new DirectoryInfo(path); dir != null && !Same(dir.FullName, root); dir = dir.Parent)
            if (dir.LinkTarget != null || File.Exists(dir.FullName) || (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint)))
                throw Conflict(dir.FullName);
    }

    private bool HasSnapshot(string directory)
    {
        try
        {
            CheckParents(directory);
            string marker = Path.Combine(directory, "complete.json");
            return File.Exists(marker) && new FileInfo(marker).LinkTarget == null &&
                JsonSerializer.Deserialize(File.ReadAllText(marker), SharedDataJson.Default.LibrarySnapshotInfo) is { at.Year: >= 2020, bytes: >= 0, count: >= 0 };
        }
        catch (Exception) { return false; }
    }

    // A pre-upgrade TT junction may point to the ST leaf, but never to an arbitrary path.
    private string? Inspect(string path, string target, string? legacy = null)
    {
        CheckParents(Path.GetDirectoryName(path)!);
        var dir = new DirectoryInfo(path);
        if (dir.LinkTarget is string actual)
        {
            if ((!Same(actual, target) && (legacy == null || !Same(actual, legacy))) || !Directory.Exists(actual)) throw Conflict(path);
            return actual;
        }
        if (File.Exists(path) || (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))) throw Conflict(path);
        return null;
    }

    internal bool Attached(TavernEngine engine)
    {
        string user = User(engine == TavernEngine.TauriTavern ? TauriProfile : SillyProfile);
        try
        {
            foreach (string name in Leaves)
            {
                string target = Path.Combine(User(Resources), name);
                CheckParents(target);
                if (Inspect(Path.Combine(user, name), target) == null) return false;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    // Preview may precede the one-time conversion. Never send private files (including
    // settings.json and secrets.json) to the common library during a GUI import.
    internal string SillyImportPath(string relative, bool preview)
    {
        if (Path.IsPathRooted(relative) || relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains(".."))
            throw Conflict(relative);
        string destination = Path.Combine(SillyProfile, relative);
        foreach (var name in Leaves)
        {
            string prefix = Path.Combine("default-user", name);
            if (!relative.StartsWith(prefix + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) prefix = name;
            if (!relative.StartsWith(prefix + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
            string suffix = relative[(prefix.Length + 1)..];
            string folder = Path.Combine(User(Resources), name);
            if (preview)
            {
                string st = Path.Combine(User(SillyProfile), name);
                string flat = Path.Combine(SillyProfile, name);
                CheckParents(folder);
                CheckParents(flat);
                if (Inspect(st, folder) == null && Populated(st)) folder = st;
                else if (!Populated(folder) && Populated(flat)) folder = flat;
            }
            destination = Path.Combine(folder, suffix);
            break;
        }
        CheckParents(relative.EndsWith(Path.DirectorySeparatorChar) ? destination : Path.GetDirectoryName(destination)!);
        if (!relative.EndsWith(Path.DirectorySeparatorChar) && new FileInfo(destination).LinkTarget != null) throw Conflict(destination);
        return destination;
    }

    private sealed record Leaf(string Target, string? Source);
    private sealed record Link(string Path, string Target);
    private static bool Populated(string path) => Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any();

    // Caller holds TavernLease. Plan the entire conversion before changing a single directory.
    internal void Prepare(TavernEngine engine, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool tauri = engine == TavernEngine.TauriTavern;
        bool attachSilly = !tauri || Directory.Exists(User(SillyProfile));
        var leaves = new List<Leaf>();
        var old = new List<Link>();
        var pending = new List<Link>();
        foreach (string name in Leaves)
        {
            string target = Path.Combine(User(Resources), name);
            string st = Path.Combine(User(SillyProfile), name);
            string tt = Path.Combine(User(TauriProfile), name);
            CheckParents(target);
            string? stLink = Inspect(st, target);
            string? ttLink = Inspect(tt, target, st);
            if (Same(ttLink, st)) old.Add(new(tt, st));
            if (attachSilly && stLink == null) pending.Add(new(st, target));
            if ((tauri || ttLink != null) && !Same(ttLink, target)) pending.Add(new(tt, target));

            // Never merge competing libraries or follow a link to discover a migration source.
            string? source = null;
            if (stLink == null && Populated(st)) source = st;
            if (ttLink == null && Populated(tt))
            {
                if (!tauri || source != null || Directory.Exists(target)) throw Conflict(tt);
                source = tt;
            }
            string flat = Path.Combine(SillyProfile, name);
            CheckParents(flat);
            if (Populated(flat))
            {
                if (source != null || stLink != null) throw Conflict(flat);
                source = flat;
            }
            if (source != null && Populated(target)) throw Conflict(target);
            leaves.Add(new(target, source));
        }

        // ST-only upgrades must not silently count as consent to first use by TT.
        if (tauri && !BackedUp) Backup(InitialBackup, leaves, token);
        else if (leaves.Any(l => l.Source != null) && !HasSnapshot(Path.Combine(Backups, "initial")))
            Backup(Path.Combine(Backups, "before-upgrade"), leaves, token);
        token.ThrowIfCancellationRequested();
        var undo = new Stack<Action>();
        try
        {
            foreach (var link in old)
            {
                Remove(link);
                undo.Push(() => Create(link));
            }
            foreach (var leaf in leaves)
            {
                token.ThrowIfCancellationRequested();
                if (leaf.Source == null) { Directory.CreateDirectory(leaf.Target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(leaf.Target)!);
                if (Directory.Exists(leaf.Target)) Directory.Delete(leaf.Target, false); // empty only
                Directory.Move(leaf.Source, leaf.Target);
                undo.Push(() => Directory.Move(leaf.Target, leaf.Source));
            }
            Attach(pending, token);
        }
        catch
        {
            foreach (var reverse in undo) reverse();
            throw;
        }
    }

    private static void Remove(Link link)
    {
        if (!Same(new DirectoryInfo(link.Path).LinkTarget, link.Target)) throw Conflict(link.Path);
        Directory.Delete(link.Path, false);
    }

    private void Create(Link link)
    {
        CheckParents(link.Target);
        CheckParents(link.Path);
        if (!Directory.Exists(link.Target) || Populated(link.Path)) throw Conflict(link.Path);
        Directory.CreateDirectory(link.Path);
        try { Junction.Set(link.Path, link.Target); }
        catch (Exception e) when (e is Win32Exception or NotSupportedException)
        {
            Directory.Delete(link.Path, false);
            throw new IOException(L.F("Versions.TT.Conflict", link.Path), e);
        }
    }

    private void Attach(IEnumerable<Link> links, CancellationToken token)
    {
        var created = new Stack<Link>();
        try
        {
            foreach (var link in links)
            {
                token.ThrowIfCancellationRequested();
                Create(link);
                created.Push(link);
                if (Inspect(link.Path, link.Target) == null) throw Conflict(link.Path);
            }
        }
        catch
        {
            foreach (var link in created) Remove(link);
            throw;
        }
    }

    // Preserve precisely the original topology, including pre-upgrade TT -> ST links.
    internal Action<SharedTavernData> DetachForMove()
    {
        var links = new List<Link>();
        foreach (string name in Leaves)
        {
            string target = Path.Combine(User(Resources), name);
            string st = Path.Combine(User(SillyProfile), name);
            string tt = Path.Combine(User(TauriProfile), name);
            CheckParents(target);
            string? stLink = Inspect(st, target);
            if (stLink != null) links.Add(new(st, stLink));
            if (Inspect(tt, target, stLink == null ? st : null) is string t) links.Add(new(tt, t));
        }
        var detached = new List<Link>();
        try { foreach (var link in links) { Remove(link); detached.Add(link); } }
        catch { Attach(detached, default); throw; }
        return dest => dest.Attach(links.Select(l => new Link(dest.Rebase(Path.GetRelativePath(root, l.Path)),
            dest.Rebase(Path.GetRelativePath(root, l.Target)))), default);
    }
    private string Rebase(string relative) => Path.Combine(root, relative);

    private static IEnumerable<FileInfo> Files(DirectoryInfo folder)
    {
        foreach (var entry in folder.EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw Conflict(entry.FullName);
            if (entry is FileInfo file) yield return file;
            else foreach (var nested in Files((DirectoryInfo)entry)) yield return nested;
        }
    }

    private void Backup(string destination, List<Leaf> leaves, CancellationToken token)
    {
        CheckParents(destination);
        if (HasSnapshot(destination)) return;
        var files = new List<(FileInfo File, string Relative)>();
        foreach (var leaf in leaves)
        {
            string folder = leaf.Source ?? leaf.Target;
            if (!Directory.Exists(folder)) continue;
            foreach (var f in Files(new DirectoryInfo(folder)))
            {
                token.ThrowIfCancellationRequested();
                files.Add((f, Path.Combine(Path.GetRelativePath(Resources, leaf.Target), Path.GetRelativePath(folder, f.FullName))));
            }
        }
        long total = files.Sum(f => f.File.Length);
        if (new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace < total + 1048576) throw new IOException(L.Get("Versions.TT.Space"));
        var stage = Path.Combine(Backups, "partial-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            foreach (var (f, relative) in files)
            {
                token.ThrowIfCancellationRequested();
                string to = Path.Combine(stage, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                using var source = f.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
                using var copy = new FileStream(to, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                source.CopyToAsync(copy, token).GetAwaiter().GetResult();
                source.Position = copy.Position = 0;
                if (!SHA256.HashData(source).SequenceEqual(SHA256.HashData(copy))) throw Conflict(to);
            }
            token.ThrowIfCancellationRequested();
            File.WriteAllText(Path.Combine(stage, "complete.json"), JsonSerializer.Serialize(new LibrarySnapshotInfo(DateTimeOffset.UtcNow, total, files.Count), SharedDataJson.Default.LibrarySnapshotInfo));
            Directory.Move(stage, destination);
        }
        catch
        {
            // Only files we just copied; never recurse into an unexpected link.
            foreach (var file in Files(new DirectoryInfo(stage))) file.Delete();
            throw;
        }
    }

}

internal static class Junction
{
    // IO_REPARSE_TAG_MOUNT_POINT, FSCTL_SET_REPARSE_POINT. No shell or administrator privileges.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, int length, IntPtr output, int capacity, out int returned, IntPtr overlapped);
    internal static void Set(string link, string target)
    {
        if (!Path.IsPathFullyQualified(target) || target.StartsWith(@"\\", StringComparison.Ordinal)) throw new NotSupportedException(target);
        byte[] substitute = Encoding.Unicode.GetBytes(@"\??\" + target);
        byte[] display = Encoding.Unicode.GetBytes(target);
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(0xA0000003u);
        writer.Write(checked((ushort)(12 + substitute.Length + display.Length)));
        writer.Write((ushort)0); writer.Write((ushort)0); writer.Write((ushort)substitute.Length);
        writer.Write((ushort)(substitute.Length + 2)); writer.Write((ushort)display.Length);
        writer.Write(substitute); writer.Write((ushort)0); writer.Write(display); writer.Write((ushort)0);
        using var handle = CreateFileW(link, 0x40000000, 0, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        if (handle.IsInvalid || !DeviceIoControl(handle, 0x900A4, buffer.ToArray(), (int)buffer.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }
}
