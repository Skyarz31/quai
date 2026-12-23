using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>Less common features, kept out of the main menus: tools submenu, pane comparison, workspaces, custom shortcuts.</summary>
public sealed partial class MainWindow
{
    // ---------- "Tools" submenu of the file context menu ----------
    private MenuItem BuildToolsMenu(List<FileItem> sel)
    {
        var tools = new MenuItem { Header = Tr("Tools"), Icon = Glyph("\uE90F") };
        bool single = sel.Count == 1;
        var first = sel[0];
        if (sel.Any(s => s.IsDir)) tools.Items.Add(Item(Tr("Calculate size"), "\uE9D9", ComputeSizeOfSelection));
        if (single && first.IsDir) tools.Items.Add(Item(Tr("Analyze disk usage…"), "\uEDA2", ShowDiskUsage));
        if (single && first.IsDir) tools.Items.Add(Item(Tr("Find duplicate files…"), "\uE8C8", ShowDuplicates));
        if (single && first.IsDir) tools.Items.Add(Item(Tr("Synchronize two folders…"), "\uE895", ShowSync));
        if (single && !first.IsDir) tools.Items.Add(Item(Tr("Copy SHA-256 checksum"), "\uE8D7", () => CopyChecksum(first)));
        if (single)
        {
            var link = new MenuItem { Header = Tr("Create link"), Icon = Glyph("\uE71B") };
            link.Items.Add(Item(Tr("Symbolic link…"), "", () => CreateLink(first, junction: false)));
            if (first.IsDir) link.Items.Add(Item(Tr("Junction…"), "", () => CreateLink(first, junction: true)));
            tools.Items.Add(link);
        }
        if (single && first.IsDir && ShellExtras.FindOnPath("code") != null) tools.Items.Add(Item(Tr("Open in Visual Studio Code"), "\uE943", () => OpenInCode(first.FullPath)));
        var copy = new MenuItem { Header = Tr("Copy as…"), Icon = Glyph("\uE8C8") };
        copy.Items.Add(Item(Tr("Name only"), "", () => ClipboardText(string.Join("\r\n", sel.Select(s => s.Name)))));
        copy.Items.Add(Item(Tr("Folder path"), "", () => ClipboardText(first.IsDrive ? first.FullPath : first.Dir)));
        copy.Items.Add(Item(Tr("Path with forward slashes"), "", () => ClipboardText(string.Join("\r\n", sel.Select(s => s.FullPath.Replace('\\', '/'))))));
        copy.Items.Add(Item(Tr("Path as a file:// link"), "", () => ClipboardText(string.Join("\r\n", sel.Select(s => new Uri(s.FullPath).AbsoluteUri)))));
        tools.Items.Add(copy);
        return tools;
    }

    private static void ClipboardText(string text)
    {
        try { Clipboard.SetText(text); Toast.Show(Tr("Copied.")); }
        catch { Toast.Show(Tr("The clipboard is busy, try again."), true); }
    }

    private async void CopyChecksum(FileItem item)
    {
        Toast.Show(Tr("Computing checksum…"));
        try
        {
            string hash = await System.Threading.Tasks.Task.Run(() => FileHash.Sha256(item.FullPath));
            ClipboardText(hash);
            Toast.Show(Tr("SHA-256 copied: {0}…", hash.Substring(0, 12)));
        }
        catch (Exception ex) { Toast.Show(ex.Message, true); }
    }

