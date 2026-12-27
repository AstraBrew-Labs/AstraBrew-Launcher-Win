using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AstraBrew_Launcher.Services;

// A dev branch is not a release asset. Resolve an immutable revision before running any package scripts.
internal static class TauriDevelopment
{
    internal const string Branch = "dev";
    internal static string Shell => Path.Combine(Environment.SystemDirectory, "cmd.exe");
    private static string Git => GitCommand.LocateGit() ?? throw Missing("Git");
    private static IOException Missing(string tool) => new(L.F("Versions.TT.Dev.Missing", tool));
    private static string? Locate(params string[] names) => (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim(' ', '"')).Where(Path.IsPathFullyQualified)
        .SelectMany(dir => names.Select(name => Path.Combine(dir, name))).FirstOrDefault(File.Exists);

    // The npm-generated pnpm.cmd prefers an adjacent node.exe, even when it predates the
    // repository's minimum. Use the selected Node explicitly for that standard installation.
    private static string? Node()
    {
        foreach (var path in new[] { RuntimeProbe.LocateNode(), Locate("node.exe") }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (path == null) continue;
            try
            {
                var version = FileVersionInfo.GetVersionInfo(path);
                if (version.FileMajorPart == 0 || version.FileMajorPart > 22 ||
                    version.FileMajorPart == 22 && version.FileMinorPart >= 13) return path;
            }
            catch (IOException) { }
        }
        return null;
    }

    internal static IEnumerable<string> MissingTools()
    {
        if (GitCommand.LocateGit() == null) yield return "Git";
        if (Node() == null) yield return "Node.js 22.13+";
        if (Locate("pnpm.cmd", "pnpm.exe") == null) yield return "pnpm 11";
        if (Locate("cargo.exe") == null || Locate("rustc.exe") == null) yield return "Rust stable / Cargo";
    }

