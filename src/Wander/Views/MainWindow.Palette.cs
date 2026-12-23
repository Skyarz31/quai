using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

public sealed partial class MainWindow
{
    private CommandPalette? _palette;
    private Grid? _overlayRoot;

    private void ShowPalette()
    {
        _palette ??= CreatePalette();
        if (!_overlayRoot!.Children.Contains(_palette)) _overlayRoot.Children.Add(_palette);
        _palette.Open();
    }

    private CommandPalette CreatePalette() => new(Commands, ExtraItems, () => _view.FocusList());

    // ---------- Run (the Win+R equivalent) ----------
    public void ShowRun(string initial = "")
    {
        var r = RunDialog.Show(this, initial);
        if (r is { } v) RunText(v.Text, v.Admin);
    }

    /// <summary>Runs free input: folder → opened in Wander; otherwise launched by Windows (program, document, URL, shell:…).</summary>
    public void RunText(string text, bool admin = false)
    {
        string cwd = _view.Path;
        var t = RunCommand.Resolve(text, cwd);
        if (t.Kind == RunKind.None) return;
        RunCommand.Remember(text.Trim());
        if (t.Kind == RunKind.Folder) { Navigate(t.Target); return; }
        string? err = RunCommand.Start(t, cwd, admin);
        if (err != null) Toast.Show(err, true);
        else Toast.Show(admin ? Tr("Starting {0} (administrator)…", t.Target) : Tr("Starting {0}…", t.Target));
    }

    private IEnumerable<PaletteItem> ExtraItems(string q)
    {
        var t = RunCommand.Resolve(q, _view.Path);
        if (t.Kind == RunKind.Folder) yield return new PaletteItem(Tr("Go to {0}", t.Target), Tr("Folder"), "", () => Navigate(t.Target), "\uE8DA");
        yield return new PaletteItem(Tr("Run “{0}”", q), Tr("Run"), "", () => RunText(q), "\uE7C1");
        if (t.Kind is RunKind.Program)
            yield return new PaletteItem(Tr("Run “{0}” as administrator", q), Tr("Administrator"), "", () => RunText(q, true), "\uEA18");
    }

    private IEnumerable<PaletteItem> Commands()
    {
        var l = new List<PaletteItem>();
        void C(string title, string group, string keys, Action run, string glyph = "\uE768", bool enabled = true) => l.Add(new PaletteItem(Tr(title), Tr(group), keys, run, glyph, enabled, title));
        bool sel = _view.SelectedCount > 0;
        bool real = !_view.IsVirtual;

        C("Run…", "Win+R", "Ctrl+Shift+R", () => ShowRun(), "\uE7C1");
        C("Go to folder… (edit path)", "Navigation", "Ctrl+L", () => _crumb.BeginEdit(), "\uE8DA");
        C("Back", "Navigation", "Alt+←", GoBack, "\uE72B");
        C("Forward", "Navigation", "Alt+→", GoForward, "\uE72A");
        C("Parent folder", "Navigation", "Alt+↑", GoUp, "\uE74A");
        C("Refresh", "Navigation", "F5", () => _view.Refresh(), "\uE72C");
        C("This PC", "Navigation", "", () => Navigate(FolderReader.ThisPc), "\uE770");
        C("Recycle Bin", "Navigation", "", () => Navigate(FolderReader.RecycleBin), "\uE74D");
        C("Network", "Navigation", "", () => Navigate(FolderReader.Network), "\uE839");
        if (_view.IsRecycleBin)
        {
            C("Restore selected items", "Files", "", RestoreSelected, "\uE777", sel);
            C("Restore all items", "Files", "", RestoreAll, "\uE777");
            C("Empty Recycle Bin", "Files", "", EmptyBin, "\uE74D");
        }
        foreach (var (name, path) in new[] { (Tr("Desktop"), Known.Desktop), (Tr("Downloads"), Known.Downloads), (Tr("Documents"), Known.Documents), (Tr("Pictures"), Known.Pictures), (Tr("Music"), Known.Music), (Tr("Videos"), Known.Videos), (Tr("Home folder"), Known.Home) })
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) { string p = path; C(Tr("Go to: {0}", name), "Navigation", "", () => Navigate(p), "\uE8DA"); }
        foreach (var f in AppSettings.Current.Favorites.Where(Reach.MayExist)) { string p = f; C(Tr("Go to favorite: {0}", PathUtil.DisplayTitle(f)), "Favorites", "", () => Navigate(p), "\uE734"); }
        foreach (var d in DriveInfo.GetDrives()) { string p = d.Name; C(Tr("Go to drive {0}", d.Name.TrimEnd('\\')), "Drives", "", () => Navigate(p), "\uEDA2"); }

