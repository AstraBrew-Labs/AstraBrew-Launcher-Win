using System.Globalization;

namespace AstraBrewUpdater;

/// <summary>
/// 极简 TOML 读取：只要 <c>[ui]</c> 下的 <c>theme</c> / <c>scale</c> / <c>font</c>。
///
/// 不链接主工程的 <c>Services/Toml.cs</c>：那是完整实现，还带着主工程命名空间；
/// 更新器只读三个键，四十行自己解析更省事，也不会因为主程序改了内部结构而崩。
/// 解析失败一律当作「没有配置」——更新过程不能被一个只影响配色的文件挡住。
/// </summary>
internal sealed class MiniToml
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public static MiniToml Parse(string? text)
    {
        var result = new MiniToml();
        if (string.IsNullOrEmpty(text))
        {
            return result;
        }

        string section = string.Empty;

        foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            string line = StripComment(raw).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
                continue;
            }

            int eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            string key = line[..eq].Trim();
            string value = line[(eq + 1)..].Trim();

            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            {
                value = value[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
            }

            if (key.Length > 0)
            {
                result._values[section.Length == 0 ? key : section + "." + key] = value;
            }
        }

        return result;
    }

    public static MiniToml LoadDefault(string? root)
    {
        try
        {
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(roaming))
            {
                return new MiniToml();
            }

            string path = Path.Combine(root ?? Path.Combine(roaming, "AstraBrew Launcher"), "settings.toml");
            return File.Exists(path) ? Parse(File.ReadAllText(path)) : new MiniToml();
        }
        catch
        {
            return new MiniToml();
        }
    }

    public string? String(string section, string key) =>
        _values.TryGetValue(section + "." + key, out string? value) && value.Length > 0 ? value : null;

    public double? Number(string section, string key) =>
        _values.TryGetValue(section + "." + key, out string? value)
            && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                ? parsed
                : null;

    /// <summary>去掉行尾注释；引号里的 <c>#</c> 不算注释（路径里可能带）。</summary>
    private static string StripComment(string line)
    {
        bool inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            char c = line[i];

            if (c == '"' && (i == 0 || line[i - 1] != '\\'))
            {
                inQuotes = !inQuotes;
            }
            else if (c == '#' && !inQuotes)
            {
                return line[..i];
            }
        }

        return line;
    }
}