    private void CreateLink(FileItem target, bool junction)
    {
        string label = Tr("Name of the link (created in {0})", PathUtil.DisplayTitle(_view.Path)), start = PathUtil.UniqueName(_view.Path, target.Name + " - " + Tr("link"), true), link;
        while (true)      // a name that cannot do is asked again, with the reason and what was typed
        {
            string? name = Dialogs.Prompt(this, junction ? Tr("Create junction") : Tr("Create symbolic link"), label, start)?.Trim();
            if (string.IsNullOrEmpty(name)) return;
            link = Path.Combine(_view.Path, name);
            string? bad = PathUtil.ValidateName(name) ?? (PathUtil.Exists(link) ? Tr("An item named “{0}” already exists here.", name) : null);
            if (bad == null) break;
            label = bad; start = PathUtil.ValidateName(name) == null ? PathUtil.UniqueName(_view.Path, name, true) : name;
        }
        try
        {
            if (junction) ShellExtras.CreateJunction(link, target.FullPath);
            else if (target.IsDir) Directory.CreateSymbolicLink(link, target.FullPath);
            else File.CreateSymbolicLink(link, target.FullPath);
            _view.Refresh();
            Toast.Show(Tr("Link created."));
        }
        catch (UnauthorizedAccessException) { Toast.Show(Tr("Windows refused: symbolic links need Developer Mode (Settings → System → For developers). Junctions work without it."), true); }
        catch (Exception ex) { Toast.Show(ex.Message, true); }
    }

    private static void OpenInCode(string folder)
    {
        try { Process.Start(new ProcessStartInfo("code") { UseShellExecute = true, CreateNoWindow = true, ArgumentList = { folder } }); }
        catch (Exception ex) { Toast.Show(ex.Message, true); }
    }

    // ---------- Compare the two panes ----------
    /// <summary>In dual-pane mode: selects, in each pane, the files that are missing from or different in the other pane (size or date).</summary>
    private void ComparePanes()
    {
        if (!_dual) { Toast.Show(Tr("Turn on the dual pane (F3) to compare two folders.")); return; }
        var left = _viewL.AllShown.Where(i => !i.IsDrive).ToList();
        var right = _viewR.AllShown.Where(i => !i.IsDrive).ToList();
        var rightByName = right.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        var leftByName = left.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        bool Differs(FileItem a, FileItem b) => a.IsDir != b.IsDir || (!a.IsDir && (a.Size != b.Size || Math.Abs((a.Modified - b.Modified).TotalSeconds) > 2));
        var l = left.Where(i => !rightByName.TryGetValue(i.Name, out var o) || Differs(i, o)).Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var r = right.Where(i => !leftByName.TryGetValue(i.Name, out var o) || Differs(i, o)).Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _viewL.SelectWhere(_ => true, false); _viewR.SelectWhere(_ => true, false);
        _viewL.SelectWhere(i => l.Contains(i.Name), true);
        _viewR.SelectWhere(i => r.Contains(i.Name), true);
        Toast.Show(l.Count + r.Count == 0 ? Tr("The two folders are identical (names, sizes, dates).") : Tr("Different: {0} on the left, {1} on the right: selected. F5 copies the left selection, Tab then F5 the right one.", l.Count, r.Count));
    }