        C("New tab", "Tabs", "Ctrl+T", () => OpenInNewTab(_view.Path), "\uE710");
        C("Reopen closed tab", "Tabs", "Ctrl+Shift+T", ReopenTab, "\uE7A7", CanReopenTab);
        C("Close tab", "Tabs", "Ctrl+W", () => CloseTab(_tab), "\uE711");
        C("New window", "Window", "Ctrl+N", () => ShellExtras.NewWindow(_view.Path), "\uE8A7");

        C("Copy", "Files", "Ctrl+C", () => CopySelection(false), "\uE8C8", sel);
        C("Cut", "Files", "Ctrl+X", () => CopySelection(true), "\uE8C6", sel);
        C("Paste", "Files", "Ctrl+V", () => Paste(), "\uE77F", real);
        C("Rename", "Files", "F2", RenameSelection, "\uE8AC", sel);
        C("Delete (Recycle Bin)", "Files", "Del", () => DeleteSelection(false), "\uE74D", sel);
        C("Delete permanently", "Files", "Shift+Del", () => DeleteSelection(true), "\uE74D", sel);
        C("New folder", "Files", "Ctrl+Shift+N", NewFolder, "\uE8F4", real);
        C("New text document", "Files", "", NewFile, "\uE8A5", real);
        C("Copy path", "Files", "Ctrl+Shift+C", CopyPath, "\uE71B");
        C("Properties", "Files", "Alt+Enter", ShowProperties, "\uE946");
        C("Compress to ZIP", "Files", "", ZipSelection, "\uF012", sel);
        C("Extract ZIP here", "Files", "", ExtractSelection, "\uF012", sel);
        C("Open in Terminal", "Files", "", () => ShellExtras.OpenTerminal(_view.Path), "\uE756", real);
        C("Select all", "Files", "Ctrl+A", () => _view.SelectAll(), "\uE8B3");
        C("Invert selection", "Files", "", () => _view.InvertSelection(), "\uE8B3");
        C("Filter this folder", "Files", "Ctrl+F", FocusFilter, "\uE71C");

        C("Details view", "View", "Ctrl+1", () => SetView("details"), "\uE80A");
        C("List view", "View", "Ctrl+2", () => SetView("list"), "\uE8FD");
        C("Icons view", "View", "Ctrl+3", () => SetView("icons"), "\uE8A9");
        C("Show/hide hidden files", "View", "Ctrl+H", ToggleHidden, "\uE7B3");
        C("Show/hide extensions", "View", "", ToggleExtensions, "\uE8A5");
        C("Show/hide sidebar", "View", "Ctrl+B", ToggleSidebar, "\uE700");

        C("Theme: System", "Theme", "", () => SetTheme("system"), "\uE790");
        C("Theme: Light", "Theme", "", () => SetTheme("light"), "\uE706");
        C("Theme: Dark", "Theme", "", () => SetTheme("dark"), "\uE708");
        C("Theme: Vice City", "Theme", "", () => SetTheme("vice"), "\uE790");
        C("Settings", "Wander", "", () => SettingsDialog.Show(this), "\uE713");
        C("Check-up: find and repair problems", "Wander", "", () => SettingsDialog.Show(this, "checkup"), "\uE95E");
        C("Command palette", "Wander", "Ctrl+K", ShowPalette, "\uE721");
        ExtraCommands(C);
        return l;
    }

    // Further features (dual pane, preview, search…) add their commands here.
    private partial void ExtraCommands(Action<string, string, string, Action, string, bool> c);

    public void SetTheme(string theme)
    {
        AppSettings.Current.Theme = theme;
        Motion.CrossFade(Skin.ApplyFromSettings);
        AppSettings.Notify(raise: false);
    }

    public void ToggleSidebar()
    {
        AppSettings.Current.ShowSidebar = !AppSettings.Current.ShowSidebar;
        ApplySidebar();
        AppSettings.Notify(raise: false);
    }
}
