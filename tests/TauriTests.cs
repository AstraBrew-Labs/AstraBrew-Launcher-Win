using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AstraBrew_Launcher.Services;

// Only filesystem/process state under a per-test temp root. No production registry, network or UI.
internal static class AppPaths
{
    internal static string RoamingRoot = null!;
    internal static string DefaultRoot => Path.Combine(LocalRoot, "Roaming", "AstraBrew Launcher");
    internal static string LocalRoot = null!;
    internal static string TempRoot => LocalRoot;
    internal static string NormalizePath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
internal static class DataPaths { internal static string Root => Path.Combine(AppPaths.RoamingRoot, "data"); }
internal static class ShellFile
{
    internal static string ToShellPath(string p) => p;
    internal static Task<(bool Ok, string? Error)> MoveToRecycleBinAsync(string path) => throw new NotSupportedException();
}
internal enum ProxyModeSetting { None, System, Custom }
internal readonly record struct SystemProxyState(bool Enabled, string? EffectiveUrl);
internal static class SystemProxy
{
    internal static SystemProxyState State { get; set; }
    internal static SystemProxyState Read() => State;
}
internal static class ShellRunner { internal static void ApplyWindow(ProcessStartInfo info) { } }
public enum DownloadChannel { GitCode, Gitee, Github }
internal static class TavernGitConfig { internal static void Apply(ProcessStartInfo info) { } }
internal enum RuntimeSource { Builtin }
internal record RuntimeEnvironment(string? Node);
internal static class Pm2Service { internal static bool HasActiveTavern() => false; }
public enum InstallError { Verify }
public record InstallProgress();
public record InstallResult(bool Success, InstallError Error, string Message, string Hint, string? Log);
internal static class NodejsInstaller
{
    internal static string Version => throw new NotSupportedException();
    internal static string InstallRoot => throw new NotSupportedException();
    internal static Task<InstallResult> InstallAsync(IProgress<InstallProgress>? progress, CancellationToken token) => throw new NotSupportedException();
}
internal static class RuntimeProbe { internal static string? LocateGit(int runtime) => null;
    internal static Task<RuntimeEnvironment> ProbeAsync(RuntimeSource source, bool force) => throw new NotSupportedException();
    internal static string? LocateGit() => Path.Combine(AppContext.BaseDirectory, "Launcher.Tests.exe");
    internal static string? LocateNode() => null; }
internal enum DataLocationMode { Global, CurrentInstance }
internal static class LauncherSettings { internal static DownloadChannel Channel { get; set; }
    public static string ChannelName(DownloadChannel channel) => channel.ToString();
    public static bool GithubAcceleration => true;
    internal const int Runtime = 0;
    internal static ProxyModeSetting Proxy { get; set; }
    internal static string CustomProxy { get; set; } = "";
    internal static DataLocationMode SillyLocation { get; set; }
    internal static DataLocationMode TauriLocation { get; set; }
    internal static DataLocationMode DataLocation
    {
        get => TavernInstances.IsTauri ? TauriLocation : SillyLocation;
        set => SillyLocation = TauriLocation = value;
    }
}
internal static class PathMatch
{
    internal static string Normalize(string p) => Path.GetFullPath(p);
    internal static bool IsUnder(string path, string root) => path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    internal static bool IsSame(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
internal static class InstanceScanner
{
    internal static bool TryReadManifest(string path, out string version) { version = "1.19.1"; return File.Exists(Path.Combine(path, "package.json")); }
}
public sealed record TavernRelease(string Version, string Tag, bool Prerelease, long Size);
internal static class ComponentInstaller { internal static string FormatSize(long n) => n.ToString(); }
internal static class TauriTavernInstaller { internal static TauriCheckout? Development => TauriData.Current.Checkout; internal static TauriInstallation? Installed { get; set; } }
internal static class TavernRuntime
{
    internal static string ResolveUserRoot() => SharedTavernData.Current.Library(TavernInstances.Current, LauncherSettings.DataLocation);
    internal static string ResolveProfileRoot() => SharedTavernData.Current.Profile(TavernInstances.Current, LauncherSettings.DataLocation);
    internal static bool IsRunning { get; set; }
    internal static FixtureState State => new();
    internal record FixtureState(bool IsBusy = false);
}
internal static class AppNotify { public static void Warning(string name, string message) { } }
internal sealed class App
{
    internal static App? MainWindow => null;
    internal App DispatcherQueue => this;
    internal bool HasThreadAccess => true;
    internal void TryEnqueue(Action action) => action();
}

internal static class TauriTests
{
    private static void Assert(bool pass, string label)
    {
        if (!pass) throw new InvalidOperationException(label);
    }
    private static void Throws<T>(Action operation) where T : Exception
    {
        try { operation(); } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y,
        int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);

    // A hidden top-level window in a different process from the managed fixture. Never use TT's
    // actual singleton name here: an installed copy might be running while these tests execute.
    private static void WindowFixture(Process child)
    {
        string title = "AstraBrew.Tests." + Guid.NewGuid().ToString("N");
        const string cls = "Static";
        var window = CreateWindowExW(0, cls, title, 0x80000000, 0, 0, 1, 1, 0, 0, 0, 0);
        Assert(window != 0, "create hidden fixture");
        try
        {
            using var owner = Process.GetCurrentProcess();
            Assert(TauriWindows.SingletonPid(cls, title) == owner.Id, "detect tray singleton by class and title");
            Assert(TauriWindows.SingletonPid(cls, title + "other") == null, "unrelated window not a conflict");
            Assert(TauriWindows.FindOwned(owner, cls, title) == window, "locate hidden owned window");
            Assert(TauriWindows.FindOwned(child, cls, title) == 0 && TauriWindows.FindMain(child) == 0,
                "another PID's window must not signal readiness or receive window commands");
            Assert(TavernLease.FindTauri() == null, "window detection does not create an ownership record");
        }
        finally { DestroyWindow(window); }
        Assert(TauriWindows.SingletonPid(cls, title) == null, "retry after tray exit");
        Console.WriteLine("PASS: TT tray conflict, hidden window ownership and retry");
    }

    // A copy of our test host, never an actual user installation. No network, UI or real app data.
    private static void Pm2MoveFixture(string root)
    {
        string dir = Path.Combine(root, "PM2 迁移");
        string home = Directory.CreateDirectory(Path.Combine(dir, "pm2")).FullName;
        string bin = Directory.CreateDirectory(Path.Combine(dir, "bin", "nodejs")).FullName;
        string node = Path.Combine(bin, "node.exe");
        foreach (string suffix in new[] { ".deps.json", ".runtimeconfig.json", ".dll", ".exe" })
        {
            string name = "Launcher.Tests" + suffix;
            File.Copy(Path.Combine(AppContext.BaseDirectory, name), suffix == ".exe" ? node : Path.Combine(bin, name));
        }
        string pipe = "AstraBrew.test." + Guid.NewGuid().ToString("N");
        var commands = new List<string>();
        using var child = Process.Start(new ProcessStartInfo(node)
        {
            ArgumentList = { "--pm2-fixture", pipe }, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
        })!;
        void Release(string? list) => Pm2Migration.ReleaseAsync(home, node, cmd =>
        {
            commands.Add(cmd);
            if (cmd == "kill") child.StandardInput.WriteLine("close");
            return Task.FromResult(cmd == "jlist" ? list : "ok");
        }, pipe).GetAwaiter().GetResult();
        try
        {
            Assert(child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)).Result == "ready", "test node started");
            Release(null);
            Assert(commands.Count == 0, "no PM2 query without pid");
            Throws<IOException>(() => Pm2Migration.CheckRootIdle(dir));
            File.WriteAllText(Path.Combine(home, "pm2.pid"), child.Id.ToString());
            Throws<IOException>(() => Release(null));
            Throws<IOException>(() => Release("bad json"));
            Throws<IOException>(() => Release("[{}]"));
            Assert(!child.HasExited && commands.SequenceEqual(new[] { "jlist", "jlist", "jlist" }), "never kill unverified or busy daemon");
            Release("[]");
            Assert(child.HasExited && commands.Last() == "kill", "stop verified idle daemon and wait");
            DataDirMigration.MoveContents(dir, dir + " moved");
            Assert(File.Exists(Path.Combine(dir + " moved", "bin", "nodejs", "node.exe")), "released node moved");
            Console.WriteLine("PASS: idle PM2 handoff, busy/error guards and Node executable move");
        }
        finally { if (!child.HasExited) { child.StandardInput.Close(); child.WaitForExit(3000); } }
    }

