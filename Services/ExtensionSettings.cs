using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace AstraBrew_Launcher.Services;

// One profile, one validated edit range. Never serialize the entire settings document, or
// match a plugin's own nested disabledExtensions property instead of the host's array.
internal sealed class ExtensionSettings
{
    private readonly TavernInstance _instance;
    private readonly string _path;
    private readonly byte[] _original;
    private int _start = -1, _end;
    private string _prefix = "", _suffix = "";
    private byte[]? _written;
    private bool _changed;
    internal bool Exists { get; }
    internal List<string> Names { get; } = new();

    internal static ExtensionSettings Read(TavernInstance instance) => new(instance);
    private static IOException Invalid() => new(L.Get("ExtS.SaveFail.NoStruct"));

    private ExtensionSettings(TavernInstance instance)
    {
        _instance = instance;
        _path = TavernExtensions.SettingsPath(instance);
        SharedTavernData.Current.CheckParents(Path.GetDirectoryName(_path)!);
        if (new FileInfo(_path).LinkTarget != null || Directory.Exists(_path))
            throw new IOException(L.F("Versions.TT.Conflict", _path));
        Exists = File.Exists(_path);
        _original = Exists ? File.ReadAllBytes(_path) : [];
        if (!Exists) return;

        int bom = _original.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        var reader = new Utf8JsonReader(_original.AsSpan(bom), new JsonReaderOptions
        {
            AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip,
        });
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw Invalid();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (!reader.ValueTextEquals("extension_settings")) { reader.Skip(); continue; }
            if (_start >= 0 || !reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw Invalid();
            int insert = bom + (int)reader.BytesConsumed;
            bool empty = true;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                empty = false;
                if (!reader.ValueTextEquals("disabledExtensions")) { reader.Skip(); continue; }
                if (_start >= 0 || !reader.Read() || reader.TokenType != JsonTokenType.StartArray) throw Invalid();
                _start = bom + (int)reader.TokenStartIndex;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.String) throw Invalid();
                    Names.Add(reader.GetString()!);
                }
                _end = bom + (int)reader.BytesConsumed;
            }
            if (_start < 0)
            {
                _start = _end = insert;
                _prefix = "\"disabledExtensions\":";
                _suffix = empty ? "" : ",";
            }
        }
        if (reader.TokenType != JsonTokenType.EndObject || reader.Read()) throw Invalid();
    }

    internal void Set(string folder, bool enabled, bool thirdParty = true)
    {
        string id = thirdParty ? "third-party/" + folder : folder;
        bool Matches(string name) => name.Equals(id, StringComparison.OrdinalIgnoreCase) ||
            (!_instance.IsTauri && name.Equals(folder, StringComparison.OrdinalIgnoreCase));
        if (enabled && !Names.Exists(Matches)) return;
        if (!enabled && Names.Contains(id) && Names.Count(Matches) == 1) return;
        if (!Exists) throw new IOException(L.F("Ext.Bridge.Initialize", _instance.DisplayLabel));
        if (_start < 0) throw Invalid();
        Names.RemoveAll(Matches);
        if (!enabled) Names.Add(id);
        _changed = true;
    }

    internal void Save()
    {
        if (!_changed) return;
        var replacement = Encoding.UTF8.GetBytes(_prefix + "[" + string.Join(", ", Names.Select(name =>
            "\"" + JsonEncodedText.Encode(name).ToString() + "\"")) + "]" + _suffix);
        byte[] updated = [.. _original.AsSpan(0, _start), .. replacement, .. _original.AsSpan(_end)];
        Replace(_original, updated);
        _written = updated;
    }

    internal void Restore()
    {
        if (_written != null) Replace(_written, _original);
    }

    private void Replace(byte[] expected, byte[] bytes)
    {
        string stage = _path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(stage, bytes);
            if (!File.ReadAllBytes(_path).AsSpan().SequenceEqual(expected))
                throw new IOException(L.Get("Ext.Bridge.Changed"));
            File.Move(stage, _path, true);
        }
        finally { File.Delete(stage); }
    }
}
