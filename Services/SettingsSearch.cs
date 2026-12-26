using System;
using System.Collections.Generic;
using System.Xml.Linq;

namespace AstraBrew_Launcher.Services;

internal static class SettingsSearch
{
    // 首次输入才索引原始 .resw；只保留设置行，不改应用语言或系统资源上下文。
    private static readonly Lazy<Dictionary<string, string>> Index = new(BuildIndex);

    private static Dictionary<string, string> BuildIndex()
    {
        var rows = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var tag in new[] { "zh-CN", "en-US" })
        {
            using var stream = typeof(SettingsSearch).Assembly.GetManifestResourceStream($"SettingsSearch.{tag}.xml");
            if (stream == null) continue;
            foreach (var entry in XElement.Load(stream).Elements("data"))
            {
                string? key = (string?)entry.Attribute("name");
                if (key?.StartsWith("Settings.Row.", StringComparison.Ordinal) != true) continue;
                if (entry.Element("value") is not { } text) continue;
                rows[key] = rows.TryGetValue(key, out string? previous) ? previous + "\n" + text.Value : text.Value;
            }
        }
        return rows;
    }

    internal static string Terms(string titleKey, string descriptionKey) =>
        $"{Index.Value.GetValueOrDefault(titleKey)} {Index.Value.GetValueOrDefault(descriptionKey)}";

    // 同时按两种语言的标题排序，不能让界面语言决定按 Enter 跳到哪一行。
    internal static int TitleRank(string query, string titleKey)
    {
        if (!Index.Value.TryGetValue(titleKey, out var titles)) return 0;
        int rank = 0;
        foreach (var title in titles.Split('\n'))
        {
            if (title.Equals(query, StringComparison.OrdinalIgnoreCase)) return 3;
            if (title.StartsWith(query, StringComparison.OrdinalIgnoreCase)) rank = 2;
            else if (rank == 0 && title.Contains(query, StringComparison.OrdinalIgnoreCase)) rank = 1;
        }
        return rank;
    }

    internal static bool Matches(string query, string? title, string? description, string alternate)
    {
        foreach (var term in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (title?.Contains(term, StringComparison.OrdinalIgnoreCase) != true &&
                description?.Contains(term, StringComparison.OrdinalIgnoreCase) != true &&
                !alternate.Contains(term, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}
