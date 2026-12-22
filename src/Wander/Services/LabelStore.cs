using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace Wander.Services;

[JsonSerializable(typeof(Dictionary<string, int>))]
internal sealed partial class LabelsJson : JsonSerializerContext { }

/// <summary>Color labels by path, saved in %APPDATA%\Wander\labels.json (nothing is written into the files themselves).</summary>
public static class LabelStore
{
    public static readonly (string Name, Color Color)[] Palette =
    {
        (Tr("None"), Colors.Transparent),
        (Tr("Red"), Color.FromRgb(0xE5, 0x48, 0x4D)),
        (Tr("Orange"), Color.FromRgb(0xF7, 0x6B, 0x15)),
        (Tr("Yellow"), Color.FromRgb(0xE5, 0xB8, 0x1F)),
        (Tr("Green"), Color.FromRgb(0x30, 0xA4, 0x6C)),
        (Tr("Blue"), Color.FromRgb(0x3E, 0x8B, 0xFF)),
        (Tr("Purple"), Color.FromRgb(0x8E, 0x4E, 0xC6)),
        (Tr("Gray"), Color.FromRgb(0x8B, 0x8D, 0x98)),
    };

    private static Dictionary<string, int>? _map;
    private static bool _unreadable;      // never write over labels that could not be read
    private static readonly object Gate = new();
    public static event Action? Changed;
    public static string FilePath => Path.Combine(Wander.Core.AppSettings.Dir, "labels.json");

    /// <summary>Replaces the file in use (tests).</summary>
    public static string? OverridePath;
    private static string File_ => OverridePath ?? FilePath;

    private static Dictionary<string, int> Map()
    {
        lock (Gate)
        {
            if (_map != null) return _map;
            var read = Wander.Core.SafeFile.Read(File_, t => JsonSerializer.Deserialize(t, LabelsJson.Default.DictionaryStringInt32), out var result);
            _unreadable = result == Wander.Core.SafeFile.Result.Locked;
            return _map = new Dictionary<string, int>(read ?? new(), StringComparer.OrdinalIgnoreCase);
        }
    }

    public static void Reset() { lock (Gate) _map = null; }

    public static int Get(string path)
    {
        var m = Map();
        if (m.Count == 0) return 0;
        lock (Gate) return m.TryGetValue(path, out var v) ? v : 0;
    }

    public static void Set(IEnumerable<string> paths, int label)
    {
        var m = Map();
        lock (Gate)
        {
            foreach (var p in paths)
            {
                if (label <= 0) m.Remove(p); else m[p] = Math.Min(label, Palette.Length - 1);
            }
        }
        Save();
        Changed?.Invoke();
    }

    /// <summary>Follows a renamed or moved item (and its content, if it is a folder).</summary>
    public static void Move(string from, string to)
    {
        var m = Map();
        if (m.Count == 0) return;
        bool any = false;
        lock (Gate)
        {
            string prefix = from.TrimEnd('\\') + "\\";
            foreach (var k in m.Keys.Where(k => string.Equals(k, from, StringComparison.OrdinalIgnoreCase) || k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                int v = m[k]; m.Remove(k);
                m[to + k.Substring(from.Length)] = v; any = true;
            }
        }
        if (any) { Save(); Changed?.Invoke(); }
    }

    private static void Save()
    {
        try
        {
            if (Wander.Core.AppSettings.ReadOnly && OverridePath == null || _unreadable) return;
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            Dictionary<string, int> copy;
            lock (Gate) copy = new(Map());
            Wander.Core.SafeFile.Write(File_, JsonSerializer.Serialize(copy, LabelsJson.Default.DictionaryStringInt32));
        }
        catch { }
    }
}
