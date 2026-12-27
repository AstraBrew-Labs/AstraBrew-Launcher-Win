using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace AstraBrew_Launcher.Services;

// The standalone profile includes credentials and TT-private databases. Import it as one
// independent profile, never into shared/default-user (which contains junctions into the shared library).
internal sealed class TauriMigration(string source, TauriData data, Func<bool> standaloneRunning)
{
    internal static TauriMigration Current => new(Path.Combine(Path.GetDirectoryName(AppPaths.DefaultRoot)!,
        "com.tauritavern.client", "data"), TauriData.Current, () => TauriWindows.SingletonPid() != null);
    internal string Source { get; } = Path.GetFullPath(source);
    internal string Target => data.Data(false);
    internal sealed record Entry(string Relative, long Length, DateTime Modified);
    internal sealed record Preview(Entry[] Files, string[] Directories, bool Replace)
    {
        internal long Bytes => Files.Sum(f => f.Length);
    }

    internal Preview? Scan(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Directory.Exists(Source)) return null;
        data.CheckParents(Source);
        data.CheckParents(Target);
        data.CheckParents(data.Backups);
        if (DataDirMigration.IsSame(Source, Target) || DataDirMigration.IsNested(Source, Target) ||
            DataDirMigration.IsNested(Target, Source) || DataDirMigration.IsNested(data.Backups, Source) ||
            DataDirMigration.IsSame(Source, data.Backups)) throw new IOException(L.Get("Mg.Overlap"));
        if (!Directory.Exists(Path.Combine(Source, "default-user"))) return null;
        var files = new List<Entry>();
        var dirs = new List<string>();
        void Visit(DirectoryInfo folder)
        {
            foreach (var item in folder.EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException(L.F("Versions.TT.Conflict", item.FullName));
                string relative = Path.GetRelativePath(Source, item.FullName);
                if (item is DirectoryInfo directory)
                {
                    dirs.Add(relative);
                    Visit(directory);
                }
                else files.Add(new Entry(relative, ((FileInfo)item).Length, item.LastWriteTimeUtc));
            }
        }
        Visit(new DirectoryInfo(Source));
        if (!files.Any(f => f.Relative.StartsWith("default-user" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))) return null;
        files.Sort((a, b) => string.CompareOrdinal(a.Relative, b.Relative));
        dirs.Sort(StringComparer.Ordinal);
        return new Preview(files.ToArray(), dirs.ToArray(), Directory.Exists(Target));
    }

    internal void CheckIdle()
    {
        if (TavernLease.TauriRunning || standaloneRunning())
            throw new IOException(L.Get("Setup.S1.TT.Busy"));
    }

    private void CheckUnchanged(Preview preview, CancellationToken token)
    {
        CheckIdle();
        var now = Scan(token);
        if (now == null || now.Replace != preview.Replace || !now.Files.SequenceEqual(preview.Files) ||
            !now.Directories.SequenceEqual(preview.Directories)) throw new IOException(L.Get("Setup.S1.TT.Changed"));
    }

    // The staging directory and final directory are siblings. A failed or canceled copy
    // never touches the current profile; a failed swap restores the previous directory.
    internal string? Import(Preview preview, IProgress<int>? progress, CancellationToken token)
    {
        using var lease = TavernLease.Enter();
        CheckUnchanged(preview, token);
        if (new DriveInfo(Path.GetPathRoot(Target)!).AvailableFreeSpace < preview.Bytes + 1048576)
            throw new IOException(L.Get("Versions.TT.Space"));
        string id = Guid.NewGuid().ToString("N");
        string stage = Target + ".import-" + id;
        string? backup = preview.Replace ? Path.Combine(data.Backups, "before-import-" + id) : null;
        Directory.CreateDirectory(stage);
        try
        {
            foreach (string dir in preview.Directories)
            {
                token.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.Combine(stage, dir));
            }
            int completed = 0;
            foreach (var file in preview.Files)
            {
                token.ThrowIfCancellationRequested();
                var src = Path.Combine(Source, file.Relative);
                var dst = Path.Combine(stage, file.Relative);
                data.CheckParents(Path.GetDirectoryName(src)!);
                if (File.GetAttributes(src).HasFlag(FileAttributes.ReparsePoint)) throw new IOException(L.Get("Setup.S1.TT.Changed"));
                using (var input = File.Open(src, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var output = File.Open(dst, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    input.CopyToAsync(output, token).GetAwaiter().GetResult();
                    input.Position = output.Position = 0;
                    if (input.Length != file.Length || !SHA256.HashData(input).SequenceEqual(SHA256.HashData(output)))
                        throw new IOException(L.Get("Setup.S1.TT.Changed"));
                }
                File.SetLastWriteTimeUtc(dst, file.Modified);
                if (++completed % 16 == 0 || completed == preview.Files.Length) progress?.Report(completed);
            }
            CheckUnchanged(preview, token);
            token.ThrowIfCancellationRequested();
            if (backup != null)
            {
                Directory.CreateDirectory(data.Backups);
                Directory.Move(Target, backup);
            }
            try { Directory.Move(stage, Target); }
            catch
            {
                if (backup != null)
                {
                    try { Directory.Move(backup, Target); }
                    catch (Exception e) { throw new IOException(L.F("Setup.S1.TT.RestoreFailed", backup), e); }
                }
                throw;
            }
            return backup;
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }
}
