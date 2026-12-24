using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wander.Core;

/// <summary>Serialization generated at compile time: avoids reflection (about 30 ms of startup).</summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext { }

public sealed class ColumnSetting
{
    public string Id { get; set; } = "";
    public double Width { get; set; }
    public bool Visible { get; set; } = true;
}

public sealed class Workspace
{
    public string Name { get; set; } = "";
    public List<string> Tabs { get; set; } = new();
    public bool Dual { get; set; }
    public string Right { get; set; } = "";
}

public sealed class SavedSearch
{
    public string Text { get; set; } = "";
    /// <summary>Where to search; empty: in the folder shown.</summary>
    public string Folder { get; set; } = "";
}

/// <summary>Settings stored in %APPDATA%\Wander\settings.json. Nothing is sent anywhere; everything stays on this PC.</summary>
public sealed class AppSettings
{
    public string Language { get; set; } = "auto";       // auto | en | fr
    public string Theme { get; set; } = "vice";          // vice | system | light | dark
    public string Accent { get; set; } = "";             // "" = the color of the theme, or "RRGGBB"
    public string Palette { get; set; } = "v2";          // obsolete (older versions: vice | classic), kept as a migration marker
    public string Density { get; set; } = "comfortable"; // comfortable | compact
    public string View { get; set; } = "details";        // details | list | icons
    public bool ShowHidden { get; set; }
    public bool ShowExtensions { get; set; } = true;
    public string SortColumn { get; set; } = "name";      // no longer used: the sort is remembered per folder (FolderSorts)
    public bool SortDescending { get; set; }
    /// <summary>The sort chosen in each folder, like the Windows Explorer: path → "column" or "column|desc". Name ascending otherwise.</summary>
    public Dictionary<string, string> FolderSorts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<ColumnSetting> Columns { get; set; } = new();
    public List<string> Tabs { get; set; } = new();
    public int ActiveTab { get; set; }
    public List<string> Favorites { get; set; } = new();
    /// <summary>Sidebar places the user removed (ids such as "desktop", "videos", "drives"); the sidebar menu brings them back.</summary>
    public List<string> SidebarHidden { get; set; } = new();
    /// <summary>Order of the sidebar places chosen by the user (ids); empty = default order.</summary>
    public List<string> SidebarOrder { get; set; } = new();
    /// <summary>Order of the sidebar sections chosen by the user ("fav", "pc", "drives"); empty = Favorites, Places, Drives.</summary>
    public List<string> SidebarSectionOrder { get; set; } = new();
    public List<string> RunHistory { get; set; } = new();
    /// <summary>The app chosen for a file type in Wander (".log" → its program, or the name Windows gives a Store app).</summary>
    public Dictionary<string, string> OpenWith { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool ShowSidebar { get; set; } = true;
    public bool DualPane { get; set; }
    public string RightPath { get; set; } = "";
    public bool ShowPreview { get; set; }
    public bool FolderSizes { get; set; }
    public bool SingleClick { get; set; }                   // open items with one click instead of two
    public bool ConfirmRecycle { get; set; }                // ask before moving items to the Recycle Bin
    public bool DefaultHandler { get; set; }
    public bool WanderFileDialogs { get; set; } = true;       // Wander's own window replaces the Windows Open / Save as windows of other programs
    public bool DesktopMenu { get; set; } = true;             // Wander's menu on the files of the desktop, while Wander is the default for folders
    /// <summary>The folders a program last opened or saved a file in, through Wander's window. The latest first.</summary>
    public List<string> DialogFolders { get; set; } = new();
    /// <summary>The folders last opened in Wander, for the icon near the clock and the taskbar. The latest first.</summary>
    public List<string> VisitedFolders { get; set; } = new();
    public List<SavedSearch> SavedSearches { get; set; } = new();
    public string DialogView { get; set; } = "";              // details | icons in that window; empty: like the main window
    public bool StayReady { get; set; }                     // closing the window keeps Wander ready in the notification area (and it starts there with Windows)
    public bool SetupSeen { get; set; }                     // the "replace the Windows explorer" window was shown
    public bool VerifyCopies { get; set; }
    public List<Workspace> Workspaces { get; set; } = new();
    public int UiScale { get; set; } = 100;                 // interface size in percent
    public bool CheckUpdates { get; set; } = true;          // one anonymous request to api.github.com, at most every 10 minutes
    public long LastUpdateCheck { get; set; }               // UTC ticks
    public string KnownLatest { get; set; } = "";
    /// <summary>The newer version already announced by a message (each new version is announced once).</summary>
    public string AnnouncedUpdate { get; set; } = "";
    public string HiddenUpdate { get; set; } = "";          // the version whose card in the sidebar was hidden
    /// <summary>The version of Wander that already said its administrator companion is an older one (said once per version).</summary>
    public string CompanionReminder { get; set; } = "";
    public string LastRunVersion { get; set; } = "";
    public string GroupBy { get; set; } = "none";           // none | type | date | size (Details view)
    public string LastPattern { get; set; } = "*.*";
    public int IconSize { get; set; } = 112;
    public bool Maximized { get; set; }
    [JsonIgnore] public double Left { get; set; } = double.NaN;      // unknown until the window is closed once
    [JsonIgnore] public double Top { get; set; } = double.NaN;
    /// <summary>What the file holds: JSON has no NaN, and writing one made every save of a first start fail.</summary>
    [JsonPropertyName("Left"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? SavedLeft { get => double.IsFinite(Left) ? Left : null; set => Left = value ?? double.NaN; }
    [JsonPropertyName("Top"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? SavedTop { get => double.IsFinite(Top) ? Top : null; set => Top = value ?? double.NaN; }
    public double Width { get; set; } = 1200;
    public double Height { get; set; } = 760;
    /// <summary>Settings of a newer Wander, kept as they are: going back a version and forward again loses nothing.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Others { get; set; }

    public static AppSettings Current { get; private set; } = new();
    public static event Action? Changed;

    /// <summary>
    /// Where settings, labels and the operation journal live: <c>%APPDATA%\Wander</c>, or a <c>data</c> folder next to Wander.exe
    /// when a file named <c>portable.txt</c> sits beside it (portable mode: nothing is written outside the folder).
    /// </summary>
    public static string Dir { get; } = ResolveDir();

    private static string ResolveDir()
    {
        string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
        if (exeDir != null && File.Exists(Path.Combine(exeDir, "portable.txt"))) return Path.Combine(exeDir, "data");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Wander");
    }
    public static string FilePath => Path.Combine(Dir, "settings.json");

    private static System.Windows.Threading.DispatcherTimer? _saveTimer;

    public static void Load()
    {
        if (!ReadOnly) Wander.Services.FormerName.CopyData();
        _seen = "";
        try { _seen = File.ReadAllText(FilePath); } catch { }
        Current = SafeFile.Read(FilePath, SettingsRepair.Read, out var result) ?? new AppSettings();
        LoadResult = result;
        SettingsRepair.Fix(Current);
        if (result != SafeFile.Result.Ok) _seen = "";
        if (Current.Palette != "v2") // old settings: theme auto|light|dark + palette vice|classic
        {
            Current.Theme = Current.Palette == "classic" ? (Current.Theme == "auto" ? "system" : Current.Theme) : "vice";
            Current.Palette = "v2";
        }
        // Favorites belong to the user; the usual folders already sit under "Places". Removes the old automatic seeding.
        var seeded = new[] { Known.Desktop, Known.Downloads, Known.Documents, Known.Pictures };
        if (Current.Favorites.Count == seeded.Length && Current.Favorites.SequenceEqual(seeded, StringComparer.OrdinalIgnoreCase))
            Current.Favorites.Clear();
    }

    /// <summary>True in test mode (--secondary / --bench): nothing is written to the user's settings.</summary>
    public static bool ReadOnly;

    /// <summary>How the last <see cref="Load"/> went. When the file could not be read at all, nothing is saved: it may still be good.</summary>
    internal static SafeFile.Result LoadResult { get; private set; } = SafeFile.Result.None;

    public static void Save()
    {
        if (ReadOnly || LoadResult == SafeFile.Result.Locked) return;
        try
        {
            Directory.CreateDirectory(Dir);
            SettingsRepair.Fix(Current);
            // one window at a time: each reads what the other wrote before it writes
            using var turn = new System.Threading.Mutex(false, "Wander.Settings." + (uint)StableHash(FilePath.ToUpperInvariant()));
            bool mineNow = false;
            try { mineNow = turn.WaitOne(2000); } catch (System.Threading.AbandonedMutexException) { mineNow = true; }
            try
            {
                string text = JsonSerializer.Serialize(Current, SettingsJson.Default.AppSettings);
                string there = "";
                try { there = File.ReadAllText(FilePath); } catch { }
                if (_seen.Length > 0 && there.Length > 0 && there != _seen && SettingsMerge.Merge(_seen, text, there) is { } merged)
                {
                    // another window saved meanwhile: its changes are kept, and known here from now on
                    SettingsMerge.Copy(merged, Current);
                    text = JsonSerializer.Serialize(Current, SettingsJson.Default.AppSettings);
                }
                if (text != there)
                {
                    Wander.Services.SettingsHistory.KeepDaily(there);
                    SafeFile.Write(FilePath, text);
                }
                SaveError = null;
                _seen = text;
            }
            finally { if (mineNow) turn.ReleaseMutex(); }
        }
        catch (Exception ex)      // a lost setting must never crash the application, but the user is told
        {
            Wander.Services.ErrorLog.Add("settings could not be saved", ex);
            bool first = SaveError == null;
            SaveError = ex.Message;
            if (first) SaveFailed?.Invoke(ex.Message);
        }
    }

    /// <summary>Why the last save failed; null when it worked.</summary>
    internal static string? SaveError { get; private set; }
    /// <summary>The settings can no longer be saved (said once, until it works again).</summary>
    internal static event Action<string>? SaveFailed;

    private static string _seen = "";        // the file as this window last read or wrote it

    private static int StableHash(string s) { int h = 17; foreach (char c in s) h = unchecked(h * 31 + c); return h; }

    /// <summary>Call after a change: notifies the views and saves (deferred).</summary>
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
