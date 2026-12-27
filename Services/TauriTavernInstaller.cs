using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AstraBrew_Launcher.Services;

internal static class TauriTavernInstaller
{
    private static readonly SemaphoreSlim WebViewGate = new(1, 1);
    internal static RuntimeTask WebViewTask => new("WebView2", "WebView2", "Microsoft Evergreen", "\uE774", 1);
    internal static TauriCheckout? Development
    {
        get
        {
            try { return TauriData.Current.Checkout; }
            catch (Exception e) { RuntimeLog.Warn(e.Message); return null; }
        }
    }
    internal static TauriInstallation? Installed => File.Exists(TauriData.Current.DevMetadata) ? null : Portable;
    private static TauriInstallation? Portable
    {
        get
        {
            var data = TauriData.Current;
            try
            {
                if (!File.Exists(data.Metadata) || !File.Exists(data.Exe)) return null;
                data.CheckParents(data.ProgramDir);
                if (new FileInfo(data.Metadata).LinkTarget != null || new FileInfo(data.Exe).LinkTarget != null) return null;
                var info = JsonSerializer.Deserialize(File.ReadAllText(data.Metadata), TauriJson.Default.TauriInstallation);
                return info?.Release is { HasDigest: true } release && new FileInfo(data.Exe).Length == release.Size ? info : null;
            }
            catch (Exception e) { RuntimeLog.Warn(e.Message); return null; }
        }
    }

    internal static Task<InstallResult> RunAsync(TauriRelease? release, IProgress<InstallProgress>? progress, CancellationToken token, bool development = false) =>
        Task.Run(async () =>
        {
            bool webOnly = !development && release == null;
            string name = webOnly ? "WebView2" : "TauriTavern";
            using var log = InstallLog.Create(name);
            void Report(InstallStage stage, string text, double percent = 0, long received = 0, long total = 0)
            {
                if (stage != InstallStage.Downloading || received == 0) log.Info(text);
                progress?.Report(new(stage, text, percent, received, total, 0));
            }
            try
            {
                using var operation = webOnly ? null : TavernLease.Enter();
                if (release is { HasDigest: false }) throw new InvalidDataException(L.Get("Versions.TT.NoDigest"));
                if (!webOnly) CheckMutable(TauriData.Current);
                await WebViewGate.WaitAsync(token);
                try
                {
                    if (RuntimeProbe.DetectWebView2() == null) await EnsureWebViewAsync(Report, token);
                }
                finally { WebViewGate.Release(); }
                if (development)
                {
                    await TauriDevelopment.InstallAsync(TauriData.Current, message => Report(InstallStage.Preparing, message), token);
                }
                else if (release != null)
                {
                    var data = TauriData.Current;
                    data.CheckParents(data.ProgramDir);
                    Directory.CreateDirectory(data.ProgramDir);
                    string stage = Path.Combine(data.ProgramDir, Guid.NewGuid().ToString("N") + ".part");
                    try
                    {
                        Exception? last = null;
                        foreach (var source in await TauriReleases.DownloadTargetsAsync(release, token))
                        {
                            try
                            {
                                log.Info(source.Name + " " + release.Name);
                                await DownloadAsync(source.Url, stage, "TauriTavern", Report, token);
                                Report(InstallStage.Verifying, L.Get("Rts.Stage.Verifying"), 95);
                                if (!release.Verify(stage)) throw new InvalidDataException(L.Get("Versions.TT.Invalid"));
                                last = null;
                                break;
                            }
                            catch (Exception e) when (!token.IsCancellationRequested) { log.Warn(e.Message); last = e; TryDelete(stage); }
                        }
                        if (last != null) throw last;
                        CheckMutable(data);
                        TauriFiles.Commit(stage, data.Exe, data.Metadata, JsonSerializer.Serialize(new TauriInstallation(release with { Notes = "" }, DateTimeOffset.UtcNow), TauriJson.Default.TauriInstallation), token);
                        File.Delete(data.DevMetadata);
                    }
                    finally { TryDelete(stage); }
                }
                Report(InstallStage.Done, L.Get("Rts.Stage.Done"), 100);
                ActivityLog.Record(webOnly ? ActivityCategory.Env : ActivityCategory.Install, name, development ? "dev" : release?.Label, log.FilePath);
                return new InstallResult(true, InstallError.None, L.Get("Rts.Stage.Done"), null, log.FilePath);
            }
            catch (Exception e)
            {
                log.Fail(e.Message, e);
                return new InstallResult(false, token.IsCancellationRequested ? InstallError.Cancelled : InstallError.Unknown, e.Message, null, log.FilePath);
            }
        });

