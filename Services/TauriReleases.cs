using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AstraBrew_Launcher.Services;

internal static class TauriReleases
{
    internal const string Url = "https://api.github.com/repos/Darkatse/TauriTavern/releases?per_page=100";
    // Only use a mirror for an exact GitHub asset. The installer independently verifies the PE and SHA-256.
    internal static async Task<List<SourceTarget>> DownloadTargetsAsync(TauriRelease release, CancellationToken ct)
    {
        var targets = new List<SourceTarget>();
        if (TavernSource.PreferTauriMirror && release.HasDigest)
        {
            try
            {
                using var client = ProxyHttpClient.Create(TimeSpan.FromSeconds(6));
                using var doc = JsonDocument.Parse(await client.GetStringAsync(TavernSource.TauriMirrorApi, ct));
                if (release.MirrorAsset(doc.RootElement) is string url) targets.Add(new("GitCode", url));
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { RuntimeLog.Warn(e.Message); }
        }
        targets.AddRange(GithubAccel.Targets(release.Url));
        return targets;
    }
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static TauriCache? _cached;
    private static string CacheFile => Path.Combine(AppPaths.CacheRoot, "tauritavern-releases.json");
    private static string Arch => RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();

    internal static async Task<(List<TauriRelease> Items, string? Error)> GetAsync(bool force, CancellationToken ct)
    {
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            List<TauriRelease> items = new();
            try
            {
                if (_cached == null && File.Exists(CacheFile)) _cached = JsonSerializer.Deserialize(File.ReadAllText(CacheFile), TauriJson.Default.TauriCache);
                if (_cached != null) items = TauriRelease.Parse(_cached.Json, Arch);
            }
            catch (Exception e) { _cached = null; RuntimeLog.Warn(e.Message); }
            if (!force && items.Count > 0 && DateTimeOffset.UtcNow - _cached!.At < TimeSpan.FromMinutes(15)) return (items, null);
            string? error = null;
            foreach (var source in GithubAccel.Targets(Url))
            {
                try
                {
                    using var client = ProxyHttpClient.Create(TimeSpan.FromSeconds(20));
                    using var request = new HttpRequestMessage(HttpMethod.Get, source.Url);
                    if (_cached?.Source == source.Url && _cached.ETag != null && !force)
                        request.Headers.IfNoneMatch.ParseAdd(_cached.ETag);
                    using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
                    TauriCache next;
                    if (response.StatusCode == HttpStatusCode.NotModified && _cached != null) next = _cached with { At = DateTimeOffset.UtcNow };
                    else
                    {
                        response.EnsureSuccessStatusCode();
                        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        var parsed = TauriRelease.Parse(json, Arch);
                        if (parsed.Count == 0) throw new InvalidDataException(L.F("Versions.TT.NoAsset", Arch));
                        items = parsed;
                        next = new(DateTimeOffset.UtcNow, source.Url, response.Headers.ETag?.ToString(), json);
                    }
                    _cached = next;
                    try { TauriFiles.Write(CacheFile, JsonSerializer.Serialize(next, TauriJson.Default.TauriCache)); } catch (Exception e) { RuntimeLog.Warn(e.Message); }
                    return (items, null);
                }
                catch (Exception e) when (!ct.IsCancellationRequested) { error = e.Message; }
            }
            return (items, error);
        }
        finally { Gate.Release(); }
    }
}