    private static void NativeFixture(TauriData data, TauriRelease sample)
    {
        var bin = AppContext.BaseDirectory;
        Directory.CreateDirectory(data.ProgramDir);
        foreach (string suffix in new[] { ".deps.json", ".runtimeconfig.json", ".dll" })
        {
            string name = "Launcher.Tests" + suffix;
            File.Copy(Path.Combine(bin, name), Path.Combine(data.ProgramDir, name));
        }
        File.Copy(Path.Combine(bin, "Launcher.Tests.exe"), data.Exe);
        using (var stream = File.OpenRead(data.Exe))
        {
            string digest = "sha256:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();
            string arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
            var release = sample with { Size = stream.Length, Digest = digest, Arch = arch };
            Assert(release.Verify(data.Exe), "valid PE and digest");
            string mirror = $"{TavernSource.TauriGitCode}/releases/download/{release.Tag}/{release.Name}";
            using var payload = JsonDocument.Parse(JsonSerializer.Serialize(new[] { new { tag_name = release.Tag, assets = new[] {
                new { type = "source", name = release.Name, size = release.Size, digest, browser_download_url = mirror + ".zip" },
                new { type = "attach", name = release.Name, size = release.Size, digest, browser_download_url = mirror }
            } } }));
            Assert(release.MirrorAsset(payload.RootElement) == mirror &&
                (release with { Size = 2 }).MirrorAsset(payload.RootElement) == null &&
                (release with { Digest = "sha256:" + new string('1', 64) }).MirrorAsset(payload.RootElement) == null,
                "mirror portable requires exact official size and digest");
            Assert(!(release with { Digest = "sha256:" + new string('0', 64) }).Verify(data.Exe), "bad digest");
            Assert(!(release with { Arch = arch == "x64" ? "arm64" : "x64" }).Verify(data.Exe), "wrong PE architecture");
        }
        using var child = Process.Start(new ProcessStartInfo(data.Exe, "--native-fixture")
        {
            UseShellExecute = false,
            WorkingDirectory = data.ProgramDir,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        })!;
        try
        {
            Assert(child.StandardOutput.ReadLine() == "ready", "fixture startup");
            Assert(TavernLease.TauriRunning && TavernLease.FindTauri() == null, "manual launch blocks replace but not adopted");
            WindowFixture(child);
            long started = child.StartTime.ToFileTimeUtc();
            Throws<InvalidOperationException>(() => TavernLease.ForceStopTauri(child, started, false));
            Assert(!child.HasExited, "never terminate a manual TT launch");
            TavernLease.Record(child.Id, native: true);
            using var adopted = TavernLease.FindTauri();
            Assert(adopted?.Id == child.Id, "re-adopt exact managed process");
            Throws<IOException>(TavernLease.CheckIdle);
            Throws<InvalidOperationException>(() => TavernLease.ForceStopTauri(child, started + 1, false));
            Assert(!child.HasExited, "stale force-stop confirmation cannot kill a different session");
            TauriWindows.RequestClose(child);
            Assert(!child.WaitForExit(100), "normal close must not kill a windowless process");
            TavernLease.ForceStopTauri(adopted!, started, false);
            Assert(child.WaitForExit(5000), "force close managed portable instance after normal close fails");
        }
        finally
        {
            child.StandardInput.Close();
            Assert(child.WaitForExit(10000), "fixture exit");
        }
        Assert(TavernLease.FindTauri() == null && !TavernLease.TauriRunning, "clear native state after exit");
        File.Delete(data.Exe);
        Console.WriteLine("PASS: TT PE/digest verification, manual vs managed process, re-adoption and confirmed force close");
    }

    private static void ProxyFixture(string root)
    {
        var data = new TauriData(Path.Combine(root, "TT proxy"));
        string PathOf(bool shared) => Path.Combine(data.Data(shared), "default-user", "tauritavern-settings.json");
        JsonElement Read(bool shared) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(PathOf(shared)));
        var info = new ProcessStartInfo();
        TauriProxy.Result Sync(bool shared = true) => TauriProxy.Apply(data, shared, info);
        Assert(Sync() == TauriProxy.Result.Unchanged && !File.Exists(PathOf(true)), "no spurious TT profile");
        LauncherSettings.Proxy = ProxyModeSetting.Custom;
        LauncherSettings.CustomProxy = "proxy.example:8080";
        Assert(Sync() == TauriProxy.Result.Applied, "TT accepts bare host and port");
        var first = Read(true);
        var proxy = first.GetProperty("request_proxy");
        Assert(first.GetProperty("updates").TryGetProperty("startup_popup", out _) &&
            proxy.GetProperty("enabled").GetBoolean() && !proxy.TryGetProperty("bypass", out _) &&
            !File.Exists(PathOf(false)) && !Directory.Exists(data.Shared.SillyProfile), "TT startup and defaults");
        Assert(proxy.GetProperty("url").GetString() == "http://proxy.example:8080", "normalized native proxy address");
        const string profile = """{"request_proxy":{"enabled":true,"url":"http://old.invalid:8000","bypass":[".lan","::1"],"extra":5},"future":{"保留":true}}""";
        File.WriteAllText(PathOf(true), profile);
        const string custom = "socks5://fixture:sample@proxy.example:1080";
        LauncherSettings.CustomProxy = custom;
        Sync();
        var updated = Read(true);
        proxy = updated.GetProperty("request_proxy");
        Assert(proxy.GetProperty("url").GetString() == custom && proxy.GetProperty("bypass")[1].GetString() == "::1" &&
            proxy.GetProperty("extra").GetInt32() == 5 && updated.GetProperty("future").GetProperty("保留").GetBoolean(), "preserve TT native settings");
        Assert(info.Environment["HTTP_PROXY"] == custom && info.Environment["HTTPS_PROXY"] == custom &&
            !info.Arguments.Contains(custom) && !File.ReadAllText(Path.Combine(data.Data(true), ".astrabrew-proxy")).Contains(custom),
            "proxy is not copied to arguments or marker");
        using (File.Open(PathOf(true), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Sync(); // Unchanged settings must not require write access.
            if (OperatingSystem.IsWindows())
            {
                LauncherSettings.CustomProxy = "http://new.example:8080";
                Throws<IOException>(() => Sync()); // Failed replacement must roll back ownership, too.
                LauncherSettings.CustomProxy = custom;
            }
        }
        LauncherSettings.Proxy = ProxyModeSetting.System;
        SystemProxy.State = new(true, "http://system.example:3128");
        Sync(false);
        Assert(Read(false).GetProperty("request_proxy").GetProperty("url").GetString() == SystemProxy.State.EffectiveUrl &&
            Read(true).GetProperty("request_proxy").GetProperty("url").GetString() == custom, "system proxy scoped to active profile");
        SystemProxy.State = new(true, null);
        Assert(Sync(false) == TauriProxy.Result.Automatic && !Read(false).GetProperty("request_proxy").GetProperty("enabled").GetBoolean(),
            "PAC does not retain previous fixed proxy");
        LauncherSettings.Proxy = ProxyModeSetting.None;
        Assert(Sync() == TauriProxy.Result.Cleared && !info.Environment.ContainsKey("HTTPS_PROXY") &&
            !File.ReadAllText(PathOf(true)).Contains(custom) && Read(true).GetProperty("request_proxy").GetProperty("bypass")[0].GetString() == ".lan",
            "clear managed proxy without losing bypass");
        LauncherSettings.Proxy = ProxyModeSetting.Custom;
        Sync();
        File.WriteAllText(PathOf(true), profile);
        LauncherSettings.Proxy = ProxyModeSetting.System;
        SystemProxy.State = default;
        Assert(Sync() == TauriProxy.Result.Unchanged && File.ReadAllText(PathOf(true)) == profile, "do not clear TT's own proxy");
        LauncherSettings.Proxy = ProxyModeSetting.Custom;
        foreach (string invalid in new[] { "", "http:", "proxy.example:", "ftp://example.org", "http://host.example:80/path", "http://host.example?test", "http://host:99999" })
        {
            LauncherSettings.CustomProxy = invalid;
            Throws<IOException>(() => Sync());
            Assert(File.ReadAllText(PathOf(true)) == profile, "invalid endpoint left TT file intact");
        }
        LauncherSettings.CustomProxy = custom;
        foreach (string malformed in new[] { "{", "null", "[]", "{\"request_proxy\":[]}", "{\"request_proxy\":{\"enabled\":3}}" })
        {
            File.WriteAllText(PathOf(true), malformed);
            Throws<IOException>(() => Sync());
            Assert(File.ReadAllText(PathOf(true)) == malformed, "do not overwrite malformed TT settings");
        }
        if (OperatingSystem.IsWindows())
        {
            var linked = new TauriData(Path.Combine(root, "linked proxy profile"));
            string link = Directory.CreateDirectory(Path.Combine(linked.Data(true), "default-user")).FullName;
            Junction.Set(link, Path.GetDirectoryName(PathOf(false))!);
            try { Throws<IOException>(() => TauriProxy.Apply(linked, true, info)); }
            finally { Directory.Delete(link, false); }
        }
        LauncherSettings.Proxy = ProxyModeSetting.None;
        LauncherSettings.CustomProxy = "";
        Console.WriteLine("PASS: TT native proxy settings");
    }