    private static void CheckMutable(TauriData data)
    {
        data.CheckParents(data.ProgramDir);
        if (TavernLease.TauriRunning || TavernRuntime.State is { Native: true, HasProcess: true }) throw new IOException(L.Get("Versions.TT.Busy"));
        if (new FileInfo(data.Exe).LinkTarget != null || new FileInfo(data.Metadata).LinkTarget != null ||
            new FileInfo(data.DevMetadata).LinkTarget != null || (File.Exists(data.Exe) && Portable == null)) throw new IOException(L.F("Versions.TT.Conflict", data.Exe));
    }
    internal static void Uninstall()
    {
        using var lease = TavernLease.Enter();
        var data = TauriData.Current;
        CheckMutable(data);
        File.Delete(data.Exe);
        File.Delete(data.Metadata);
        File.Delete(data.DevMetadata);
        ActivityLog.Record(ActivityCategory.Install, L.Get("Versions.TT.Uninstall"), "TauriTavern");
    }
    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception e) { RuntimeLog.Warn(e.Message); }
    }
    private delegate void Reporter(InstallStage stage, string text, double percent = 0, long received = 0, long total = 0);
    private static async Task DownloadAsync(string url, string file, string name, Reporter report, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        using var client = ProxyHttpClient.Create();
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var dest = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        long total = response.Content.Headers.ContentLength ?? 0;
        byte[] buffer = new byte[131072];
        long last = 0;
        while (await source.ReadAsync(buffer, timeout.Token) is int n && n > 0)
        {
            await dest.WriteAsync(buffer.AsMemory(0, n), timeout.Token);
            if (dest.Position > 1024L * 1024 * 1024) throw new InvalidDataException(name);
            if (Environment.TickCount64 - last < 100 && dest.Position != total) continue;
            last = Environment.TickCount64;
            report(InstallStage.Downloading, name + " · " + ComponentInstaller.FormatSize(dest.Position), total > 0 ? 90d * dest.Position / total : 0, dest.Position, total);
        }
    }

    // The Windows package manager owns source validation, download and installer execution.
    private static async Task EnsureWebViewAsync(Reporter report, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        report(InstallStage.Preparing, L.Get("Versions.TT.WebInstall"));
        string manager = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
        if (!File.Exists(manager)) throw new IOException(L.Get("Versions.TT.NoWinGet"));
        var job = new ProcessStartInfo(manager)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { "install", "--id", "Microsoft.EdgeWebView2Runtime", "--exact", "--source", "winget", "--silent", "--disable-interactivity" }
        };
        using var process = new Process { StartInfo = job };
        process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) report(InstallStage.Downloading, e.Data); };
        process.Start();
        process.BeginOutputReadLine();
        var error = process.StandardError.ReadToEndAsync();
        // Once WinGet is installing, do not terminate it mid-transaction. Cancel before the TT download.
        await process.WaitForExitAsync();
        token.ThrowIfCancellationRequested();
        RuntimeProbe.Invalidate();
        if (RuntimeProbe.DetectWebView2() == null) throw new IOException(L.F("Versions.TT.WebError", process.ExitCode) + " " + await error);
    }
}
