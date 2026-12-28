using System;
using System.IO;
using System.Linq;

namespace AstraBrew_Launcher.Services;

internal enum ExtensionAction { Configure, Copy, Move, Share }

internal sealed record ExtensionSide(TavernInstance Instance, DataLocationMode Mode, string Settings, string? Path, string Version, bool Enabled);
internal sealed record ExtensionPair(string Folder, ExtensionSide Source, ExtensionSide Target)
{
    internal bool Shared => Target.Path != null && PathMatch.IsSame(Source.Path!, Target.Path);
    internal bool BothGlobal => Source.Mode == DataLocationMode.Global && Target.Mode == DataLocationMode.Global;
    internal bool CanShare => BothGlobal && Target.Path == null;
    internal ExtensionSide Silly => Source.Instance.IsTauri ? Target : Source;
    internal ExtensionSide Tauri => Source.Instance.IsTauri ? Source : Target;
}

public static partial class TavernExtensions
{
    internal static bool IsShared(TavernExtension item) => item.Scope == ExtensionScope.User &&
        LauncherSettings.DataLocation == DataLocationMode.Global &&
        PathMatch.IsSame(Path.GetDirectoryName(item.Path)!, UserScopeRoot());

    // Inspect just this folder in both engines. Do not change the launcher's selection, or assume
    // that two copies with the same name are interchangeable, even if their versions match.
    internal static ExtensionPair InspectPair(TavernInstance source, TavernInstance target, TavernExtension item)
    {
        if (!item.IsThirdParty || item.Broken || source.IsTauri == target.IsTauri ||
            !source.IsInstalled || !target.IsInstalled || !Directory.Exists(source.Path) || !Directory.Exists(target.Path) ||
            item.Folder.Length == 0 || Sanitize(item.Folder) != item.Folder || item.Folder == "..") throw Changed();

        var from = InspectSide(source, item.Folder, ExtensionSettings.Read(source));
        var to = InspectSide(target, item.Folder, ExtensionSettings.Read(target));
        if (from.Path == null || !PathMatch.IsSame(item.Path, from.Path) || from.Mode != ModeOf(source) || to.Mode != ModeOf(target) ||
            PathMatch.IsSame(from.Settings, to.Settings)) throw Changed();
        return new(item.Folder, from, to);
    }

    private static IOException Changed() => new(L.Get("Ext.Bridge.Changed"));
    private static IOException Conflict(string path) => new(L.F("Ext.Move.Conflict", path));

    private static ExtensionSide InspectSide(TavernInstance instance, string folder, ExtensionSettings settings)
    {
        string? found = null;
        string version = "";
        foreach (var (root, scope, _) in Roots(instance))
        {
            string path = Path.Combine(root, folder);
            SharedTavernData.Current.CheckParents(path);
            if (!Directory.Exists(path)) continue;
            // Windows resolves paths without regard to case, but the web UI compares IDs exactly.
            path = Directory.EnumerateDirectories(root).Single(p => PathMatch.IsSame(p, path));
            string manifest = Path.Combine(path, "manifest.json");
            if (scope == ExtensionScope.System && !File.Exists(manifest)) continue;
            if (found != null || scope == ExtensionScope.System || new FileInfo(manifest).LinkTarget != null)
                throw Conflict(path);
            var info = ReadManifest(path, File.Exists(manifest));
            if (info.Failed) throw Conflict(path);
            found = path;
            version = info.Version;
        }
        return new(instance, ModeOf(instance), SettingsPath(instance), found, version,
            found != null && !IsDisabled(settings.Names, instance, Path.GetFileName(found)));
    }

    // TT's global extension folder belongs to its selected profile, even in isolated mode.
    // An isolated ST destination, on the other hand, must stay out of the installation tree.
    internal static string TransferDestination(ExtensionPair pair, ExtensionAction action)
    {
        var target = pair.Target.Instance;
        bool globalToTauri = target.IsTauri && PathMatch.IsSame(
            Path.GetDirectoryName(pair.Source.Path!)!, ThirdPartyRoot(pair.Source.Instance));
        bool user = action == ExtensionAction.Share ||
            (pair.Target.Mode == DataLocationMode.CurrentInstance && !globalToTauri);
        return Path.Combine(user ? UserScopeRoot(target) : ThirdPartyRoot(target), pair.Folder);
    }