    private static void DevelopmentFixture(TauriData data)
    {
        string head = new('a', 40);
        var sources = TavernSource.TauriOrigins;
        Assert(TauriDevelopment.SelectSources(head, head, sources).Targets[0].Url == TavernSource.TauriGitCode, "matching mirror first");
        Assert(TauriDevelopment.SelectSources(head, new string('b', 40), sources).Targets.Single().Url == TavernSource.TauriGithub, "stale mirror fallback");
        Assert(TauriDevelopment.SelectSources(null, head, sources).Targets[0].Name == "GitCode", "mirror with unreachable upstream");
        Throws<IOException>(() => TauriDevelopment.SelectSources(null, "../invalid", sources));
        LauncherSettings.Channel = DownloadChannel.Github;
        Assert(!TavernSource.PreferTauriMirror && TavernSource.TauriOrigins.Count == 2, "GitHub preference honors acceleration");
        LauncherSettings.Channel = DownloadChannel.GitCode;
        string tools = Directory.CreateDirectory(Path.Combine(AppPaths.LocalRoot, "tools & helpers")).FullName;
        foreach (string tool in new[] { "node.exe", "cargo.exe", "rustc.exe" }) File.WriteAllText(Path.Combine(tools, tool), "");
        string pnpm = Path.Combine(tools, "pnpm.cmd");
        string? path = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("PATH", tools + ";" + Environment.SystemDirectory);
            File.WriteAllText(pnpm, "@exit /b 17\r\n");
            Throws<IOException>(() => TauriDevelopment.InstallAsync(data, _ => { }, default).GetAwaiter().GetResult());
            Assert(!File.Exists(data.DevMetadata), "failed install must not switch build");
            File.WriteAllText(pnpm, "@echo off\r\necho %*>>commands.txt\r\nif \"%1\"==\"install\" exit /b 0\r\necho %TAURITAVERN_RUNTIME_MODE%\r\nif \"%HTTPS_PROXY%\"==\"http://127.0.0.1:9123\" echo proxy-ok\r\n\"%CARGO_TARGET_DIR%\\debug\\tauritavern.exe\" --dev-window-fixture\r\n");
            TauriDevelopment.InstallAsync(data, _ => { }, default).GetAwaiter().GetResult();
            var checkout = data.Checkout!;
            Assert(checkout.Commit == head && !File.Exists(data.Exe), "dev checkout independent of portable asset");
            TavernInstances.ReloadTauri();
            Assert(TavernInstances.Tauri.IsInstalled && TavernInstances.Tauri.Path == checkout.DirectoryPath, "source instance");
            var caps = TavernInstances.Tauri.Capabilities;
            Assert(caps.UsesNode && !caps.UsesServer && !caps.UsesPm2 && !caps.RuntimeReady(true, true, true) &&
                caps.RuntimeReady(true, false, true, true) && !caps.RuntimeReady(false, true, true, true), "source toolchain only in development");
            data.Prepare(false, default);
            Assert(File.Exists(Path.Combine(data.DebugDir, "tauritavern-runtime.json")), "debug configuration by generated exe");
            Directory.CreateDirectory(Path.Combine(data.DebugDir, "logs"));
            foreach (string suffix in new[] { ".deps.json", ".runtimeconfig.json", ".dll", ".exe" })
                File.Copy(Path.Combine(AppContext.BaseDirectory, "Launcher.Tests" + suffix), suffix == ".exe" ? data.DebugExe : Path.Combine(data.DebugDir, "Launcher.Tests" + suffix));
            var start = TauriDevelopment.Pnpm(data, checkout.DirectoryPath, true);
            LauncherSettings.Proxy = ProxyModeSetting.Custom;
            LauncherSettings.CustomProxy = "http://127.0.0.1:9123";
            TauriProxy.Apply(data, false, start);
            LauncherSettings.Proxy = ProxyModeSetting.None;
            using var job = TauriDevJob.Start(start);
            try
            {
                using var adopted = TavernLease.FindTauri();
                Assert(adopted?.Id == job.Id && TavernLease.TauriRunning, "adopt managed dev supervisor");
                Process? child = null;
                Assert(SpinWait.SpinUntil(() => (child = TauriDevJob.Window(job, data.DebugExe)) != null, 7000), "find managed debug child");
                using var managedWindow = child!;
                Assert(File.ReadAllLines(Path.Combine(checkout.DirectoryPath, "commands.txt")).SequenceEqual(new[] { "install", "run tauri:dev" }), "pnpm commands");
                using var log = File.Open(start.Environment["AB_DEV_LOG"]!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(log);
                Assert(reader.ReadLine() == "portable" && reader.ReadLine() == "proxy-ok", "portable mode, proxy inherited by pnpm and live logs");
                TavernLease.ForceStopTauri(job, job.StartTime.ToFileTimeUtc(), true);
                Assert(job.WaitForExit(5000) && managedWindow.WaitForExit(5000), "force close dev supervisor and child");
            }
            finally
            {
                if (!job.HasExited) TauriDevJob.Cancel(job);
                Assert(job.WaitForExit(5000), "stop dev job");
            }
            File.Delete(data.DevMetadata);
            Assert(data.Config == Path.Combine(data.ProgramDir, "tauritavern-runtime.json"), "return to portable runtime config");
            TavernInstances.ReloadTauri();
            Assert(!TavernLease.TauriRunning, "release dev lease after exit");
            Console.WriteLine("PASS: TT source routing, pnpm install failure, command sequence, debug path, job ownership, re-adoption and cancellation");
        }
        finally { Environment.SetEnvironmentVariable("PATH", path); }
    }

