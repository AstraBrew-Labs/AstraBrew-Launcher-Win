using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AstraBrew_Launcher.Services
{
    /// <summary>
    /// 资源索引的磁盘缓存（L2）：把「解析结果」按文件落盘，重启后只要文件的
    /// (大小, 修改时间) 没变就直接复用，不再重读 38 MB 的 PNG 块链。
    ///
    /// 为什么不用 <see cref="AppPaths.CacheRoot"/>：那个在 %Temp%，会被磁盘清理带走，
    /// 而「重启后第一次进页面也要快」恰恰依赖它跨重启存活。这里放 %LocalAppData%，
    /// 只存可重建的派生数据，删掉不影响任何功能。
    ///
    /// 只缓存角色卡与世界书（体积与解析成本的大头）。对话随时在变、预设很小，
    /// 缓存它们收益不抵复杂度。
    /// </summary>
    internal static class LibraryIndex
    {
        /// <summary>解析逻辑或字段含义变了就 +1：整份旧缓存作废，重新扫一次。</summary>
        private const int Schema = 1;

        /// <summary>超过这个大小就别写：异常数据不该把缓存目录撑爆。</summary>
        private const long MaxBytes = 16L * 1024 * 1024;

        public static string Root => Path.Combine(AppPaths.LocalRoot, "cache", "library");

        // ==================== 角色卡 ====================

        public static Dictionary<string, CharacterIndexEntry>? LoadCharacters(string userRoot)
        {
            CharacterIndexFile? file = ReadCharacterFile(userRoot);

            if (file is null)
            {
                return null;
            }

            var map = new Dictionary<string, CharacterIndexEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (CharacterIndexEntry entry in file.Entries)
            {
                if (entry.Data is not null)
                {
                    map[entry.Path] = entry;
                }
            }

            return map;
        }

        public static void SaveCharacters(string userRoot, IEnumerable<CharacterCard> cards, LibraryLoadContext context)
        {
            var file = new CharacterIndexFile
            {
                Schema = Schema,
                Root = userRoot,
                Language = context.Language,
                BuiltTicks = DateTime.UtcNow.Ticks,
            };

            foreach (CharacterCard card in cards)
            {
                file.Entries.Add(new CharacterIndexEntry
                {
                    Path = card.FullPath,
                    Size = card.Bytes,
                    Ticks = card.Modified.Ticks,
                    Data = card,
                });
            }

            Write(context, PathFor(userRoot, "characters.json"), JsonSerializer.SerializeToUtf8Bytes(file, LibraryIndexJsonContext.Default.CharacterIndexFile));
        }

        // ==================== 世界书 ====================

        public static Dictionary<string, WorldIndexEntry>? LoadWorlds(string userRoot)
        {
            WorldIndexFile? file = ReadWorldFile(userRoot);

            if (file is null)
            {
                return null;
            }

            var map = new Dictionary<string, WorldIndexEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (WorldIndexEntry entry in file.Entries)
            {
                if (entry.Data is not null)
                {
                    map[entry.Path] = entry;
                }
            }

            return map;
        }

        public static void SaveWorlds(string userRoot, IEnumerable<WorldBook> books, LibraryLoadContext context)
        {
            var file = new WorldIndexFile
            {
                Schema = Schema,
                Root = userRoot,
                Language = context.Language,
                BuiltTicks = DateTime.UtcNow.Ticks,
            };

            foreach (WorldBook book in books)
            {
                file.Entries.Add(new WorldIndexEntry
                {
                    Path = book.FullPath,
                    Size = book.Bytes,
                    Ticks = book.Modified.Ticks,
                    Data = book,
                });
            }

            Write(context, PathFor(userRoot, "worlds.json"), JsonSerializer.SerializeToUtf8Bytes(file, LibraryIndexJsonContext.Default.WorldIndexFile));
        }

        // ==================== 读 ====================

        private static CharacterIndexFile? ReadCharacterFile(string userRoot)
        {
            try
            {
                string path = PathFor(userRoot, "characters.json");

                if (!File.Exists(path))
                {
                    return null;
                }

                CharacterIndexFile? file = JsonSerializer.Deserialize(
                    File.ReadAllBytes(path),
                    LibraryIndexJsonContext.Default.CharacterIndexFile);

                return IsUsable(file?.Schema, file?.Root, file?.Language, userRoot) ? file : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                return null;
            }
        }

        private static WorldIndexFile? ReadWorldFile(string userRoot)
        {
            try
            {
                string path = PathFor(userRoot, "worlds.json");

                if (!File.Exists(path))
                {
                    return null;
                }

                WorldIndexFile? file = JsonSerializer.Deserialize(
                    File.ReadAllBytes(path),
                    LibraryIndexJsonContext.Default.WorldIndexFile);

                return IsUsable(file?.Schema, file?.Root, file?.Language, userRoot) ? file : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                return null;
            }
        }

        /// <summary>
        /// 版本 / 根目录 / 语言任一不符就当缓存不存在。
        /// 语言也算进去是因为部分字段是解析期就按当时语言拼好的字符串（条目关键词、格式名等）。
        /// </summary>
        private static bool IsUsable(int? schema, string? root, string? language, string userRoot)
            => schema == Schema
                && root is not null
                && string.Equals(root, userRoot, StringComparison.OrdinalIgnoreCase)
                && string.Equals(language, L.CurrentTag, StringComparison.OrdinalIgnoreCase);

        // ==================== 写 ====================

        private static string PathFor(string userRoot, string name)
        {
            // 按数据根分目录：换实例不会串数据，也避开路径里的非法字符
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(userRoot.ToUpperInvariant()));
            string key = Convert.ToHexString(hash)[..16];

            return Path.Combine(Root, key, name);
        }

        private static void Write(LibraryLoadContext context, string path, byte[] bytes)
        {
            try
            {
                if (bytes.Length > MaxBytes)
                {
                    RuntimeLog.Info($"res.index skip reason=too-large bytes={bytes.Length}");
                    return;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);

                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllBytes(temp, bytes);
                    LibraryCache.Commit(context, () => File.Move(temp, path, overwrite: true));
                }
                finally { File.Delete(temp); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // 写不进去只是下次还得重扫，不影响功能
                RuntimeLog.Info($"res.index skip reason={ex.GetType().Name}");
            }
        }

        /// <summary>清掉不属于当前根目录的旧索引（换实例、换数据位置留下的）。</summary>
        public static void Maintain(string userRoot)
        {
            try
            {
                if (!Directory.Exists(Root))
                {
                    return;
                }

                string keep = Path.GetDirectoryName(PathFor(userRoot, "x"))!;

                foreach (string dir in Directory.GetDirectories(Root))
                {
                    if (!string.Equals(dir, keep, StringComparison.OrdinalIgnoreCase))
                    {
                        Directory.Delete(dir, recursive: true);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 清理失败不影响功能
            }
        }
    }

    internal sealed class CharacterIndexFile
    {
        public int Schema { get; set; }

        public string Root { get; set; } = string.Empty;

        public string Language { get; set; } = string.Empty;

        public long BuiltTicks { get; set; }

        public List<CharacterIndexEntry> Entries { get; set; } = new();
    }

    internal sealed class CharacterIndexEntry
    {
        public string Path { get; set; } = string.Empty;

        public long Size { get; set; }

        public long Ticks { get; set; }

        public CharacterCard? Data { get; set; }
    }

    internal sealed class WorldIndexFile
    {
        public int Schema { get; set; }

        public string Root { get; set; } = string.Empty;

        public string Language { get; set; } = string.Empty;

        public long BuiltTicks { get; set; }

        public List<WorldIndexEntry> Entries { get; set; } = new();
    }

    internal sealed class WorldIndexEntry
    {
        public string Path { get; set; } = string.Empty;

        public long Size { get; set; }

        public long Ticks { get; set; }

        public WorldBook? Data { get; set; }
    }

    [JsonSourceGenerationOptions(WriteIndented = false)]
    [JsonSerializable(typeof(CharacterIndexFile))]
    [JsonSerializable(typeof(WorldIndexFile))]
    internal partial class LibraryIndexJsonContext : JsonSerializerContext;
}