    internal static void ApplyPair(ExtensionPair pair, ExtensionAction action, bool sillyEnabled, bool tauriEnabled)
    {
        using var lease = TavernLease.Enter();
        if (TavernRuntime.State.IsBusy || TavernRuntime.IsRunning || Pm2Service.HasActiveTavern() || TavernLease.TauriRunning)
            throw new IOException(L.Get("Ext.Bridge.Busy"));
        TavernLease.CheckIdle();
        var source = pair.Source.Instance;
        var target = pair.Target.Instance;
        if (source != TavernInstances.Current || !TavernInstances.All.Contains(target) ||
            !source.IsInstalled || !target.IsInstalled || pair.Source.Mode != ModeOf(source) || pair.Target.Mode != ModeOf(target) ||
            !Directory.Exists(source.Path) || !Directory.Exists(target.Path)) throw Changed();

        var from = ExtensionSettings.Read(source);
        var to = ExtensionSettings.Read(target);
        if (InspectSide(source, pair.Folder, from) != pair.Source || InspectSide(target, pair.Folder, to) != pair.Target)
            throw Changed();
        bool sourceOn = source.IsTauri ? tauriEnabled : sillyEnabled;
        bool targetOn = target.IsTauri ? tauriEnabled : sillyEnabled;
        if (action == ExtensionAction.Configure && pair.Target.Path == null && targetOn) action = ExtensionAction.Copy;
        if (action != ExtensionAction.Configure && pair.Target.Path != null) throw Conflict(pair.Target.Path);
        if (action == ExtensionAction.Move && sourceOn) throw Changed();
        if (action == ExtensionAction.Share)
        {
            var library = SharedTavernData.Current;
            if (!pair.CanShare || !library.Attached(source.Engine) || !library.Attached(target.Engine))
                throw new IOException(L.Get("Ext.Bridge.Prepare"));
        }

        // Only edit profiles in which the extension will exist. In particular moving files
        // must not create a partial settings.json in an uninitialized profile.
        if (action != ExtensionAction.Move) from.Set(pair.Folder, sourceOn);
        if (action != ExtensionAction.Configure || pair.Target.Path != null)
            to.Set(Path.GetFileName(pair.Target.Path) ?? pair.Folder, targetOn);

        string original = pair.Source.Path!;
        string destination = TransferDestination(pair, action);
        string root = Path.GetDirectoryName(destination)!;
        string? stage = null;
        try
        {
            if (action != ExtensionAction.Configure)
            {
                if (PathMatch.IsUnder(destination, original) || PathMatch.IsUnder(original, destination) ||
                    File.Exists(destination) || Directory.Exists(destination)) throw Conflict(destination);
                SharedTavernData.Current.CheckParents(destination);
                Directory.CreateDirectory(root);
                if (action == ExtensionAction.Copy)
                    stage = Path.Combine(Path.GetDirectoryName(root)!, ".astrabrew-" + Guid.NewGuid().ToString("N"));
                CheckOrCopy(original, stage);
            }
            if (pair.Source.Mode != ModeOf(source) || pair.Target.Mode != ModeOf(target) || TavernInstances.Current != source) throw Changed();
            from.Save();
            to.Save();
            // Publishing is the last fallible operation. Cross-volume moves use the same
            // rollback-aware mover as scope changes; copies never expose a partial destination.
            if (stage != null)
            {
                Directory.Move(stage, destination);
                stage = null;
            }
            else if (action != ExtensionAction.Configure) DirectoryMover.MoveDirectory(original, destination);
        }
        catch
        {
            try { to.Restore(); }
            finally { from.Restore(); }
            throw;
        }
        finally
        {
            if (stage != null && Directory.Exists(stage)) TempDir.Delete(stage);
        }
    }

    // Preserve local edits and .git for future updates, but never traverse a junction or
    // symlink, including on same-volume moves where Directory.Move would carry the link.
    private static void CheckOrCopy(string path, string? copy)
    {
        var attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException(L.F("Versions.TT.Conflict", path));
        if (!attributes.HasFlag(FileAttributes.Directory))
        {
            if (copy != null) File.Copy(path, copy, false);
            return;
        }
        if (copy != null) Directory.CreateDirectory(copy);
        foreach (string child in Directory.EnumerateFileSystemEntries(path))
            CheckOrCopy(child, copy == null ? null : Path.Combine(copy, Path.GetFileName(child)));
    }
}
