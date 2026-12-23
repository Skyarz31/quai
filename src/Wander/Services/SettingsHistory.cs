using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// Saved copies of the settings and the color labels, one a day at most, made by themselves just before the settings change
/// (<c>backups</c> folder next to the settings). Settings › Check-up lists them and puts one back. The <see cref="Max"/> latest are kept.
/// </summary>
internal static class SettingsHistory
{
    public const int Max = 14;
    internal static string? DirForTests;
    public static string Dir => DirForTests ?? Path.Combine(AppSettings.Dir, "backups");

    public sealed record Copy(string File, DateTime When, int Favorites, int Labels);

    /// <summary>What belongs to this moment or to Windows, not to the user's choices: never put back.</summary>
    private static readonly string[] Now =
    {
        nameof(AppSettings.Tabs), nameof(AppSettings.ActiveTab), nameof(AppSettings.RightPath), nameof(AppSettings.DualPane), nameof(AppSettings.Maximized),
        nameof(AppSettings.Left), nameof(AppSettings.Top), nameof(AppSettings.Width), nameof(AppSettings.Height), nameof(AppSettings.SavedLeft), nameof(AppSettings.SavedTop),
        nameof(AppSettings.DefaultHandler), nameof(AppSettings.SetupSeen), nameof(AppSettings.LastUpdateCheck), nameof(AppSettings.KnownLatest),
        nameof(AppSettings.AnnouncedUpdate), nameof(AppSettings.HiddenUpdate), nameof(AppSettings.CompanionReminder), nameof(AppSettings.LastRunVersion),
    };

    /// <summary>Called before the settings file is replaced: keeps <paramref name="settings"/>, its present text, unless today already has its copy.</summary>
    public static void KeepDaily(string settings)
    {
        try
        {
            if (settings.Length == 0 || Files() is [var last, ..] && last.When.Date >= DateTime.Today) return;
            Write(settings, DateTime.Now);
        }
        catch (Exception ex) { ErrorLog.Add("the saved copy of the settings could not be made", ex); }      // never in the way of the save itself
    }

    /// <summary>A copy of the settings as they are now.</summary>
    public static void KeepNow() => Write(JsonSerializer.Serialize(AppSettings.Current, SettingsJson.Default.AppSettings), DateTime.Now);

    internal static void Write(string settings, DateTime when)
    {
        if (Text(settings) is not { } text) return;
        Directory.CreateDirectory(Dir);
        string name = Path.Combine(Dir, when.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) + ".json");
        SafeFile.Write(name, text);
        foreach (var old in Files().Skip(Max)) try { File.Delete(old.File); } catch { }
        try { File.Delete(name + ".bak"); } catch { }
    }

    /// <summary>The settings, favorites and color labels in one file, to keep elsewhere or take to another PC. Neither the tabs nor the folders last opened.</summary>
    public static void Export(string file)
    {
        var s = JsonNode.Parse(JsonSerializer.Serialize(AppSettings.Current, SettingsJson.Default.AppSettings))!.AsObject();
        foreach (var n in Now.Concat(Private)) s.Remove(n);
        File.WriteAllText(file, Text(s.ToJsonString())!);
    }

    /// <summary>What says where the user goes: not in a file that may be given to somebody.</summary>
    private static readonly string[] Private = { nameof(AppSettings.VisitedFolders), nameof(AppSettings.DialogFolders), nameof(AppSettings.RunHistory), nameof(AppSettings.FolderSorts) };

    private static string? Text(string settings)
    {
        if (JsonNode.Parse(settings) is not JsonObject s) return null;
        var labels = JsonSerializer.SerializeToNode(LabelStore.All(), LabelsJson.Default.DictionaryStringInt32);
        return new JsonObject { ["Settings"] = s, ["Labels"] = labels }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static List<(string File, DateTime When)> Files()
    {
        var l = new List<(string, DateTime)>();
        if (!Directory.Exists(Dir)) return l;
        foreach (var f in Directory.GetFiles(Dir, "*.json"))
            if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)) l.Add((f, when));
        return l.OrderByDescending(x => x.Item2).ToList();
    }

    /// <summary>The copies that can be read, latest first.</summary>
    public static List<Copy> List()
    {
        var l = new List<Copy>();
        try
        {
            foreach (var (f, when) in Files())
                if (Read(f) is { } c) l.Add(new Copy(f, when, c.Settings.Favorites.Count, c.Labels.Count));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return l;
    }

    private static (AppSettings Settings, Dictionary<string, int> Labels, HashSet<string> Has)? Read(string file)
    {
        try
        {
            if (new FileInfo(file).Length > 50_000_000 || JsonNode.Parse(File.ReadAllText(file)) is not JsonObject o || o["Settings"] is not JsonObject s || SettingsRepair.Read(s.ToJsonString()) is not { } settings) return null;
            SettingsRepair.Fix(settings);
            return (settings, o["Labels"] is JsonObject l ? l.Deserialize(LabelsJson.Default.DictionaryStringInt32) ?? new() : new(), s.Select(p => p.Key).ToHashSet());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Puts a copy back into <paramref name="into"/> and keeps what was there as one more copy. The tabs and the window stay as they are.</summary>
    public static bool Restore(string file, AppSettings into)
    {
        if (Read(file) is not { } c) return false;
        KeepNow();
        foreach (var p in typeof(AppSettings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            if (p.CanRead && p.CanWrite && !Now.Contains(p.Name) && (c.Has.Contains(p.Name) || !Private.Contains(p.Name))) p.SetValue(into, p.GetValue(c.Settings));
        LabelStore.Restore(c.Labels);
        return true;
    }
}
