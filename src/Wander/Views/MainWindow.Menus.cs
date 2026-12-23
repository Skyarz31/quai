using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Wander.Core;
using Wander.Native;
using Wander.Services;

namespace Wander.Views;

public sealed partial class MainWindow
{
    private static object Glyph(string g)
    {
        var t = new TextBlock { Text = g, FontFamily = Skin.Icons, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8 };
        return t;
    }

    internal static MenuItem Item(string header, string glyph, Action click, string gesture = "", bool enabled = true)
    {
        var mi = new MenuItem { Header = header, IsEnabled = enabled, InputGestureText = KeyNames.Local(gesture) };
        if (glyph.Length > 0) mi.Icon = Glyph(glyph);
        mi.Click += (_, _) => click();
        return mi;
    }

    /// <summary>
    /// Right-click menu, like in the Windows 11 Explorer: the Wander menu appears at once, complete, and
    /// "Show more options" (or Shift+right-click, Shift+F10) opens the full classic Windows menu (7-Zip, Git, sharing…).
    /// That menu is prepared on a separate thread from the right-button press, so it opens without waiting either.
    /// </summary>
    private void ShowContextMenu(FileItem? clicked)
    {
        var sel = clicked == null ? new List<FileItem>() : _view.Selected;
        bool background = sel.Count == 0;
        var at = ShellContextMenu.CursorPos();
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        bool nativeOk = !_view.IsRecycleBin && !_view.IsVirtual && !_view.IsThisPc;
        string[] paths = background ? new[] { _view.Path } : sel.Select(s => s.FullPath).ToArray();
        if (shift && nativeOk) { _ = ShowMoreOptionsAsync(TakeNativeMenu(paths, background, true), at); return; }
        var menu = new ContextMenu
        {
            PlacementTarget = _view, Placement = PlacementMode.MousePoint,
            MaxHeight = SystemParameters.WorkArea.Height - 40,
        };
        _lastMenuForTest = menu;
        // bench: inside the Wander window (on the second screen), never at the mouse, which is on the user's screen
        if (_menuInViewForTest) { menu.Placement = PlacementMode.Relative; menu.HorizontalOffset = 80; menu.VerticalOffset = 80; }

        if (_view.IsRecycleBin) { BuildBinMenu(menu, sel); menu.IsOpen = true; return; }
        if (_view.IsInZip) { BuildZipMenu(menu, sel); menu.IsOpen = true; return; }
        if (_view.IsVirtual && !_view.IsThisPc)
        {
            // Network: computers and shared folders can be opened, nothing else (no delete, no rename).
            if (!background)
            {
                menu.Items.Add(Item(Tr("Open"), "", () => _view.OpenSelection(), "Enter"));
                if (sel.All(s => s.IsDir)) menu.Items.Add(Item(Tr("Open in new tab"), "", () => { foreach (var d in sel) OpenInNewTab(d.FullPath); }));
                menu.Items.Add(new Separator());
            }
            menu.Items.Add(Item(Tr("Refresh"), "", () => _view.Refresh(), "F5"));
            menu.IsOpen = true;
            return;
        }
        if (_view.IsThisPc && background)
        {
            menu.Items.Add(Item(Tr("Refresh"), "", () => _view.Refresh(), "F5"));
            menu.IsOpen = true;
            return;
        }
        if (background) BuildBackgroundMenu(menu);
        else BuildItemMenu(menu, sel);

        System.Threading.Tasks.Task<ShellContextMenu?>? native = nativeOk ? TakeNativeMenu(paths, background, false) : null;
        bool used = false;
        if (native != null)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(Tr("Show more options"), "\uE712", () => { used = true; _ = ShowMoreOptionsAsync(native, at); }, "Shift+F10"));
        }
        menu.Closed += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (!used) _ = native?.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result?.DisposeAsync(); });
        });
        menu.IsOpen = true;
    }

    /// <summary>Shift+F10: the full Windows menu of the selection (or of the folder), at the selected item.</summary>
    private void ShowMoreOptionsFromKeyboard()
    {
        if (_view.IsRecycleBin || _view.IsVirtual || _view.IsThisPc) return;
        var sel = _view.Selected;
        bool background = sel.Count == 0;
        string[] paths = background ? new[] { _view.Path } : sel.Select(s => s.FullPath).ToArray();
        var anchor = (FrameworkElement?)(sel.Count > 0 ? sel[0].Visual as FrameworkElement : null) ?? _view;
        var p = anchor.PointToScreen(new Point(anchor.ActualWidth > 40 ? 40 : 0, anchor.ActualHeight));
        _ = ShowMoreOptionsAsync(TakeNativeMenu(paths, background, false), new System.Drawing.Point((int)p.X, (int)p.Y));
    }

    private async System.Threading.Tasks.Task ShowMoreOptionsAsync(System.Threading.Tasks.Task<ShellContextMenu?> native, System.Drawing.Point at)
    {
        ShellContextMenu? s = null;
        try { s = await native; } catch { }
        if (s == null) { Toast.Show(Tr("Windows did not give a menu for this item."), true); return; }
        // the whole Windows menu (what the Explorer shows under "Show more options"), drawn by Wander in its theme,
        // where the right-click was made
        var menu = new ContextMenu { Placement = PlacementMode.AbsolutePoint, PlacementTarget = this, MaxHeight = SystemParameters.WorkArea.Height - 40 };
        var dip = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice.Transform(new Point(at.X, at.Y)) ?? new Point(at.X, at.Y);
        menu.HorizontalOffset = dip.X; menu.VerticalOffset = dip.Y;
        foreach (var n in s.Items) menu.Items.Add(ToWpf(n, s));
        menu.Closed += (_, _) => s.DisposeAsync();       // after the chosen entry, if any (same thread, in order)
        _lastMenuForTest = menu;
        if (menu.Items.Count == 0) { s.DisposeAsync(); return; }
        menu.IsOpen = true;
    }

    internal async System.Threading.Tasks.Task<ContextMenu?> RightClickForTest(FolderView v, FileItem item)
    {
        _menuInViewForTest = true;
        PrefetchNativeMenu(v, item);                       // right button down
        await System.Threading.Tasks.Task.Delay(100);      // ... and up, about 0.1 s later
        ShowContextMenu(item);
        return _lastMenuForTest;
    }
    private ContextMenu? _lastMenuForTest;
    private bool _menuInViewForTest;

    internal async System.Threading.Tasks.Task<ContextMenu?> MoreOptionsForTest(FolderView v, System.Drawing.Point at)
    {
        var sel = v.Selected;
        string[] paths = sel.Count == 0 ? new[] { v.Path } : sel.Select(s => s.FullPath).ToArray();
        await ShowMoreOptionsAsync(TakeNativeMenu(paths, sel.Count == 0, false), at);
        return _lastMenuForTest;
    }

    // ----- native menu started on the right-button press, picked up on release -----
    private (string Key, DateTime At, System.Threading.Tasks.Task<ShellContextMenu?> Menu)? _nativePrefetch;
    private bool _shellWarm;

    private static string NativeKey(string[] paths, bool background, bool extended) =>
        (background ? "bg|" : "it|") + (extended ? "x|" : "") + string.Join("\n", paths);

    /// <summary>The right button went down: build the native entries now, ~0.1 s before the menu opens.</summary>
    private void PrefetchNativeMenu(FolderView view, FileItem? clicked)
    {
        DropNativePrefetch();
        if (view.IsRecycleBin || view.IsVirtual || view.IsThisPc) return;
        bool background = clicked == null;
        string[] paths = background ? new[] { view.Path } : view.Selected.Select(s => s.FullPath).ToArray();
        if (paths.Length == 0) return;
        bool extended = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        _nativePrefetch = (NativeKey(paths, background, extended), DateTime.UtcNow,
                           ShellContextMenu.CreateAsync(paths, background, extended, Handle));
    }

    private System.Threading.Tasks.Task<ShellContextMenu?> TakeNativeMenu(string[] paths, bool background, bool extended)
    {
        if (_nativePrefetch is { } pf && pf.Key == NativeKey(paths, background, extended)
            && DateTime.UtcNow - pf.At < TimeSpan.FromSeconds(5))
        {
            _nativePrefetch = null;
            return pf.Menu;
        }
        DropNativePrefetch();
        return ShellContextMenu.CreateAsync(paths, background, extended, Handle);
    }

    private void DropNativePrefetch()
    {
        if (_nativePrefetch is not { } pf) return;
        _nativePrefetch = null;
        _ = pf.Menu.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result?.DisposeAsync(); });
    }

    /// <summary>A few seconds after start, load the shell extensions so the first right-click is quick too.</summary>
    private void WarmUpShellMenuSoon()
    {
        if (_shellWarm) return;
        _shellWarm = true;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) => { t.Stop(); _ = ShellContextMenu.WarmUpAsync(); };
        t.Start();
    }

    private Control ToWpf(NativeMenuItem n, ShellContextMenu session)
    {
        if (n.Separator) return new Separator();
        var mi = new MenuItem { Header = n.Text.Replace("_", "__"), IsEnabled = n.Enabled, InputGestureText = n.Shortcut };
        if (n.Icon != null) mi.Icon = new Image { Source = n.Icon, Width = 16, Height = 16 };
        else if (n.Checked) mi.Icon = Glyph("");
        if (n.HasSubmenu)
        {
            // asked for when the submenu opens; the placeholder gives the item its arrow meanwhile
            mi.Items.Add(new MenuItem { Header = "…", IsEnabled = false });
            bool asked = false;
            mi.SubmenuOpened += async (_, e) =>
            {
                if (!ReferenceEquals(e.OriginalSource, mi) || asked) return;
                asked = true;
                var children = await session.LoadChildrenAsync(n);
                mi.Items.Clear();
                foreach (var c in children) mi.Items.Add(ToWpf(c, session));
                if (mi.Items.Count == 0) mi.IsEnabled = false;
            };
        }
        else
        {
            uint id = n.Id;
            // the Explorer renames in its own view: from here, Wander does it
            if (n.Verb.Equals("rename", StringComparison.OrdinalIgnoreCase)) mi.Click += (_, _) => RenameSelection();
            else mi.Click += (_, _) => _ = session.InvokeAsync(id);
        }
        return mi;
    }

    /// <summary>
    /// "Open with", drawn by Wander: the applications Windows offers for this type, with their icons (the default one first),
    /// the others in "Other apps", and the Windows picker last, to look for another application or change the default.
    /// Asked for when the submenu opens.
    /// </summary>
    private MenuItem OpenWithMenu(string path)
    {
        var mi = new MenuItem { Header = Tr("Open with"), Icon = Glyph("\uE7AC") };
        mi.Items.Add(new MenuItem { Header = "…", IsEnabled = false });
        List<OpenWithApp>? apps = null;
        mi.SubmenuOpened += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, mi) || apps != null) return;
            apps = OpenWithApps.For(path);
            mi.Items.Clear();
            MenuItem App(OpenWithApp a)
            {
                var x = new MenuItem { Header = a.Name.Replace("_", "__"), InputGestureText = a.IsDefault ? Tr("default") : "" };
                if (a.Icon != null) x.Icon = new Image { Source = a.Icon, Width = 16, Height = 16 };
                x.Click += (_, _) => { if (OpenWithApps.Launch(a, path) is { } err) Toast.Show(Tr("Could not open with {0}: {1}", a.Name, err), true); };
                return x;
            }
            var main = apps.Where(a => a.IsDefault || a.Recommended).ToList();
            var others = apps.Except(main).ToList();
            foreach (var a in main) mi.Items.Add(App(a));
            if (others.Count > 0 && main.Count == 0) foreach (var a in others) mi.Items.Add(App(a));
            else if (others.Count > 0)
            {
                var more = new MenuItem { Header = Tr("Other apps"), Icon = Glyph("\uE712") };
                foreach (var a in others) more.Items.Add(App(a));
                mi.Items.Add(more);
            }
            if (mi.Items.Count > 0) mi.Items.Add(new Separator());
            mi.Items.Add(Item(Tr("Choose another app…"), "\uE8E5", () => { if (FileLauncher.ChooseApp(path) is { } err) Toast.Show(err, true); }));
            _openWithForTest = mi;
        };
        return mi;
    }
    internal MenuItem? _openWithForTest;

    /// <summary>Bench: the headers of the item menu Wander builds for these items (native entries excluded).</summary>
    internal List<string> ItemMenuForTest(List<FileItem> sel)
    {
        var m = new ContextMenu();
        BuildItemMenu(m, sel);
        return m.Items.OfType<MenuItem>().Select(i => i.Header?.ToString() ?? "").ToList();
    }

    private void BuildItemMenu(ContextMenu menu, List<FileItem> sel)
    {
        bool single = sel.Count == 1;
        var first = sel[0];
        bool allFiles = sel.All(s => !s.IsDir);
        bool oneFolder = single && first.IsDir;
        bool drive = sel.Any(s => s.IsDrive);

        menu.Items.Add(Item(Tr("Open"), "", () => _view.OpenSelection(), "Enter"));
        if (sel.All(s => s.IsDir)) menu.Items.Add(Item(Tr("Open in new tab"), "", () => { foreach (var d in sel) OpenInNewTab(d.FullPath); }));
        if (single && !first.IsDir) menu.Items.Add(OpenWithMenu(first.FullPath));
        menu.Items.Add(new Separator());
        if (!drive)
        {
            menu.Items.Add(Item(Tr("Cut"), "", () => CopySelection(true), "Ctrl+X"));
            menu.Items.Add(Item(Tr("Copy"), "", () => CopySelection(false), "Ctrl+C"));
            if (oneFolder) menu.Items.Add(Item(Tr("Paste into this folder"), "", () => Paste(first.FullPath), "", ClipboardFiles.HasFiles()));
            menu.Items.Add(Item(Tr("Rename"), "", RenameSelection, "F2", single));
            menu.Items.Add(Item(Tr("Delete"), "", () => DeleteSelection(false), "Del"));
            menu.Items.Add(new Separator());
        }
        if (!drive)
        {
            var lab = new MenuItem { Header = Tr("Color label"), Icon = Glyph("\uE7C1") };
            for (int li = 0; li < LabelStore.Palette.Length; li++)
            {
                int lv = li; var (lname, lcol) = LabelStore.Palette[li];
                var lmi = Item(lname, "", () => SetLabel(lv));
                if (li > 0) lmi.Icon = new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, Fill = new System.Windows.Media.SolidColorBrush(lcol) };
                lab.Items.Add(lmi);
            }
            menu.Items.Add(lab);
            menu.Items.Add(BuildToolsMenu(sel));
            if (_dual) { menu.Items.Add(Item(Tr("Copy to the other pane"), "\uE8C8", () => TransferToOtherPane(false), "F5")); menu.Items.Add(Item(Tr("Move to the other pane"), "\uE8C6", () => TransferToOtherPane(true), "F6")); }
            if (sel.Count > 1) menu.Items.Add(Item(Tr("Rename in bulk"), "\uE8AC", BulkRenameSelection, "F2"));
            menu.Items.Add(Item(Tr("Compress to ZIP"), "\uF012", ZipSelection));
            if (single && !first.IsDir && first.Ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)) 
            {
                menu.Items.Add(Item(Tr("Browse inside"), "\uE8DA", () => Navigate(first.FullPath)));
                menu.Items.Add(Item(Tr("Extract all"), "\uF012", ExtractSelection));
            }
            if (single) menu.Items.Add(Item(Tr("Create shortcut"), "\uE71B", ShortcutToSelection));
            if (oneFolder) menu.Items.Add(Item(Tr("Open in Terminal"), "\uE756", () => ShellExtras.OpenTerminal(first.FullPath)));
            menu.Items.Add(new Separator());
        }
        // a program that runs from this file (or from inside this folder): close it, unless it belongs to Windows
        if (!drive && sel.Count <= 10 && sel.All(s => s.IsDir || s.Ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) || s.Ext.Equals(".com", StringComparison.OrdinalIgnoreCase) || s.Ext.Equals(".scr", StringComparison.OrdinalIgnoreCase)))
        {
            var running = sel.SelectMany(s => RunningPrograms.From(s.FullPath)).Where(r => r.CanClose).GroupBy(r => r.Pid).Select(g => g.First()).ToList();
            if (running.Count > 0)
            {
                menu.Items.Add(Item(running.Count == 1 ? Tr("Close the program") : Tr("Close the {0} programs", running.Count), "\uE711", () => _ = CloseProgramsAsync(running)));
                menu.Items.Add(new Separator());
            }
        }
        menu.Items.Add(Item(Tr("Copy path"), "", CopyPath, "Ctrl+Shift+C"));
        if (oneFolder && !drive) menu.Items.Add(Item(Tr("Add to favorites"), "", () => _side.AddFavorite(first.FullPath)));
        menu.Items.Add(Item(Tr("Properties"), "", ShowProperties, "Alt+Enter"));
    }

    /// <summary>Right-click inside the Recycle Bin: restore or delete for good, never the regular file menu.</summary>
    private void BuildBinMenu(ContextMenu menu, List<FileItem> sel)
    {
        bool any = sel.Count > 0;
        menu.Items.Add(Item(Tr("Restore"), "\uE777", RestoreSelected, "", any));
        menu.Items.Add(Item(Tr("Delete permanently"), "\uE74D", () => DeleteSelection(true), "Del", any));
        if (sel.Count == 1 && !sel[0].IsDir) menu.Items.Add(Item(Tr("Open"), "", () => _view.OpenSelection(), "Enter"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("Restore all"), "", RestoreAll));
        menu.Items.Add(Item(Tr("Empty Recycle Bin"), "", EmptyBin));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("Select all"), "", () => _view.SelectAll(), "Ctrl+A"));
        menu.Items.Add(Item(Tr("Refresh"), "", () => _view.Refresh(), "F5"));
        if (any) menu.Items.Add(Item(Tr("Properties"), "", ShowProperties, "Alt+Enter"));
    }

    private void BuildBackgroundMenu(ContextMenu menu)
    {
        var newMenu = new MenuItem { Header = Tr("New"), Icon = Glyph("") };
        newMenu.Items.Add(Item(Tr("Folder"), "", NewFolder, "Ctrl+Shift+N"));
        newMenu.Items.Add(Item(Tr("Shortcut"), "\uE71B", NewShortcut));
        newMenu.Items.Add(Item(Tr("Text document"), "", NewFile));
        var more = ShellExtras.NewEntries();
        if (more.Count > 0) newMenu.Items.Add(new Separator());
        foreach (var ne in more) { var e0 = ne; newMenu.Items.Add(Item(e0.Label, "", () => NewFromEntry(e0))); }
        menu.Items.Add(newMenu);
        menu.Items.Add(Item(Tr("Paste"), "", () => Paste(), "Ctrl+V", ClipboardFiles.HasFiles()));
        menu.Items.Add(new Separator());

        var viewMenu = new MenuItem { Header = Tr("View"), Icon = Glyph("\uE80A") };
        foreach (var (id, label) in new[] { ("details", Tr("Details")), ("list", Tr("List")), ("icons", Tr("Icons")) })
        {
            var mi = Item(label, "", () => SetView(id));
            if (AppSettings.Current.View == id) mi.Icon = Glyph("");
            viewMenu.Items.Add(mi);
        }
        viewMenu.Items.Add(new Separator());
        foreach (var (label, size) in IconPresets)
        {
            int sz = size;
            var mi = Item(Tr(label), "\uE8A3", () => ApplyIconPreset(sz));
            if (AppSettings.Current.View == "icons" && AppSettings.Current.IconSize == size) mi.Icon = Glyph("\uE73E");
            viewMenu.Items.Add(mi);
        }
        viewMenu.Items.Add(new Separator());
        var hid = Item(Tr("Hidden files"), "", ToggleHidden, "Ctrl+H"); if (AppSettings.Current.ShowHidden) hid.Icon = Glyph("");
        var ext = Item(Tr("File extensions"), "", ToggleExtensions); if (AppSettings.Current.ShowExtensions) ext.Icon = Glyph("");
        viewMenu.Items.Add(hid); viewMenu.Items.Add(ext);
        menu.Items.Add(viewMenu);

        var sortMenu = new MenuItem { Header = Tr("Sort by"), Icon = Glyph("") };
        foreach (var c in ColumnModel.All.Where(x => x.Sortable && (ColumnModel.BinMode ? !x.HideInBin : !x.BinOnly)))
        {
            string id = c.Id;
            var mi = Item(c.Title, "", () => _view.SetSort(id, _view.SortDescending));
            if (_view.SortColumn == id) mi.Icon = Glyph("");
            sortMenu.Items.Add(mi);
        }
        sortMenu.Items.Add(new Separator());
        var asc = Item(Tr("Ascending"), "", () => _view.SetSort(_view.SortColumn, false)); if (!_view.SortDescending) asc.Icon = Glyph("");
        var desc = Item(Tr("Descending"), "", () => _view.SetSort(_view.SortColumn, true)); if (_view.SortDescending) desc.Icon = Glyph("");
        sortMenu.Items.Add(asc); sortMenu.Items.Add(desc);
        menu.Items.Add(sortMenu);

        menu.Items.Add(Item(Tr("Refresh"), "", () => _view.Refresh(), "F5"));
        menu.Items.Add(Item(Tr("Open in Terminal"), "\uE756", () => ShellExtras.OpenTerminal(_view.Path)));
        menu.Items.Add(Item(Tr("Run…"), "\uE7C1", () => ShowRun(), "Ctrl+Shift+R"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("Select all"), "", () => _view.SelectAll(), "Ctrl+A"));
        menu.Items.Add(Item(Tr("Select none"), "\uE8B3", () => _view.SelectNone(), "Esc", _view.SelectedCount > 0));
        menu.Items.Add(Item(Tr("Properties"), "", ShowProperties));
    }
}
