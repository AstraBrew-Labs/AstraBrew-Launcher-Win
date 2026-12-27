using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace AstraBrew_Launcher.Services;

// TT keeps its own runtime profile, regardless of where the shared library lives.
internal sealed class TauriData(string root)
{
    internal static TauriData Current => new(ShellFile.ToShellPath(AppPaths.RoamingRoot));
    internal string ProgramDir => Path.Combine(root, "tauritavern");
    internal string Exe => Path.Combine(ProgramDir, "TauriTavern.exe");
    internal string Metadata => Path.Combine(ProgramDir, "install.json");
    internal string DevMetadata => Path.Combine(ProgramDir, "dev.json");
    internal string CargoTarget => Path.Combine(ProgramDir, "target");
    internal string DebugDir => Path.Combine(CargoTarget, "debug");
    internal string DebugExe => Path.Combine(DebugDir, "tauritavern.exe");
    internal string RuntimeDir => File.Exists(DevMetadata) ? DebugDir : ProgramDir;
    internal string Config => Path.Combine(RuntimeDir, "tauritavern-runtime.json");
    internal TauriCheckout? Checkout
    {
        get
        {
            if (!File.Exists(DevMetadata)) return null;
            CheckParents(ProgramDir);
            if (new FileInfo(DevMetadata).LinkTarget != null) throw Conflict(DevMetadata);
            var value = JsonSerializer.Deserialize(File.ReadAllText(DevMetadata), TauriJson.Default.TauriCheckout);
            return TauriCheckout.Valid(value?.Commit) ? value : throw Conflict(DevMetadata);
        }
    }
    internal static string DesktopHint => File.Exists(Current.DevMetadata) ? "Versions.TT.Dev.Tools" : "Versions.TT.Desktop";
    internal string Backups => Path.Combine(root, "backups", "tauritavern");
    internal string Data(bool shared) => shared ? Shared.TauriProfile : Shared.TauriIsolated;
    internal string Active => Data(LauncherSettings.DataLocation == DataLocationMode.Global);
    internal string Resources(bool shared) => shared ? Shared.Resources : Data(false);
    internal string UserExtensions(bool shared) => Path.Combine(Resources(shared), "default-user", "extensions");
    internal string GlobalExtensions => Path.Combine(Active, "extensions", "third-party");
    internal string Settings => Path.Combine(Active, "default-user", "settings.json");
    internal SharedTavernData Shared { get; } = new(root);
    internal bool BackedUp => Shared.BackedUp;
    private static IOException Conflict(string path) => new(L.F("Versions.TT.Conflict", path));
    internal void CheckParents(string path) => Shared.CheckParents(path);

    private bool? ConfigMode(string pathName)
    {
        CheckParents(Path.GetDirectoryName(pathName)!);
        if (new FileInfo(pathName).LinkTarget != null) throw Conflict(pathName);
        if (!File.Exists(pathName)) return null;
        using var doc = JsonDocument.Parse(File.ReadAllText(pathName));
        var json = doc.RootElement;
        if (json.GetProperty("version").GetInt32() != 1 ||
            (json.TryGetProperty("migration", out var migration) && migration.ValueKind != JsonValueKind.Null) ||
            (json.TryGetProperty("migration_error", out var error) && error.ValueKind != JsonValueKind.Null)) throw Conflict(pathName);
        string? path = json.GetProperty("data_root").GetString();
        if (string.Equals(path, Data(true), StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(path, Data(false), StringComparison.OrdinalIgnoreCase)) return false;
        throw Conflict(pathName);
    }
    private void WriteMode(string file, bool mode) => TauriFiles.Write(file, JsonSerializer.Serialize(new TauriConfig(1, Data(mode)), TauriJson.Default.TauriConfig));
    internal void Prepare(bool shared, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ConfigMode(Config);
        CheckParents(Path.Combine(Data(shared), "default-user"));
        if (shared) Shared.Prepare(TavernEngine.TauriTavern, token);
        Directory.CreateDirectory(Data(shared));
        WriteMode(Config, shared);
    }

    // MoveContents calls this around its existing rollback transaction. Relink only after all entries arrive.
    internal Action<TauriData> CaptureRuntimeConfigs()
    {
        var configs = new[] { ProgramDir, DebugDir }.Select(dir => Path.Combine(dir, "tauritavern-runtime.json"))
            .Select(file => (Relative: Path.GetRelativePath(ProgramDir, file), Mode: ConfigMode(file))).ToArray();
        return dest =>
        {
            foreach (var (relative, mode) in configs)
                if (mode.HasValue) dest.WriteMode(Path.Combine(dest.ProgramDir, relative), mode.Value);
        };
    }
}