    private sealed class CancelImport(CancellationTokenSource source) : IProgress<int>
    {
        public void Report(int done) => source.Cancel();
    }

    private static void MigrationFixture(string root)
    {
        var data = new TauriData(Path.Combine(root, "managed profile"));
        string source = TauriMigration.Current.Source;
        Assert(source == Path.Combine(AppPaths.LocalRoot, "Roaming", "com.tauritavern.client", "data"), "standalone source independent of custom root");
        bool running = false;
        var migration = new TauriMigration(source, data, () => running);
        Assert(migration.Scan(default) == null, "no standalone profile");
        string user = Path.Combine(source, "default-user");
        Directory.CreateDirectory(Path.Combine(user, "characters"));
        Assert(migration.Scan(default) == null, "empty directory is not a TT profile");
        File.WriteAllText(Path.Combine(user, "settings.json"), "standalone settings");
        File.WriteAllText(Path.Combine(user, "secrets.json"), "fixture");
        Directory.CreateDirectory(Path.Combine(source, "_tauritavern"));
        File.WriteAllText(Path.Combine(source, "_tauritavern", "profile.json"), "private");
        string original = Path.Combine(user, "characters", "角色.png");
        File.WriteAllText(original, "old");
        var plan = migration.Scan(default)!;
        Assert(!plan.Replace && plan.Files.Length == 4 && !Directory.Exists(migration.Target), "preview is read only");
        running = true;
        Throws<IOException>(() => migration.Import(plan, null, default));
        running = false;
        Throws<IOException>(() => new TauriMigration(source, new TauriData(source), () => false).Scan(default));
        string link = Path.Combine(user, "link");
        Directory.CreateDirectory(link);
        Junction.Set(link, Path.Combine(user, "characters"));
        try { Throws<IOException>(() => migration.Scan(default)); }
        finally { Directory.Delete(link, false); }
        File.WriteAllText(original, "new content");
        Throws<IOException>(() => migration.Import(plan, null, default));
        Assert(!Directory.Exists(migration.Target), "stale or busy import did not commit");
        plan = migration.Scan(default)!;
        Assert(migration.Import(plan, null, default) == null, "first import without existing data");
        string managed = Path.Combine(migration.Target, "default-user", "characters", "角色.png");
        Assert(File.ReadAllText(managed) == "new content" && File.ReadAllText(original) == "new content" &&
            File.ReadAllText(Path.Combine(migration.Target, "default-user", "secrets.json")) == "fixture" &&
            File.ReadAllText(Path.Combine(migration.Target, "_tauritavern", "profile.json")) == "private" &&
            !Directory.Exists(data.Resources(true)) && !Directory.Exists(data.Data(true)), "isolated verified copy, untouched source and ST");
        File.WriteAllText(original, "another revision");
        plan = migration.Scan(default)!;
        Assert(plan.Replace, "replacement must be disclosed");
        using var cancel = new CancellationTokenSource();
        Throws<OperationCanceledException>(() => migration.Import(plan, new CancelImport(cancel), cancel.Token));
        Assert(File.ReadAllText(managed) == "new content" && !Directory.Exists(data.Backups), "cancel retained old profile");
        string backup = migration.Import(plan, null, default)!;
        Assert(File.ReadAllText(Path.Combine(backup, Path.GetRelativePath(migration.Target, managed))) == "new content" &&
            File.ReadAllText(managed) == "another revision" && File.ReadAllText(original) == "another revision", "intact backup and source after import");
        Console.WriteLine("PASS: standalone TT onboarding, preview, busy/changed/linked sources, cancellation, isolation and backup");
    }

    private static void ExtensionsFixture(TauriData data)
    {
        var instance = TavernInstances.Current;
        Directory.CreateDirectory(Path.GetDirectoryName(data.Settings)!);
        File.WriteAllText(data.Settings, """{"extension_settings":{"disabledExtensions":["third-party/sample"]},"other":42}""");
        string manifest = """{"display_name":"sample","version":"1.0"}""";
        string folder = Path.Combine(data.UserExtensions(true), "sample");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "manifest.json"), manifest);
        var sample = TavernExtensions.Load(instance).Single();
        Assert(sample.Scope == ExtensionScope.User && !sample.Enabled, "TT extension ID and user scope");
        Assert(TavernExtensions.SetEnabled(sample, true, out _) && TavernExtensions.Load(instance).Single().Enabled, "enable TT extension");
        Assert(TavernExtensions.SetEnabled(sample, false, out _) && File.ReadAllText(data.Settings).Contains("third-party/sample"), "persist TT extension ID");
        Assert(JsonDocument.Parse(File.ReadAllText(data.Settings)).RootElement.GetProperty("other").GetInt32() == 42, "preserve unrelated settings");
        var move = TavernExtensions.MoveScopeAsync(sample, ExtensionScope.Global, instance).GetAwaiter().GetResult();
        Assert(move.Ok && TavernExtensions.Load(instance).Single().Scope == ExtensionScope.Global, "transfer to private global scope");
        string zip = Path.Combine(data.ProgramDir, "offline.zip");
        using (var pack = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        using (var writer = new StreamWriter(pack.CreateEntry("offline/manifest.json").Open())) writer.Write(manifest);
        var install = TavernExtensions.InstallFromZipAsync(zip, instance).GetAwaiter().GetResult();
        Assert(install.Ok && TavernExtensions.Load(instance).Count == 2, "offline extension install without Git");
        LauncherSettings.DataLocation = DataLocationMode.CurrentInstance;
        Assert(!TavernExtensions.Load(instance).Any(), "isolated extensions do not fallback");
        LauncherSettings.DataLocation = DataLocationMode.Global;
        Console.WriteLine("PASS: TT extension discovery, offline install, scope transfer, settings and isolation");
    }

