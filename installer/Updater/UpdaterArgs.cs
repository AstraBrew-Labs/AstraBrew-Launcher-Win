using System.Globalization;
using System.Text.RegularExpressions;

namespace AstraBrewUpdater;

internal enum UpdateMode
{
    Portable,
    Installer,
    Migrate,
}

/// <summary>
/// 命令行参数。全部按「不可信输入」对待：启动器与更新器是两个进程，
/// 中间还隔着一次进程退出，任何一项都可能是旧版本按旧约定传的。
/// </summary>
internal sealed partial class UpdaterArgs
{
    public const int CurrentProtocol = 1;

    public int Protocol { get; private init; }

    public int Pid { get; private init; }

    public UpdateMode Mode { get; private init; }

    public string Source { get; private init; } = string.Empty;
    public string Destination { get; private init; } = string.Empty;
    public string Handoff { get; private init; } = string.Empty;

    public string Package { get; private init; } = string.Empty;

    public string Target { get; private init; } = string.Empty;

    public string Exe { get; private init; } = string.Empty;

    public string Staging { get; private init; } = string.Empty;

    public string Version { get; private init; } = string.Empty;

    public bool Chinese { get; private init; }

    public string? LogPath { get; private init; }

    public bool Probe { get; private init; }

    public static bool TryParse(string[] argv, out UpdaterArgs args, out string error)
    {
        args = null!;
        error = string.Empty;

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < argv.Length; i++)
        {
            string token = argv[i];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            string key = token[2..];
            if (key.Length == 0)
            {
                continue;
            }

            // 「--probe」这类开关没有值
            if (i + 1 >= argv.Length || argv[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                flags.Add(key);
                continue;
            }

            map[key] = argv[++i];
        }

        if (!int.TryParse(Get(map, "protocol"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int protocol))
        {
            error = "missing --protocol";
            return false;
        }

        if (protocol != CurrentProtocol)
        {
            error = $"unsupported protocol {protocol}";
            return false;
        }

        bool probe = flags.Contains("probe");
        if (probe)
        {
            args = new UpdaterArgs { Protocol = protocol, Probe = true };
            return true;
        }

        if (!int.TryParse(Get(map, "pid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) || pid <= 0)
        {
            error = "missing or invalid --pid";
            return false;
        }

        string modeText = Get(map, "mode");
        UpdateMode mode = modeText.ToLowerInvariant() switch
        {
            "portable" => UpdateMode.Portable,
            "installer" => UpdateMode.Installer,
            "migrate" => UpdateMode.Migrate,
            _ => (UpdateMode)(-1),
        };

        if (mode is not (UpdateMode.Portable or UpdateMode.Installer or UpdateMode.Migrate))
        {
            error = $"invalid --mode '{modeText}'";
            return false;
        }

        string package = Get(map, "package");
        string target = Get(map, "target").TrimEnd(Path.DirectorySeparatorChar);
        string exe = Get(map, "exe");

        string source = Get(map, "source"), destination = Get(map, "destination"), handoff = Get(map, "handoff");
        if (mode == UpdateMode.Migrate)
        {
            // 用其它管理员账号授权会写错 HKCU；拒绝交接，原启动器继续运行。
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            if (identity.User?.Value != Get(map, "user") || !Guid.TryParseExact(handoff, "N", out _) ||
                !Path.IsPathFullyQualified(source) || !Path.IsPathFullyQualified(destination) ||
                !Directory.Exists(source) || !Directory.Exists(destination) ||
                Path.GetFullPath(source).Equals(Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            {
                error = "invalid migration handoff, paths or user";
                return false;
            }
        }
        else if (!TryAbsoluteFile(package, out package))
        {
            error = $"package not found: '{package}'";
            return false;
        }

        if (!TryAbsoluteDirectory(target, out target))
        {
            error = $"target not found: '{target}'";
            return false;
        }

        if (!TryAbsoluteFile(exe, out exe))
        {
            error = $"exe not found: '{exe}'";
            return false;
        }

        // exe 必须就在 target 里：否则「换目录」和「启动新版本」会指向两个地方
        if (!string.Equals(
                Path.GetDirectoryName(exe)?.TrimEnd(Path.DirectorySeparatorChar),
                target,
                StringComparison.OrdinalIgnoreCase))
        {
            error = "--exe must live in --target";
            return false;
        }

        if (mode == UpdateMode.Portable && !package.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            error = "portable mode needs a .zip";
            return false;
        }

        if (mode == UpdateMode.Installer
            && !package.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && !package.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
        {
            error = "installer mode needs a .exe or .msi";
            return false;
        }

        // 暂存目录不接受外部指定：它就是程序目录旁边那个 .new，传错会导致「换了别处的目录」
        string staging = Path.Combine(
            Path.GetDirectoryName(target) ?? target,
            Path.GetFileName(target) + ".new");

        string version = Get(map, "version");
        if (version.Length > 40 || !VersionPattern().IsMatch(version))
        {
            version = string.Empty;
        }

        string lang = Get(map, "lang");
        string? logPath = map.TryGetValue("log", out string? custom) && custom.Length > 0 ? custom : null;

        args = new UpdaterArgs
        {
            Protocol = protocol,
            Pid = pid,
            Mode = mode,
            Source = source, Destination = destination, Handoff = handoff,
            Package = package,
            Target = target,
            Exe = exe,
            Staging = staging,
            Version = version,
            Chinese = !lang.Equals("en-US", StringComparison.OrdinalIgnoreCase),
            LogPath = logPath,
        };

        return true;
    }

    private static string Get(Dictionary<string, string> map, string key) =>
        map.TryGetValue(key, out string? value) ? value : string.Empty;

    private static bool TryAbsoluteFile(string value, out string full)
    {
        full = value;
        try
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            full = Path.GetFullPath(value);
            return File.Exists(full);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryAbsoluteDirectory(string value, out string full)
    {
        full = value;
        try
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            full = Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar);
            return Directory.Exists(full);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>版本号只用来显示，限制字符集免得把奇怪的东西画到窗口上。</summary>
    [GeneratedRegex(@"^[0-9A-Za-z.\-+_ ()]{0,40}$")]
    private static partial Regex VersionPattern();
}
