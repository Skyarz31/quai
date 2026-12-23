using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Wander.Core;

/// <summary>
/// Two Wander windows are two programs with the same settings file. Each setting one of them changed is kept; when both changed the same one,
/// the last to save wins, except in lists and tables (favorites, sort of each folder), where the changes of both are applied.
/// </summary>
internal static class SettingsMerge
{
    /// <param name="before">The file as this window knew it.</param>
    /// <param name="mine">The settings of this window.</param>
    /// <param name="theirs">The file now.</param>
    /// <returns>Null when the file cannot be understood.</returns>
    public static AppSettings? Merge(string before, string mine, string theirs)
    {
        try
        {
            JsonObject b = Read(before), m = Read(mine), t = Read(theirs), r = new();
            foreach (var name in m.Select(p => p.Key).Union(t.Select(p => p.Key)))
                if (Pick(name, b[name], m[name], t[name]) is { } v) r[name] = v.DeepClone();
            var merged = r.Deserialize(SettingsJson.Default.AppSettings);
            if (merged != null) SettingsRepair.Fix(merged);
            return merged;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException) { return null; }
    }

    /// <summary>Through the class, so that an older file has every setting, with its default value.</summary>
    private static JsonObject Read(string text) =>
        JsonSerializer.SerializeToNode(JsonSerializer.Deserialize(text, SettingsJson.Default.AppSettings)!, SettingsJson.Default.AppSettings)!.AsObject();

    private static JsonNode? Pick(string name, JsonNode? before, JsonNode? mine, JsonNode? theirs)
    {
        if (JsonNode.DeepEquals(mine, before)) return theirs;
        if (JsonNode.DeepEquals(theirs, before)) return mine;
        if (name == nameof(AppSettings.Tabs)) return mine;         // the tabs of one window, not a mixture
        if (before is JsonObject bo && mine is JsonObject mo && theirs is JsonObject to)
        {
            var r = new JsonObject();
            foreach (var key in mo.Select(p => p.Key).Union(to.Select(p => p.Key)))
            {
                var v = Pick("", bo[key], mo[key], to[key]);
                if (v != null) r[key] = v.DeepClone();
            }
            return r;
        }
        if (before is JsonArray ba && mine is JsonArray ma && theirs is JsonArray ta && Texts(ba) is { } bs && Texts(ma) is { } ms && Texts(ta) is { } ts)
        {
            var r = ms.Where(x => ts.Contains(x) || !bs.Contains(x)).Concat(ts.Where(x => !bs.Contains(x) && !ms.Contains(x)));
            return new JsonArray(r.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
        }
        return mine;
    }

    private static List<string>? Texts(JsonArray a) => a.All(x => x is JsonValue v && v.TryGetValue(out string? _)) ? a.Select(x => x!.GetValue<string>()).ToList() : null;

    public static void Copy(AppSettings from, AppSettings to)
    {
        foreach (var p in typeof(AppSettings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            if (p.CanRead && p.CanWrite) p.SetValue(to, p.GetValue(from));
    }
}