    private static void ExtensionBridgeFixture(TauriData data)
    {
        var st = TavernInstances.Locals.Single();
        var tt = TavernInstances.Tauri;
        static string Install(TavernInstance instance, string name, ExtensionScope scope = ExtensionScope.Global)
        {
            string path = Path.Combine(TavernExtensions.ScopeRoot(scope, instance), name);
            Directory.CreateDirectory(Path.Combine(path, ".git"));
            File.WriteAllText(Path.Combine(path, "manifest.json"), """{"display_name":"same label","version":"2"}""");
            File.WriteAllText(Path.Combine(path, ".git", "HEAD"), "ref: refs/heads/local");
            File.WriteAllText(Path.Combine(path, "index.js"), "// local change");
            return path;
        }
        static TavernExtension Find(TavernInstance engine, string name) => TavernExtensions.Load(engine).Single(i => i.Folder == name);
        static ExtensionPair Pair(TavernInstance source, TavernInstance target, string name) =>
            TavernExtensions.InspectPair(source, target, Find(source, name));
        string stFile = TavernExtensions.SettingsPath(st);
        string ttFile = TavernExtensions.SettingsPath(tt);
        byte[] oldSt = File.ReadAllBytes(stFile), oldTt = File.ReadAllBytes(ttFile);
        const string profile = """{"plugin":{"disabledExtensions":["keep"]},"precision":1.23000,"原文":"保留","extension_settings":{"disabledExtensions":["other","bridge"]}}""";
        File.WriteAllText(stFile, profile, new System.Text.UTF8Encoding(true));
        File.WriteAllText(ttFile, """{"secret":"not shared","extension_settings":{}}""");
        TavernInstances.Use(st);
        string original = Install(st, "bridge");
        var first = Pair(st, tt, "bridge");
        Assert(!first.Silly.Enabled && first.Target.Path == null, "bare ST disabled name recognized");
        TavernRuntime.IsRunning = true;
        Throws<IOException>(() => TavernExtensions.ApplyPair(first, ExtensionAction.Copy, true, true));
        TavernRuntime.IsRunning = false;
        TavernExtensions.ApplyPair(first, ExtensionAction.Copy, true, true);
        var both = Pair(st, tt, "bridge");
        Assert(!both.Shared && both.Tauri.Enabled && both.Silly.Enabled && TavernInstances.Current == st &&
            File.Exists(Path.Combine(both.Tauri.Path!, ".git", "HEAD")) && File.Exists(Path.Combine(original, "index.js")), "ST to TT independent copy");
        File.WriteAllText(Path.Combine(both.Tauri.Path!, "index.js"), "TT");
        Throws<IOException>(() => TavernExtensions.ApplyPair(both, ExtensionAction.Move, false, true));
        Throws<IOException>(() => TavernExtensions.ApplyPair(first, ExtensionAction.Copy, true, true));
        Assert(File.ReadAllText(Path.Combine(original, "index.js")) == "// local change" &&
            File.ReadAllText(Path.Combine(both.Tauri.Path!, "index.js")) == "TT", "conflicts never overwrite");

        // A locked second profile must undo the first replacement byte-for-byte.
        byte[] prior = File.ReadAllBytes(stFile);
        using (File.Open(ttFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try
            {
                TavernExtensions.ApplyPair(both, ExtensionAction.Configure, false, false);
                throw new Exception("Expected locked TT settings to block commit");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        Assert(File.ReadAllBytes(stFile).SequenceEqual(prior) && Find(tt, "bridge").Enabled, "paired settings rollback");
        foreach (bool onSt in new[] { true, false })
        foreach (bool onTt in new[] { true, false })
        {
            TavernExtensions.ApplyPair(Pair(st, tt, "bridge"), ExtensionAction.Configure, onSt, onTt);
            Assert(Find(st, "bridge").Enabled == onSt && Find(tt, "bridge").Enabled == onTt, "independent flags");
        }
        string edited = File.ReadAllText(stFile);
        Assert(edited.Contains("third-party/bridge") && edited.Contains("other") && edited.Contains("1.23000") &&
            edited.Contains("原文") && edited.Contains("keep") && !edited.Contains("secret") &&
            File.ReadAllBytes(stFile).AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble), "host IDs, BOM and unrelated bytes retained");
        using (JsonDocument.Parse(File.ReadAllText(ttFile))) { }
        string share = Install(st, "common");
        TavernExtensions.ApplyPair(Pair(st, tt, "common"), ExtensionAction.Share, false, true);
        var common = Pair(st, tt, "common");
        Assert(common.Shared && !common.Silly.Enabled && common.Tauri.Enabled && !Directory.Exists(share) &&
            common.Source.Path == Path.Combine(data.UserExtensions(true), "common"), "one shared physical user extension");
        TavernInstances.Use(tt);
        TavernExtensions.ApplyPair(Pair(tt, st, "common"), ExtensionAction.Configure, true, false);
        Assert(!Find(tt, "common").Enabled && Find(st, "common").Enabled, "reverse shared toggle");
        string reverse = Install(tt, "reverse");
        TavernExtensions.ApplyPair(Pair(tt, st, "reverse"), ExtensionAction.Move, true, false);
        Assert(!Directory.Exists(reverse) && Find(st, "reverse").Enabled, "move TT to ST");
        TavernInstances.Use(st);
        TavernExtensions.ApplyPair(Pair(st, tt, "reverse"), ExtensionAction.Move, false, true);
        Assert(Directory.Exists(reverse) && !TavernExtensions.Load(st).Any(x => x.Folder == "reverse") &&
            Find(tt, "reverse").Scope == ExtensionScope.Global, "move ST global to TT global");
        TavernInstances.Use(tt);
        string unsafeFolder = Install(tt, "linked");
        string link = Path.Combine(unsafeFolder, "link");
        Directory.CreateDirectory(link);
        Junction.Set(link, original);
        Throws<IOException>(() => TavernExtensions.ApplyPair(Pair(tt, st, "linked"), ExtensionAction.Copy, true, true));
        Directory.Delete(link, false);
        Assert(!TavernExtensions.Load(st).Any(x => x.Folder == "linked" || x.Folder.StartsWith(".astrabrew-")), "refuse nested junction and remove stage");
        string caseVariant = Install(st, "LiNkEd");
        TavernExtensions.ApplyPair(Pair(tt, st, "linked"), ExtensionAction.Configure, false, true);
        Assert(File.ReadAllText(stFile).Contains("third-party/LiNkEd"), "use actual case of target folder");
        Directory.Move(caseVariant, caseVariant + "-other");
        var before = Pair(tt, st, "linked");
        File.WriteAllText(stFile, "{bad");
        Throws<JsonException>(() => TavernExtensions.ApplyPair(before, ExtensionAction.Move, true, false));
        Assert(Directory.Exists(unsafeFolder) && File.ReadAllText(stFile) == "{bad", "broken profile never replaced");
        File.WriteAllBytes(stFile, oldSt);
        File.WriteAllBytes(ttFile, oldTt);
        LauncherSettings.DataLocation = DataLocationMode.CurrentInstance;
        Throws<IOException>(() => TavernExtensions.ApplyPair(before, ExtensionAction.Copy, true, true));
        string separate = Install(tt, "solo", ExtensionScope.User);
        var isolated = Pair(tt, st, "solo");
        Assert(isolated.Target.Path == null && !isolated.CanShare && !TavernExtensions.Load(st).Any(i => i.Folder == "common"), "explicit instance roots");
        Throws<IOException>(() => TavernExtensions.ApplyPair(isolated, ExtensionAction.Share, true, true));
        TavernExtensions.ApplyPair(isolated, ExtensionAction.Configure, true, true);
        Assert(File.Exists(Path.Combine(Find(st, "solo").Path, "index.js")) && Directory.Exists(separate) &&
            !File.Exists(TavernExtensions.SettingsPath(st)) && !File.Exists(TavernExtensions.SettingsPath(tt)), "TT to ST automatic copy before first launch");
        LauncherSettings.DataLocation = DataLocationMode.Global;
        Assert(!TavernExtensions.Load(tt).Any(i => i.Folder == "solo") && !TavernExtensions.Load(st).Any(i => i.Folder == "solo"),
            "isolated copies do not leak into global profiles");
        File.WriteAllText(stFile, profile);
        File.WriteAllText(ttFile, profile);
        LauncherSettings.SillyLocation = DataLocationMode.CurrentInstance;
        var mixed = Pair(tt, st, "common");
        Assert(!mixed.BothGlobal && mixed.Target.Path == null && mixed.Target.Settings == Path.Combine(st.Path, "data", "default-user", "settings.json"),
            "ST destination uses its own mode");
        TavernExtensions.ApplyPair(mixed, ExtensionAction.Copy, true, true);
        Assert(Find(st, "common").Path == Path.Combine(st.Path, "data", "default-user", "extensions", "common"), "global TT to isolated ST");
        LauncherSettings.DataLocation = DataLocationMode.Global;
        LauncherSettings.TauriLocation = DataLocationMode.CurrentInstance;
        TavernInstances.Use(st);
        string globalFolder = Install(st, "global-to-tt");
        var transfer = Pair(st, tt, "global-to-tt");
        string expected = Path.Combine(data.Data(false), "extensions", "third-party", "global-to-tt");
        Assert(TavernExtensions.TransferDestination(transfer, ExtensionAction.Move) == expected, "preview TT global destination");
        TavernExtensions.ApplyPair(transfer, ExtensionAction.Move, false, true);
        var transferred = Find(tt, "global-to-tt");
        Assert(transferred.Scope == ExtensionScope.Global && transferred.Path == expected && transferred.Enabled &&
            !Directory.Exists(globalFolder) && File.Exists(Path.Combine(expected, ".git", "HEAD")) &&
            !Directory.Exists(Path.Combine(data.UserExtensions(false), "global-to-tt")), "ST global to isolated TT global");
        var otherMode = Pair(st, tt, "common");
        Assert(!otherMode.BothGlobal && otherMode.Target.Path == null && otherMode.Target.Settings == Path.Combine(data.Data(false), "default-user", "settings.json"),
            "TT destination uses its own mode");
        TavernExtensions.ApplyPair(otherMode, ExtensionAction.Copy, true, true);
        Assert(Find(tt, "common").Path == Path.Combine(data.UserExtensions(false), "common"), "global ST to isolated TT");
        LauncherSettings.DataLocation = DataLocationMode.Global;
        TavernInstances.Use(tt);
        File.WriteAllBytes(stFile, oldSt);
        File.WriteAllBytes(ttFile, oldTt);
        Console.WriteLine("PASS: ST/TT extension transfer, copy, sharing, all enable combinations, conflicts, junctions and settings rollback");
    }

    private static void SharedLibraryFixture(string root)
    {
        const TavernEngine st = TavernEngine.SillyTavern, tt = TavernEngine.TauriTavern;
        static string User(string profile, string leaf) => Path.Combine(profile, "default-user", leaf);
        static void Write(string path, string value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, value);
        }
        var standalone = new TauriData(Path.Combine(root, "TT alone"));
        var library = standalone.Shared;
        standalone.Prepare(true, default);
        Assert(library.Attached(tt) && !Directory.Exists(library.SillyProfile) &&
            library.Resources == Path.Combine(root, "TT alone", "data", "shared"), "TT-only installation never creates a SillyTavern profile");
        Write(User(library.TauriProfile, @"user\files\readme"), "tt");
        Write(User(library.TauriProfile, "settings.json"), "private");
        Write(User(library.TauriProfile, "secrets.json"), "private");
        Write(User(library.TauriProfile, @"_tauritavern\grants"), "private");
        standalone.Prepare(false, default);
        Write(User(library.TauriIsolated, @"user\files\readme"), "isolated");
        library.Prepare(st, default);
        Assert(library.Attached(tt) && library.Attached(st) &&
            File.ReadAllText(User(library.SillyProfile, @"user\files\readme")) == "tt", "ST can join TT's neutral library later");
        Write(User(library.SillyProfile, @"OpenAI Settings\preset.json"), "st");
        standalone.Prepare(true, default);
        Assert(File.ReadAllText(User(library.TauriProfile, @"OpenAI Settings\preset.json")) == "st" &&
            File.ReadAllText(User(library.TauriIsolated, @"user\files\readme")) == "isolated", "both directions, no isolated merge");
        foreach (string path in new[] { "settings.json", "secrets.json", @"_tauritavern\grants" })
            Assert(!File.Exists(User(library.SillyProfile, path)) && !File.Exists(User(library.Resources, path)), "private " + path);
        Assert(library.SillyImportPath(@"default-user\settings.json", false) == User(library.SillyProfile, "settings.json") &&
            library.SillyImportPath(@"default-user\user\files\readme", true) == User(library.Resources, @"user\files\readme") &&
            library.SillyImportPath(@"characters\new.png", false) == User(library.Resources, @"characters\new.png"), "GUI import paths");

        string pathSt = Path.Combine(root, "ST alone");
        var first = new SharedTavernData(pathSt);
        Write(User(first.SillyProfile, @"chats\logs\1.jsonl"), "old");
        Write(User(first.SillyProfile, "settings.json"), "st");
        Write(Path.Combine(first.SillyProfile, "config.yaml"), "private");
        first.Prepare(st, default);
        Assert(first.Attached(st) && !first.BackedUp && !Directory.Exists(Path.Combine(pathSt, "data", "tauritavern")) &&
            File.ReadAllText(User(first.Resources, @"chats\logs\1.jsonl")) == "old" &&
            File.ReadAllText(User(Path.Combine(pathSt, "backups", "shared", "before-upgrade"), @"chats\logs\1.jsonl")) == "old",
            "ST upgrade is backed up without granting TT consent or creating TT");
        Write(User(first.SillyProfile, @"chats\logs\1.jsonl"), "updated");
        first.Prepare(tt, default);
        Assert(File.ReadAllText(User(first.InitialBackup, @"chats\logs\1.jsonl")) == "updated" &&
            !File.Exists(User(first.Resources, "settings.json")) && !File.Exists(Path.Combine(first.Resources, "config.yaml")),
            "first TT snapshot captures subsequent ST edits, not private settings");

        string legacy = Path.Combine(root, "old layout");
        var old = new SharedTavernData(legacy);
        Write(User(old.SillyProfile, @"characters\legacy.png"), "original");
        string ttLink = User(old.TauriProfile, "characters");
        Directory.CreateDirectory(ttLink);
        Junction.Set(ttLink, User(old.SillyProfile, "characters"));
        Write(Path.Combine(legacy, "backups", "tauritavern", "initial", "complete.json"),
            JsonSerializer.Serialize(new { at = DateTimeOffset.UtcNow, bytes = 0, count = 0 }));
        string moved = legacy + " moved";
        DataDirMigration.MoveContents(legacy, moved);
        old = new SharedTavernData(moved);
        ttLink = User(old.TauriProfile, "characters");
        Assert(new DirectoryInfo(ttLink).LinkTarget == User(old.SillyProfile, "characters"), "moving before upgrade preserves old topology");
        string busy = User(old.SillyProfile, @"worlds\locked.json");
        Write(busy, "world");
        using (File.Open(busy, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try { old.Prepare(st, default); throw new Exception("locked folder should prevent rename"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Assert(new DirectoryInfo(ttLink).LinkTarget == User(old.SillyProfile, "characters") &&
            File.ReadAllText(Path.Combine(ttLink, "legacy.png")) == "original" && !Directory.Exists(User(old.Resources, "characters")),
            "failure after first rename restores original directory and TT link");
        old.Prepare(st, default);
        Assert(old.BackedUp && old.Attached(st) && new DirectoryInfo(ttLink).LinkTarget == User(old.Resources, "characters") &&
            File.ReadAllText(Path.Combine(ttLink, "legacy.png")) == "original", "old TT to ST junction now points directly to neutral storage");
        old.Prepare(tt, default);
        Assert(old.Attached(tt) && old.InitialBackup == Path.Combine(moved, "backups", "tauritavern", "initial"), "retain legacy snapshot");

        var conflict = new SharedTavernData(Path.Combine(root, "no merge"));
        Write(User(conflict.SillyProfile, @"characters\first"), "untouched");
        Write(User(conflict.SillyProfile, @"user\workflows\file"), "st");
        Write(User(conflict.Resources, @"user\workflows\file"), "shared");
        Throws<IOException>(() => conflict.Prepare(tt, default));
        Assert(!conflict.BackedUp && new DirectoryInfo(User(conflict.SillyProfile, "characters")).LinkTarget == null &&
            File.ReadAllText(User(conflict.SillyProfile, @"user\workflows\file")) == "st" &&
            File.ReadAllText(User(conflict.Resources, @"user\workflows\file")) == "shared", "last-leaf conflict stops before first mutation");
        var blocked = new SharedTavernData(Path.Combine(root, "locked"));
        string locked = User(blocked.SillyProfile, @"chats\busy");
        Write(locked, "keep");
        using (File.Open(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Throws<IOException>(() => blocked.Prepare(tt, default));
        Assert(!blocked.BackedUp && !Directory.Exists(blocked.Resources) && File.ReadAllText(locked) == "keep", "failed snapshot leaves old data intact");
        blocked.Prepare(tt, default);
        Assert(blocked.Attached(tt) && blocked.Attached(st), "retry after failure");
        string saved = AppPaths.RoamingRoot;
        try
        {
            AppPaths.RoamingRoot = Path.Combine(root, "gui target");
            string gui = Path.Combine(root, "gui import");
            var guiData = SharedTavernData.Current;
            guiData.Prepare(tt, default);
            Write(User(guiData.TauriProfile, @"characters\same.png"), "old");
            Write(User(guiData.TauriProfile, "settings.json"), "keep TT settings");
            Write(User(gui, @"characters\same.png"), "replacement");
            Write(User(gui, "settings.json"), "ST settings");
            Write(Path.Combine(gui, "config.yaml"), "config");
            var plan = OnboardingMigration.PlanGui(gui);
            Assert(plan.OverwriteCount == 1 && plan.NewCount == 2, "GUI preview includes existing resources of a TT-only user");
            File.Delete(User(gui, "settings.json"));
            var result = OnboardingMigration.RunGuiAsync(plan, null, default).GetAwaiter().GetResult();
            Assert(!result.Success && File.ReadAllText(User(guiData.Resources, @"characters\same.png")) == "old" &&
                !File.Exists(Path.Combine(guiData.SillyProfile, "config.yaml")), "GUI rollback restores neutral and private destinations");
            Write(User(gui, "settings.json"), "ST settings");
            result = OnboardingMigration.RunGuiAsync(plan, null, default).GetAwaiter().GetResult();
            Assert(result.Success && File.ReadAllText(User(guiData.TauriProfile, @"characters\same.png")) == "replacement" &&
                File.ReadAllText(User(guiData.TauriProfile, "settings.json")) == "keep TT settings" &&
                File.ReadAllText(User(guiData.SillyProfile, "settings.json")) == "ST settings", "GUI import shares only resources");
            guiData.DetachForMove();
        }
        finally { AppPaths.RoamingRoot = saved; }
        foreach (var layout in new[] { library, first, old, blocked }) layout.DetachForMove();
        Console.WriteLine("PASS: neutral library, TT-only, ST-only, both join orders, GUI import, legacy links, snapshots and conflicts");
    }

    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("astrabrew-tt-tests-");
        try
        {
            AppPaths.LocalRoot = Path.Combine(root.FullName, "state");
            AppPaths.RoamingRoot = Path.Combine(root.FullName, "数据 A");
            Directory.CreateDirectory(DataPaths.Root);
            ProxyFixture(root.FullName);
            var payload = """
            [ {"tag_name":"Canary","published_at":"2026-04-26T00:00:00Z","prerelease":true,"assets":[{"id":10,"updated_at":"2026-12-01T05:30:00Z","name":"TauriTavern-20261201-canary-windows-x64-portable.exe","size":50}]},
              {"tag_name":"v1.6.4","assets":[{"id":4,"name":"TauriTavern-windows-x64-portable.exe","size":42}]},
              {"tag_name":"v1.6.5","assets":[{"id":5,"name":"TauriTavern-windows-x64-portable.exe","size":42}]},
              {"tag_name":"v2.5.1","assets":[{"id":6,"name":"TauriTavern-2.5.1-windows-x64-setup-DEBUG.exe","size":44},
                {"id":7,"name":"TauriTavern-2.5.1-web.zip","size":46},{"id":8,"name":"TauriTavern-2.5.1-windows-x64-portable.exe","size":48}]},
              {"tag_name":"v2.9.0","draft":true,"assets":[{"id":9,"name":"TauriTavern-windows-x64-portable.exe","size":49}]} ]
            """;
            var list = TauriRelease.Parse(payload, "x64");
            Assert(list.Select(x => x.Id).SequenceEqual(new long[] { 8, 5, 10 }) && list[2].Canary, "release filtering and order");
            Assert(TauriRelease.Parse(payload, "arm64").Count == 0 && !list[0].HasDigest, "no cross-arch fallback or missing digest");
            Assert(list[2].Published == DateTimeOffset.Parse("2026-12-01T05:30:00Z"), "Canary displays asset date, not rolling tag date");
            Assert(!list[2].SameBuild(list[2] with { Id = 99 }), "Canary tag reuse");
            var meta = new TauriInstallation(list[0], DateTimeOffset.UtcNow);
            Assert(JsonSerializer.Deserialize(JsonSerializer.Serialize(meta, TauriJson.Default.TauriInstallation), TauriJson.Default.TauriInstallation) == meta, "install metadata");
            var local = Path.Combine(root.FullName, "local");
            Directory.CreateDirectory(Path.Combine(local, "node_modules"));
            File.WriteAllText(Path.Combine(local, "package.json"), "{}");
            File.WriteAllText(Path.Combine(local, "node_modules", ".package-lock.json"), "{}");
            File.WriteAllText(Path.Combine(DataPaths.Root, "local_instances.json"), JsonSerializer.Serialize(new { active_path = local, instances = new[] { new { path = local } } }));
            Assert(TavernInstances.Current.Path == local && !TavernInstances.IsTauri, "legacy selection");
            TauriTavernInstaller.Installed = meta;
            TavernInstances.ReloadTauri();
            TavernInstances.Use(TavernInstances.Tauri);
            Assert(TavernInstances.Current.Capabilities.RuntimeReady(false, false, true) && !TavernInstances.Current.Capabilities.RuntimeReady(true, true, false), "only WebView2 required");
            Assert(TavernInstances.IsTauri && !TavernInstances.IsBuiltinActive && !TavernInstances.Current.Capabilities.UsesServer && !TavernInstances.Current.Capabilities.UsesNode, "desktop only");
            Assert(File.ReadAllText(TavernInstances.LocalStorePath).Contains("tauritavern"), "persist engine");
            TavernRuntime.IsRunning = true;
            TavernInstances.Use(TavernInstances.Locals[0]);
            Assert(TavernInstances.IsTauri, "no switch while running");
            TavernRuntime.IsRunning = false;
            TauriTavernInstaller.Installed = null;
            TavernInstances.ReloadTauri();
            Assert(TavernInstances.Current.Path == local && !TavernInstances.All.Contains(TavernInstances.Tauri), "uninstall fallback");
            using (var p = Process.GetCurrentProcess())
            {
                Assert(TavernLease.Matches(p, p.MainModule!.FileName, p.StartTime.ToFileTimeUtc()), "process identity");
                Assert(!TavernLease.Matches(p, p.MainModule.FileName, 0), "reject reused pid");
                TavernLease.Record(p.Id);
                Throws<IOException>(TavernLease.CheckIdle);
                File.Delete(Path.Combine(AppPaths.LocalRoot, $"sillytavern-{p.Id}.json"));
            }
            using (TavernLease.Enter()) Throws<IOException>(() => TavernLease.Enter());
            var data = TauriData.Current;
            Directory.CreateDirectory(data.ProgramDir);
            if (OperatingSystem.IsWindows())
            {
                Pm2MoveFixture(root.FullName);
                SharedLibraryFixture(root.FullName);
                MigrationFixture(root.FullName);
                NativeFixture(data, list[0]);
                DevelopmentFixture(data);
            }
            string stage = data.Exe + ".part";
            File.WriteAllText(stage, "new"); File.WriteAllText(data.Exe, "old");
            Throws<OperationCanceledException>(() => TauriFiles.Commit(stage, data.Exe, data.Metadata, "{}", new(true)));
            Directory.CreateDirectory(data.Metadata);
            try { TauriFiles.Commit(stage, data.Exe, data.Metadata, "{}", default); throw new Exception("commit should fail"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Assert(File.ReadAllText(data.Exe) == "old", "cancel/failed commit rollback");
            Directory.Delete(data.Metadata);
            Console.WriteLine("PASS: TT release filters, selection, native capabilities, process identity, exclusion, install rollback");
            if (!OperatingSystem.IsWindows()) return;
            var chars = Path.Combine(data.Resources(true), "default-user", "characters");
            var link = Path.Combine(data.Data(true), "default-user", "characters");
            string st = Path.Combine(data.Shared.SillyProfile, "default-user");
            string stLink = Path.Combine(st, "characters");
            Directory.CreateDirectory(stLink);
            File.WriteAllText(Path.Combine(stLink, "角色.json"), "before");
            File.WriteAllText(Path.Combine(st, "settings.json"), "ST");
            LauncherSettings.DataLocation = DataLocationMode.CurrentInstance;
            Assert(data.GlobalExtensions == Path.Combine(data.Data(false), "extensions", "third-party") && data.Settings == Path.Combine(data.Data(false), "default-user", "settings.json"), "isolated extensions and settings");
            data.Prepare(false, default);
            LauncherSettings.DataLocation = DataLocationMode.Global;
            Assert(data.UserExtensions(true) == Path.Combine(data.Resources(true), "default-user", "extensions") && data.Settings == Path.Combine(data.Data(true), "default-user", "settings.json"), "canonical shared extension path but private settings");
            Assert(!data.BackedUp && !Directory.Exists(link), "isolated does not fallback");
            Throws<OperationCanceledException>(() => data.Prepare(true, new(true)));
            Assert(!data.BackedUp, "cancelled backup not marked complete");
            data.Prepare(true, default);
            Assert(data.BackedUp && new DirectoryInfo(link).LinkTarget == chars && new DirectoryInfo(stLink).LinkTarget == chars, "both junction targets");
            Assert(TavernExtensions.SettingsPath() == Path.Combine(st, "settings.json") && TavernExtensions.UserScopeRoot() == data.UserExtensions(true),
                "ST private extension settings and shared user extensions");
            LauncherSettings.DataLocation = DataLocationMode.CurrentInstance;
            Assert(TavernRuntime.ResolveUserRoot() == Path.Combine(local, "data"), "empty ST instance has no fallback into shared storage");
            LauncherSettings.DataLocation = DataLocationMode.Global;
            var config = JsonSerializer.Deserialize(File.ReadAllText(data.Config), TauriJson.Default.TauriConfig);
            Assert(config?.data_root == data.Data(true) && File.ReadAllText(Path.Combine(config.data_root,
                "default-user", "characters", "角色.json")) == "before", "portable runtime config resolves shared ST resources");
            TauriTavernInstaller.Installed = meta;
            TavernInstances.ReloadTauri();
            TavernInstances.Use(TavernInstances.Tauri);
            ExtensionsFixture(data);
            ExtensionBridgeFixture(data);
            File.WriteAllText(Path.Combine(link, "角色.json"), "after");
            File.WriteAllText(Path.Combine(data.Data(true), "default-user", "settings.json"), "TT");
            data.Prepare(true, default);
            Assert(File.ReadAllText(Path.Combine(chars, "角色.json")) == "after" && File.ReadAllText(Path.Combine(st, "settings.json")) == "ST", "two-way resource sharing with private settings");
            Assert(File.ReadAllText(Path.Combine(data.Shared.InitialBackup, "default-user", "characters", "角色.json")) == "before", "backup is not overwritten");
            string destination = Path.Combine(root.FullName, "moved");
            var blocked = Directory.CreateDirectory(Path.Combine(root.FullName, "blocked"));
            Directory.CreateDirectory(Path.Combine(blocked.FullName, "data"));
            Throws<IOException>(() => DataDirMigration.MoveContents(AppPaths.RoamingRoot, blocked.FullName));
            Assert(new DirectoryInfo(link).LinkTarget == chars && new DirectoryInfo(stLink).LinkTarget == chars, "restore both engines on failed move");
            Throws<IOException>(() => DataDirMigration.Validate(AppPaths.RoamingRoot, Path.Combine(AppPaths.RoamingRoot, "inside")));
            Throws<IOException>(() => DataDirMigration.MoveContents(AppPaths.RoamingRoot, destination,
                commit: _ => throw new IOException("simulated HKCU failure")));
            Assert(!DataDirMigration.HasEntries(destination) && new DirectoryInfo(link).LinkTarget == chars &&
                new DirectoryInfo(stLink).LinkTarget == chars && File.ReadAllText(Path.Combine(link, "角色.json")) == "after" &&
                JsonSerializer.Deserialize(File.ReadAllText(data.Config), TauriJson.Default.TauriConfig)?.data_root == data.Data(true),
                "failed root commit restores links, user files and TT runtime config");
            if (!DirectoryMover.SameVolume(AppPaths.RoamingRoot, AppContext.BaseDirectory))
            {
                string across = Path.Combine(AppContext.BaseDirectory, "tt-move-" + Guid.NewGuid().ToString("N"));
                DataDirMigration.MoveContents(AppPaths.RoamingRoot, across);
                var relocated = new TauriData(across);
                var newLink = Path.Combine(relocated.Data(true), "default-user", "characters");
                Assert(new DirectoryInfo(newLink).LinkTarget == Path.Combine(relocated.Resources(true), "default-user", "characters"), "cross-volume relink");
                Assert(relocated.BackedUp && relocated.Shared.Attached(TavernEngine.SillyTavern) && File.ReadAllText(Path.Combine(newLink, "角色.json")) == "after", "cross-volume backup and both engines");
                DataDirMigration.MoveContents(across, AppPaths.RoamingRoot);
                Console.WriteLine("PASS: TT cross-volume round trip");
            }
            DataDirMigration.MoveContents(AppPaths.RoamingRoot, destination);
            var moved = new TauriData(destination);
            moved.Prepare(true, default);
            var debugConfig = JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(moved.DebugDir, "tauritavern-runtime.json")), TauriJson.Default.TauriConfig);
            Assert(debugConfig?.data_root == moved.Data(false), "inactive debug config follows data migration");
            var movedLink = Path.Combine(moved.Data(true), "default-user", "characters");
            Assert(File.ReadAllText(Path.Combine(movedLink, "角色.json")) == "after", "relinked after move");
            Directory.Delete(movedLink, false); Directory.CreateDirectory(movedLink);
            Junction.Set(movedLink, local);
            Throws<IOException>(() => moved.Prepare(true, default));
            Directory.Delete(movedLink, false);
            moved.Shared.DetachForMove();
            Directory.CreateDirectory(movedLink);
            File.WriteAllText(Path.Combine(movedLink, "keep"), "local");
            Throws<IOException>(() => moved.Prepare(true, default));
            File.WriteAllText(moved.Config, "{\"version\":1,\"data_root\":\"external\"}");
            Throws<IOException>(() => moved.Prepare(false, default));
            Assert(File.Exists(Path.Combine(movedLink, "keep")), "conflict preserves local data");
            Console.WriteLine("PASS: TT real Windows junctions, initial snapshot, isolation, migration, conflict refusal");
        }
        finally { root.Delete(true); }
    }
}
