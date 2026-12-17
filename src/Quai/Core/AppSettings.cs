using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Quai.Core;

/// <summary>Sérialisation générée à la compilation : évite la réflexion (≈ 30 ms de démarrage).</summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext { }

public sealed class ColumnSetting
{
    public string Id { get; set; } = "";
    public double Width { get; set; }
    public bool Visible { get; set; } = true;
}

/// <summary>Réglages enregistrés dans %APPDATA%\Quai\settings.json. Aucun envoi, tout reste sur le PC.</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "auto";          // auto | light | dark
    public string Palette { get; set; } = "vice";        // vice | classic
    public string Density { get; set; } = "comfortable"; // comfortable | compact
    public string View { get; set; } = "details";        // details | list | icons
    public bool ShowHidden { get; set; }
    public bool ShowExtensions { get; set; } = true;
    public string SortColumn { get; set; } = "name";
    public bool SortDescending { get; set; }
    public List<ColumnSetting> Columns { get; set; } = new();
    public List<string> Tabs { get; set; } = new();
    public int ActiveTab { get; set; }
    public List<string> Favorites { get; set; } = new();
    public bool Maximized { get; set; }
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public double Width { get; set; } = 1200;
    public double Height { get; set; } = 760;

    public static AppSettings Current { get; private set; } = new();
    public static event Action? Changed;

    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Quai");
    public static string FilePath => Path.Combine(Dir, "settings.json");

    private static System.Windows.Threading.DispatcherTimer? _saveTimer;

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJson.Default.AppSettings) ?? new AppSettings();
        }
        catch { Current = new AppSettings(); }
        if (Current.Favorites.Count == 0 && !File.Exists(FilePath))
        {
            foreach (var p in new[] { Known.Desktop, Known.Downloads, Known.Documents, Known.Pictures })
                if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) Current.Favorites.Add(p);
        }
    }

    /// <summary>Vrai en mode test (--secondary / --bench) : rien n'est écrit dans les réglages de l'utilisateur.</summary>
    public static bool ReadOnly;

    public static void Save()
    {
        if (ReadOnly) return;
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, SettingsJson.Default.AppSettings));
        }
        catch { /* un réglage perdu ne doit jamais faire planter l'application */ }
    }

    /// <summary>À appeler après un changement : prévient les vues et enregistre (différé).</summary>
    public static void Notify(bool raise = true)
    {
        if (raise) Changed?.Invoke();
        _saveTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick -= OnSaveTick;
        _saveTimer.Tick += OnSaveTick;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private static void OnSaveTick(object? s, EventArgs e)
    {
        _saveTimer?.Stop();
        Save();
    }
}
