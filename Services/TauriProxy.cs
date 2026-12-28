using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AstraBrew_Launcher.Services;

// TT's Rust HTTP pool ignores environment proxies. It reads request_proxy from the native
// profile at startup; the environment is for pnpm, Cargo and other child processes.
internal static class TauriProxy
{
    internal enum Result { Unchanged, Applied, Cleared, Automatic }

    internal static Result Apply(TauriData data, bool shared, ProcessStartInfo start)
    {
        var route = ProxyRoute.Resolve();
        // TT also accepts host:port, which isn't necessarily an absolute URI to .NET.
        string? address = null;
        if (route.UseProxy && !string.IsNullOrWhiteSpace(route.Address)) address = Validate(route.Address);
        else if (LauncherSettings.Proxy == ProxyModeSetting.Custom) address = Validate(LauncherSettings.CustomProxy);
        var result = SyncProfile(data, shared, address);
        SetEnvironment(start, address);
        return address == null && route.UseProxy ? Result.Automatic : result;
    }

    internal static void SetEnvironment(ProcessStartInfo start, string? address)
    {
        foreach (string key in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" })
            start.Environment.Remove(key);
        if (!string.IsNullOrWhiteSpace(address))
            start.Environment["HTTPS_PROXY"] = start.Environment["HTTP_PROXY"] = address;
    }

    private static string Validate(string value)
    {
        string address = value.Trim();
        bool bare = !address.Contains("://");
        if (bare)
        {
            int colon = address.LastIndexOf(':');
            if (colon <= 0 || !ushort.TryParse(address.AsSpan(colon + 1), out ushort port) || port == 0)
                throw new IOException(L.Get("Versions.TT.Proxy.Invalid"));
            address = "http://" + address;
        }
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host) ||
            uri.Scheme is not ("http" or "https" or "socks4" or "socks4a" or "socks5" or "socks5h") ||
            uri.AbsolutePath is not ("" or "/") || uri.Query != "" || uri.Fragment != "" || uri.Port == 0 ||
            address.AsSpan().IndexOfAny("\\\r\n\t ") >= 0 || address.EndsWith(':'))
            throw new IOException(L.Get("Versions.TT.Proxy.Invalid"));
        return address;
    }

    private static string Fingerprint(string address) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address)));

    private static void CheckFile(string path)
    {
        var file = new FileInfo(path);
        if (file.LinkTarget != null || Directory.Exists(path) || (file.Exists && file.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            throw new IOException(L.F("Versions.TT.Conflict", path));
    }

    private static Result SyncProfile(TauriData data, bool shared, string? address)
    {
        string profile = data.Data(shared);
        string user = Path.Combine(profile, "default-user");
        string path = Path.Combine(user, "tauritavern-settings.json");
        // Only clear a proxy we set, never an unrelated TT proxy imported or edited by the user.
        // Keep the ownership marker outside default-user and do not duplicate credentials in it.
        string marker = Path.Combine(profile, ".astrabrew-proxy");
        data.CheckParents(user);
        CheckFile(marker);
        string? previous = File.Exists(marker) ? File.ReadAllText(marker) : null;
        if (address == null && previous == null) return Result.Unchanged;
        CheckFile(path);
        try
        {
            string? original = File.Exists(path) ? File.ReadAllText(path, new UTF8Encoding(false, true)) : null;
            // TT 1.6.5 through 2.4 require updates.startup_popup even on a fresh profile.
            var root = JsonNode.Parse(original ?? """{"updates":{"startup_popup":{}}}""") as JsonObject ?? throw new JsonException();
            if (!root.ContainsKey("request_proxy")) root["request_proxy"] = new JsonObject();
            var proxy = root["request_proxy"] as JsonObject ?? throw new JsonException();
            string current = proxy["url"]?.GetValue<string>() ?? "";
            bool enabled = proxy["enabled"]?.GetValue<bool>() ?? false;
            if (address == null && previous != Fingerprint(current))
            {
                File.Delete(marker);
                return Result.Unchanged;
            }
            if (enabled != (address != null) || current != (address ?? ""))
            {
                // Leave bypass absent on first use so TT supplies its own LAN/loopback defaults.
                proxy["enabled"] = address != null;
                proxy["url"] = address ?? "";
                if (original != (File.Exists(path) ? File.ReadAllText(path) : null))
                    throw new IOException(L.F("Versions.TT.Conflict", path));
                WriteProfile(path, root.ToJsonString(), marker, previous, address);
            }
            if (address == null) File.Delete(marker);
            return address == null ? Result.Cleared : Result.Applied;
        }
        catch (UnauthorizedAccessException)
        {
            throw new IOException(L.F("Versions.TT.Conflict", path));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            // Do not forward parser errors containing potentially sensitive profile text to the log.
            throw new IOException(L.F("Versions.TT.Proxy.Profile", path));
        }
    }

    private static void WriteProfile(string path, string json, string marker, string? previous, string? address)
    {
        // Record ownership first: if that fails, don't leave an untracked proxy in the profile.
        string? next = address == null ? null : Fingerprint(address);
        bool changeMarker = next != null && next != previous;
        if (changeMarker) TauriFiles.Write(marker, next!);
        try { TauriFiles.Write(path, json); }
        catch when (changeMarker)
        {
            if (previous == null) File.Delete(marker);
            else TauriFiles.Write(marker, previous);
            throw;
        }
    }
}
