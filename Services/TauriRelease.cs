using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;

namespace AstraBrew_Launcher.Services;

public enum TavernEngine { SillyTavern, TauriTavern }

public readonly record struct TavernCapabilities(TavernEngine Engine, bool Development = false)
{
    public bool NativeDesktop => Engine == TavernEngine.TauriTavern;
    public bool UsesNode => !NativeDesktop || Development;
    public bool UsesServer => !NativeDesktop;
    public bool UsesPm2 => !NativeDesktop;
    public bool RequiresWebView2 => NativeDesktop;
    public bool SupportsBrowser => !NativeDesktop;
    public bool SupportsPort => UsesServer;
    public bool SupportsSystemExtensions => !NativeDesktop;
    public bool RuntimeReady(bool node, bool npm, bool webView, bool devTools = false) =>
        NativeDesktop ? webView && (!Development || (node && devTools)) : node && npm;
}

internal sealed record TauriRelease(string Tag, string Version, bool Canary, DateTimeOffset Published,
    string Notes, long Id, DateTimeOffset Updated, string Name, long Size, string Digest, string Arch)
{
    internal string Url => $"{TavernSource.TauriGithub}/releases/download/{Tag}/{Name}";
    internal string Label => Canary ? $"Canary · {Version}" : "v" + Version;
    internal bool SameBuild(TauriRelease other) => Id == other.Id && Updated == other.Updated && Digest == other.Digest;

    internal string? MirrorAsset(JsonElement releases)
    {
        if (!HasDigest) return null;
        foreach (var item in releases.EnumerateArray())
        {
            if (!item.TryGetProperty("tag_name", out var tag) || tag.GetString() != Tag ||
                !item.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;
            foreach (var asset in assets.EnumerateArray())
            {
                if (!asset.TryGetProperty("type", out var type) || type.GetString() != "attach" ||
                    !asset.TryGetProperty("name", out var name) || name.GetString() != Name ||
                    !asset.TryGetProperty("size", out var size) || !size.TryGetInt64(out var n) || n != Size ||
                    !asset.TryGetProperty("digest", out var digest) || !string.Equals(digest.GetString(), Digest, StringComparison.OrdinalIgnoreCase) ||
                    !asset.TryGetProperty("browser_download_url", out var url)) continue;
                string? link = url.GetString();
                if (link?.StartsWith(TavernSource.TauriGitCode + "/releases/download/", StringComparison.Ordinal) == true) return link;
            }
        }
        return null;
    }

    internal static List<TauriRelease> Parse(string json, string architecture)
    {
        using var doc = JsonDocument.Parse(json);
        var items = new List<TauriRelease>();
        static string Text(JsonElement item, string key) => item.TryGetProperty(key, out var v) ? v.GetString() ?? "" : "";
        static bool Flag(JsonElement item, string key) => item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            string tag = Text(r, "tag_name");
            bool canary = tag == "Canary";
            if (Flag(r, "draft") || !r.TryGetProperty("assets", out var files)) continue;
            if (!canary && (Flag(r, "prerelease") || !Regex.IsMatch(tag, @"^v\d+\.\d+\.\d+\z") ||
                !System.Version.TryParse(tag[1..], out var v) || v < new Version(1, 6, 5))) continue;
            foreach (var file in files.EnumerateArray())
            {
                string name = Text(file, "name");
                var m = Regex.Match(name, @"^TauriTavern-(?:(?<build>\d+\.\d+\.\d+|\d{8}-canary)-)?windows-(?<arch>x64|arm64|x86)-portable\.exe\z");
                if (!m.Success || m.Groups["arch"].Value != architecture) continue;
                string build = m.Groups["build"].Value;
                if (build.Length > 0 && !(canary ? build.EndsWith("-canary", StringComparison.Ordinal) : build == tag[1..])) continue;
                if (!file.TryGetProperty("id", out var id) || !id.TryGetInt64(out var assetId) || assetId <= 0 || !file.TryGetProperty("size", out var size) || size.GetInt64() <= 0) continue;
                DateTimeOffset.TryParse(Text(file, "updated_at"), out var updated);
                DateTimeOffset.TryParse(Text(r, "published_at"), out var published);
                // GitHub keeps the original publication date when the rolling Canary asset is replaced.
                if (canary && updated != default) published = updated;
                string version = canary ? (build.Length > 0 ? build[..8] : updated.ToString("yyyyMMdd")) : tag[1..];
                items.Add(new(tag, version, canary, published, Text(r, "body"), assetId, updated, name,
                    size.GetInt64(), Text(file, "digest").ToLowerInvariant(), architecture));
                break;
            }
        }
        return items.OrderBy(x => x.Canary).ThenByDescending(x => x.Canary ? null : new Version(x.Version)).ToList();
    }

    internal bool HasDigest => Digest != null && Regex.IsMatch(Digest, @"^sha256:[a-f0-9]{64}\z");
    internal bool Verify(string path)
    {
        using var stream = File.OpenRead(path);
        if (!HasDigest || Size != stream.Length || !Digest.Equals("sha256:" + Convert.ToHexString(SHA256.HashData(stream)), StringComparison.OrdinalIgnoreCase)) return false;
        stream.Position = 0;
        using var pe = new PEReader(stream);
        return pe.PEHeaders.IsExe && pe.PEHeaders.CoffHeader.Machine == (Arch switch
        {
            "x64" => Machine.Amd64,
            "arm64" => Machine.Arm64,
            "x86" => Machine.I386,
            _ => Machine.Unknown
        });
    }
}

internal sealed record TauriInstallation(TauriRelease Release, DateTimeOffset InstalledAt);

internal sealed record TauriCheckout(string Commit, DateTimeOffset InstalledAt)
{
    internal static bool Valid(string? commit) => commit != null && Regex.IsMatch(commit, @"^[a-f0-9]{40}\z");
    internal string Label => "dev · " + Commit[..8];
    // pnpm creates absolute junctions. Keep the replaceable checkout out of cross-volume data migrations.
    internal static string Cache => Path.Combine(AppPaths.LocalRoot, "tt-dev");
    internal string DirectoryPath => Valid(Commit) ? Path.Combine(Cache, Commit[..16]) : throw new InvalidDataException();
}

internal sealed record TauriOwner(int Pid, long Started, string Path, bool Shared);
internal sealed record TauriCache(DateTimeOffset At, string Source, string? ETag, string Json);
internal sealed record TauriConfig(int version, string data_root);

[JsonSerializable(typeof(TauriInstallation))]
[JsonSerializable(typeof(TauriCheckout))]
[JsonSerializable(typeof(TauriOwner))]
[JsonSerializable(typeof(TauriCache))]
[JsonSerializable(typeof(TauriConfig))]
internal partial class TauriJson : JsonSerializerContext { }

internal static class TauriFiles
{
    internal static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N");
        try { File.WriteAllText(temp, text); File.Move(temp, path, true); }
        finally { File.Delete(temp); }
    }

    // Staging lives on the destination volume. Never replace the app directory (logs, grants, config).
    internal static void Commit(string staged, string exe, string metadata, string json, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string previous = staged + ".old";
        bool replacing = File.Exists(exe);
        if (replacing) File.Replace(staged, exe, previous);
        else File.Move(staged, exe);
        try { Write(metadata, json); }
        catch
        {
            if (replacing) File.Move(previous, exe, true);
            else File.Delete(exe);
            throw;
        }
        if (replacing) try { File.Delete(previous); } catch (IOException) { }
    }
}