    // ---------- Workspaces: a named set of tabs and panes ----------
    private void SaveWorkspace()
    {
        string? name = Dialogs.Prompt(this, Tr("Save workspace"), Tr("Name of the workspace (tabs and panes are saved)"), "");
        if (string.IsNullOrWhiteSpace(name)) return;
        var s = AppSettings.Current;
        s.Workspaces.RemoveAll(w => string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase));
        s.Workspaces.Add(new Workspace { Name = name.Trim(), Tabs = _tabs.Tabs.Select(t => t.Path).ToList(), Dual = _dual, Right = _dual ? _tabR.Path : "" });
        AppSettings.Notify(raise: false);
        Toast.Show(Tr("Workspace “{0}” saved.", name.Trim()));
    }

    private void OpenWorkspace(Workspace ws)
    {
        var old = _tabs.Tabs.ToList();
        foreach (var p in ws.Tabs.Where(Reach.MayExist)) OpenInNewTab(p);
        if (_tabs.Tabs.Count == old.Count) { Toast.Show(Tr("None of the folders of this workspace exist any more."), true); return; }
        foreach (var t in old) CloseTab(t);
        if (_dual != ws.Dual) ToggleDualPane();
        if (_dual && ws.Right.Length > 0 && Reach.MayExist(ws.Right)) { SetActivePane(1); Navigate(ws.Right); SetActivePane(0); }
    }

    private void DeleteWorkspace(Workspace ws)
    {
        AppSettings.Current.Workspaces.Remove(ws);
        AppSettings.Notify(raise: false);
        Toast.Show(Tr("Workspace “{0}” deleted.", ws.Name));
    }

    // ---------- Custom shortcuts ----------
    private KeyMap _keys = KeyMap.Load();

    private bool TryCustomKey(Key key, ModifierKeys mods)
    {
        if (_keys.Count == 0 || !_keys.TryMatch(mods, key, out string command)) return false;
        var item = Commands().FirstOrDefault(c => c.Id == command);
        if (item == null || !item.Enabled) return false;
        item.Run();
        return true;
    }

    private void EditShortcuts()
    {
        KeyMap.EnsureTemplate();
        string err = FileLauncher.Open(KeyMap.FilePath) ?? "";
        if (err.Length > 0) Toast.Show(err, true);
        else Toast.Show(Tr("Edit keys.json, save, then restart Wander. Use the command names shown in the palette (Ctrl+K)."));
    }

    // ---------- Versions and updates ----------
    public void ShowVersionsFromSettings() => ShowVersions();
    internal void ReloadSidebar() => _side.ReloadFavorites();

    private void ShowVersions() => ShowVersions(false);
    private void ShowVersions(bool install) => VersionsWindow.Show(this, () => _queue.Jobs.Any(j => !j.IsFinished), install);

    /// <summary>The version label next to Settings: muted normally, a filled accent "update" pill when a newer release exists.</summary>
    private void UpdateVersionBadge()
    {
        var v = VersionsWindow.Available;
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (v != null)
        {
            var arrow = new TextBlock { Text = "\uE74A", FontFamily = Skin.Icons, FontSize = 12, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = System.Windows.Media.Brushes.White };
            row.Children.Add(arrow);
        }
        var t = new TextBlock { Text = v != null ? v.ToString() : "v" + Updater.Current, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, FontWeight = v != null ? FontWeights.SemiBold : FontWeights.Normal };
        if (v != null) t.Foreground = System.Windows.Media.Brushes.White; else t.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
        row.Children.Add(t);
        if (v != null) { _versionBtn.SetResourceReference(Control.BackgroundProperty, "TAccentBrush"); _versionBtn.SetResourceReference(Control.BorderBrushProperty, "TAccentBrush"); }
        else { _versionBtn.Background = System.Windows.Media.Brushes.Transparent; _versionBtn.BorderBrush = System.Windows.Media.Brushes.Transparent; }
        _versionBtn.Content = row;
        _versionBtn.ToolTip = v != null ? Tr("Version {0} is available. Click for details and notes.", v) : Tr("Versions and updates");
        System.Windows.Automation.AutomationProperties.SetName(_versionBtn, (string)_versionBtn.ToolTip);
    }

    /// <summary>A newer version is announced once with a message (click: the Versions window); the pill stays until it is installed.</summary>
    private void AnnounceUpdate()
    {
        var v = VersionsWindow.Available;
        if (v == null || App.Secondary && Environment.GetEnvironmentVariable("WANDER_FAKE_UPDATE") == null) return;
        if (AppSettings.Current.AnnouncedUpdate == v.ToString()) return;
        AppSettings.Current.AnnouncedUpdate = v.ToString();
        AppSettings.Notify(raise: false);
        Toast.Show(Tr("Wander {0} is available. Click here, or on {0} at the bottom left, to see what is new and update.", v), seconds: 15, onClick: ShowVersions);
    }

    // ---------- Interface size (accessibility) ----------
    private void ApplyUiScale()
    {
        double s = Math.Clamp(AppSettings.Current.UiScale, 80, 200) / 100.0;
        if (Content is FrameworkElement root) root.LayoutTransform = Math.Abs(s - 1) < 0.001 ? null : new System.Windows.Media.ScaleTransform(s, s);
    }
}