    private static void ConfigureProxy(ProcessStartInfo info, bool mirror = false)
    {
        var route = ProxyRoute.Resolve();
        foreach (string name in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" })
            info.Environment.Remove(name);
        if (!mirror && route.UseProxy && !string.IsNullOrWhiteSpace(route.Address))
            info.Environment["HTTPS_PROXY"] = info.Environment["HTTP_PROXY"] = route.Address;
    }

    internal static ProcessStartInfo Pnpm(TauriData data, string directory, bool launch)
    {
        string node = Node() ?? throw Missing("Node.js 22.13+");
        string pnpm = Locate("pnpm.cmd", "pnpm.exe") ?? throw Missing("pnpm 11");
        if (Locate("cargo.exe") == null || Locate("rustc.exe") == null) throw Missing("Rust stable / Cargo");
        string entry = Path.Combine(Path.GetDirectoryName(pnpm)!, "node_modules", "pnpm", "bin", "pnpm.cjs");
        bool useNode = pnpm.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) && File.Exists(entry);
        string command = useNode ? "\"%AB_NODE%\" \"%AB_PNPM%\"" : "\"%AB_PNPM%\"";
        var info = new ProcessStartInfo(Shell)
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            // No branch, path or user input is interpolated into the command. Avoid .cmd PATH shadowing.
            Arguments = launch ? $"/d /v:off /s /c \"set /p ready= && {command} run tauri:dev > \"%AB_DEV_LOG%\" 2>&1\""
                               : $"/d /v:off /s /c \"{command} install\"",
            RedirectStandardInput = true
        };
        info.Environment["AB_NODE"] = node;
        info.Environment["AB_PNPM"] = useNode ? entry : pnpm;
        info.Environment["PATH"] = string.Join(';', Path.GetDirectoryName(node), Path.GetDirectoryName(pnpm), Path.GetDirectoryName(Git), info.Environment["PATH"]);
        if (!launch) info.Environment["CI"] = "true";
        info.Environment["TAURITAVERN_RUNTIME_MODE"] = "portable";
        info.Environment["CARGO_TARGET_DIR"] = data.CargoTarget;
        info.Environment.Remove("CARGO_BUILD_TARGET");
        info.Environment["AB_DEV_LOG"] = Path.Combine(data.DebugDir, "logs", "pnpm.log");
        ConfigureProxy(info);
        TavernGitConfig.Apply(info);
        return info;
    }

    private static ProcessStartInfo PrepareGit(string directory, params string[] args)
    {
        var info = GitCommand.CreateBase(Git);
        info.WorkingDirectory = directory;
        ConfigureProxy(info, args.Contains(TavernSource.TauriGitCode + ".git"));
        // Source URLs are already resolved. Do not let insteadOf rewrite the final direct fallback.
        info.Environment["GIT_CONFIG_GLOBAL"] = "NUL";
        foreach (string arg in new[] { "-c", "core.longpaths=true", "-c", "credential.interactive=false", "-c", "http.lowSpeedLimit=1024", "-c", "http.lowSpeedTime=30" }.Concat(args))
            info.ArgumentList.Add(arg);
        return info;
    }

    private static async Task<string> RunAsync(ProcessStartInfo info, Action<string> log, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        info.RedirectStandardOutput = info.RedirectStandardError = true;
        using var p = Process.Start(info) ?? throw new IOException(L.Get("Shell.CannotStart"));
        if (info.RedirectStandardInput) p.StandardInput.Close();
        using var registration = token.Register(() => { try { if (!p.HasExited) p.Kill(true); } catch (Exception e) { RuntimeLog.Warn(e.Message); } });
        string? last = null, output = null;
        var gate = new object();
        async Task Pump(StreamReader stream, bool stdout)
        {
            while (await stream.ReadLineAsync().ConfigureAwait(false) is string line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (stdout) output = line;
                lock (gate) { last = line; log(line); }
            }
        }
        await Task.WhenAll(Pump(p.StandardOutput, true), Pump(p.StandardError, false), p.WaitForExitAsync()).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (p.ExitCode != 0) throw new IOException(last ?? L.F("Versions.TT.Exit", p.ExitCode));
        return output?.Trim() ?? "";
    }

    private static async Task<string?> HeadAsync(string url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            string line = await RunAsync(PrepareGit(AppContext.BaseDirectory, "ls-remote", "--refs", url + ".git", "refs/heads/" + Branch), _ => { }, timeout.Token);
            string hash = line.Split('\t')[0];
            return TauriCheckout.Valid(hash) ? hash : null;
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { RuntimeLog.Warn(e.Message); return null; }
    }

    internal static async Task<(string Commit, List<SourceTarget> Targets)> ResolveAsync(CancellationToken ct)
    {
        _ = Git;
        ct.ThrowIfCancellationRequested();
        var origins = TavernSource.TauriOrigins;
        var probe = TavernSource.PreferTauriMirror ? HeadAsync(TavernSource.TauriGitCode, ct) : Task.FromResult<string?>(null);
        string? official = null;
        foreach (var origin in origins)
            if ((official = await HeadAsync(origin.Url, ct)) != null) break;
        var mirror = await probe;
        ct.ThrowIfCancellationRequested();
        return SelectSources(official, mirror, origins);
    }

    internal static (string Commit, List<SourceTarget> Targets) SelectSources(string? official, string? mirror, IReadOnlyList<SourceTarget> origins)
    {
        string? commit = official ?? mirror;
        if (!TauriCheckout.Valid(commit)) throw new IOException(L.Get("Versions.TT.Dev.NoBranch"));
        var targets = new List<SourceTarget>();
        if (mirror == commit) targets.Add(new("GitCode", TavernSource.TauriGitCode));
        targets.AddRange(origins);
        return (commit!, targets);
    }

    internal static void Validate(TauriData data, TauriCheckout checkout)
    {
        string path = checkout.DirectoryPath;
        data.CheckParents(path);
        data.CheckParents(Path.Combine(path, ".git"));
        string manifest = Path.Combine(path, "package.json");
        if (new FileInfo(manifest).LinkTarget != null || !Directory.Exists(Path.Combine(path, ".git"))) throw new IOException(L.F("Versions.TT.Conflict", path));
        using var package = JsonDocument.Parse(File.ReadAllText(manifest));
        if (!package.RootElement.GetProperty("scripts").TryGetProperty("tauri:dev", out var script) || string.IsNullOrWhiteSpace(script.GetString()))
            throw new InvalidDataException(L.Get("Versions.TT.Dev.NoBranch"));
    }

    internal static async Task InstallAsync(TauriData data, Action<string> report, CancellationToken ct)
    {
        data.CheckParents(TauriCheckout.Cache);
        data.CheckParents(data.DebugDir);
        Directory.CreateDirectory(TauriCheckout.Cache);
        if (MissingTools().FirstOrDefault() is string missing) throw Missing(missing);
        report(L.Get("Versions.TT.Dev.Resolve"));
        var (commit, targets) = await ResolveAsync(ct);
        var checkout = new TauriCheckout(commit, DateTimeOffset.UtcNow);
        string path = checkout.DirectoryPath;
        data.CheckParents(path);
        if (!Directory.Exists(path))
        {
            foreach (var source in targets)
            {
                string temp = Path.Combine(TauriCheckout.Cache, Guid.NewGuid().ToString("N"));
                try
                {
                    report($"git clone · {source.Name} · {checkout.Label}");
                    await RunAsync(PrepareGit(TauriCheckout.Cache, "clone", "--single-branch", "--depth", "1", "--branch", Branch, "--progress", source.Url + ".git", temp), report, ct);
                    if (await RunAsync(PrepareGit(temp, "rev-parse", "HEAD"), report, ct) != commit) throw new IOException(L.Get("Versions.TT.Dev.Changed"));
                    Directory.Move(temp, path);
                    break;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && source != targets[^1]) { report(ex.Message); }
                finally
                {
                    // Only an unpublished random clone, never a user's working tree or pnpm junctions.
                    if (Directory.Exists(temp)) try { Directory.Delete(temp, true); } catch (Exception e) { RuntimeLog.Warn(e.Message); }
                }
            }
        }
        Validate(data, checkout);
        if (await RunAsync(PrepareGit(path, "rev-parse", "HEAD"), report, ct) != commit) throw new IOException(L.F("Versions.TT.Conflict", path));
        report("pnpm install");
        await RunAsync(Pnpm(data, path, false), report, ct);
        ct.ThrowIfCancellationRequested();
        if (TavernLease.TauriRunning) throw new IOException(L.Get("Versions.TT.Busy"));
        TauriFiles.Write(data.DevMetadata, JsonSerializer.Serialize(checkout, TauriJson.Default.TauriCheckout));
    }
}
