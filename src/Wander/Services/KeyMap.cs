using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;

namespace Wander.Services;

[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class KeyMapJson : JsonSerializerContext { }

/// <summary>
/// Optional custom shortcuts: <c>%APPDATA%\Wander\keys.json</c> maps a command name (the English title shown in the palette)
/// to a gesture such as "Ctrl+Shift+K". Built-in shortcuts keep working; a custom one takes precedence when it collides.
/// </summary>
public sealed class KeyMap
{
    private readonly Dictionary<(ModifierKeys, Key), string> _map = new();
    public static string FilePath => Path.Combine(Wander.Core.AppSettings.Dir, "keys.json");
    public int Count => _map.Count;
    /// <summary>The user's shortcuts, as written in the file ("Ctrl+Shift+K").</summary>
    public System.Collections.Generic.IEnumerable<(string Command, string Gesture)> All => _gestures;
    private readonly List<(string, string)> _gestures = new();

    public static KeyMap Load(string? file = null)
    {
        var km = new KeyMap();
        try
        {
            file ??= FilePath;
            if (!File.Exists(file)) return km;
            var raw = JsonSerializer.Deserialize(File.ReadAllText(file), KeyMapJson.Default.DictionaryStringString) ?? new();
            foreach (var (command, gesture) in raw)
                if (TryParse(gesture, out var mods, out var key)) { km._map[(mods, key)] = command; km._gestures.Add((command, gesture)); }
        }
        catch { }
        return km;
    }

    public static bool TryParse(string gesture, out ModifierKeys mods, out Key key)
    {
        mods = ModifierKeys.None; key = Key.None;
        var parts = gesture.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= ModifierKeys.Control; break;
                case "shift": mods |= ModifierKeys.Shift; break;
                case "alt": mods |= ModifierKeys.Alt; break;
                case "win" or "windows": mods |= ModifierKeys.Windows; break;
                default: return false;
            }
        }
        string k = parts[^1];
        if (k.Length == 1 && char.IsDigit(k[0])) k = "D" + k;
        return Enum.TryParse(k, true, out key) && key != Key.None;
    }

    public bool TryMatch(ModifierKeys mods, Key key, out string command) => _map.TryGetValue((mods, key), out command!);

    /// <summary>Creates a commented-out starting file the first time, so "Customize shortcuts" has something to edit.</summary>
    public static void EnsureTemplate()
    {
        try
        {
            if (File.Exists(FilePath)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, "{\n  \"Rename in bulk\": \"Ctrl+Shift+B\",\n  \"Analyze disk usage…\": \"Ctrl+Shift+D\"\n}\n");
        }
        catch { }
    }
}
