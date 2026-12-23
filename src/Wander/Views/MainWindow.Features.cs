using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

public sealed partial class MainWindow
{
    private ColumnDefinition? _railCol;
    private Border? _rail;

    private void ApplySidebar()
    {
        bool on = AppSettings.Current.ShowSidebar;
        if (_railCol != null) _railCol.Width = on ? new GridLength(228) : new GridLength(0);
        if (_rail != null) _rail.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    // ============================ Dual pane / preview ============================
    private PreviewPane? _previewPane;
    private bool _rightLoaded;

    private void ApplyPaneLayout()
    {
        var c = _panes.ColumnDefinitions;
        bool prev = AppSettings.Current.ShowPreview;
        c[1].Width = new GridLength(_dual ? 8 : 0);
        c[2].Width = _dual ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        c[2].MinWidth = _dual ? 220 : 0;
        c[3].Width = new GridLength(prev ? 8 : 0);
        c[4].Width = new GridLength(prev ? 340 : 0);
        _split1.Visibility = _dual ? Visibility.Visible : Visibility.Collapsed;
        _cardR.Visibility = _dual ? Visibility.Visible : Visibility.Collapsed;
        _cardP.Visibility = prev ? Visibility.Visible : Visibility.Collapsed;
        _cardL.Margin = new Thickness(14, 0, _dual || prev ? 0 : 14, 0);
        _cardR.Margin = new Thickness(0, 0, prev ? 0 : 14, 0);
        UpdatePaneVisuals();
    }

    private void UpdatePaneVisuals()
    {
        string a = "TAccentBrush", n = "TLineBrush";
        _cardL.SetResourceReference(Border.BorderBrushProperty, _dual && _active == 0 ? a : n);
        _cardR.SetResourceReference(Border.BorderBrushProperty, _dual && _active == 1 ? a : n);
        _cardP.SetResourceReference(Border.BorderBrushProperty, n);
    }

    public void SetActivePane(int p)
    {
        if (!_dual) p = 0;
        if (_active == p) return;
        _active = p;
        UpdatePaneVisuals();
        _filter.Text = _view.Filter;
        ColumnModel.SetBinMode(_view.IsRecycleBin);
        _side.SetCurrent(_tab.Path);
        UpdateNavButtons();
        UpdateStatus();
        UpdatePreview();
    }

    private void UpdateNavButtons()
    {
        _back.IsEnabled = _tab.CanBack;
        _forward.IsEnabled = _tab.CanForward;
        _up.IsEnabled = _tab.Path != FolderReader.ThisPc;
        Title = PathUtil.DisplayTitle(_tab.Path) + " — Wander";
    }

    private void ToggleDualPane()
    {
        _dual = !_dual;
        if (_dual)
        {
            if (!_rightLoaded)
            {
                string p = AppSettings.Current.RightPath;
                if (string.IsNullOrEmpty(p) || !Reach.MayExist(p)) p = _tabL.Path;
                _tabR = new TabState { Path = p };
                _viewR.ApplyView(AppSettings.Current.View);
                _viewR.Load(p);
                _crumbR.SetPath(p);
                _rightLoaded = true;
            }
        }
        else SetActivePane(0);
        ApplyPaneLayout();
        AppSettings.Current.DualPane = _dual;
        AppSettings.Notify(raise: false);
        if (_dual) { _active = 0; SetActivePane(1); _viewR.FocusList(); }
    }

    private void SwitchPane()
    {
        if (!_dual) return;
        SetActivePane(1 - _active);
        _view.FocusList();
    }

    /// <summary>Copies or moves the active pane's selection to the other pane's folder.</summary>
    public void TransferToOtherPane(bool move)
    {
        if (!_dual) { Toast.Show(Tr("Turn on the dual pane (F3).")); return; }
        var other = _active == 0 ? _viewR : _viewL;
        var t = Targets();
        if (t.Count == 0) return;
        if (FolderReader.IsVirtual(other.Path)) { Toast.Show(Tr("The other pane is not a folder."), true); return; }
        Enqueue(new OperationJob(move ? OpKind.Move : OpKind.Copy, t.Select(i => i.FullPath).ToList(), other.Path));
    }

    /// <summary>Opens the active pane's folder (or the selected folder) in the other pane.</summary>
    private void MirrorToOtherPane()
    {
        if (!_dual) ToggleDualPane();
        string path = _view.Selected is [{ IsDir: true } d] && !d.IsDrive ? d.FullPath : _view.Path;
        int target = 1 - _active;
        int keep = _active;
        SetActivePane(target);
        Navigate(path);
        SetActivePane(keep);
    }

    public void TogglePreview()
    {
        var s = AppSettings.Current;
        s.ShowPreview = !s.ShowPreview;
        if (s.ShowPreview && _previewPane == null) { _previewPane = new PreviewPane(); _cardP.Child = _previewPane; }
        ApplyPaneLayout();
        UpdatePreview();
        AppSettings.Notify(raise: false);
    }

    private void UpdatePreview()
    {
        if (AppSettings.Current.ShowPreview && _previewPane != null) _previewPane.Show(_view.Selected, _view.Path);
    }

    // ---------- Launch from outside (default folder handler, 2nd launch) ----------
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);

    /// <summary>Receives a path from another Wander launch: opens the folder in a new tab and brings the window to the front.</summary>
    internal string ActiveFolderForTest => _view.Path + " sel=" + string.Join(",", _view.Selected.Select(i => i.Name));

    public void OpenFromOutside(string spec)
    {
        if (spec == "--startup") return;   // Windows started a second copy at logon: nothing to show
        if (!IsLoaded)
        {   // started with Windows, never shown yet
            Show();
            Dispatcher.BeginInvoke(new Action(() => OpenFromOutside(spec)), System.Windows.Threading.DispatcherPriority.ContextIdle);
            return;
        }
        if (!IsVisible) Show();
        string d = spec.Contains('|') ? spec.Substring(0, spec.IndexOf('|')) : spec;
        d = d.Trim('"');
        if (d.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) d = ShellFolders.Resolve(d) ?? d;
        if (d.Length > 0)
        {
            if (Reach.MayExist(d)) OpenInNewTab(d, spec.Contains('|') ? spec.Substring(spec.IndexOf('|') + 1) : null);   // selected once read
            else Toast.Show(Tr("Folder not found: {0}", d), true);
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        SetForegroundWindow(Handle);
    }

    // ---------- Recherche ----------
    private SearchOverlay? _search;

    private void ShowSearch(string initial = "")
    {
        _search ??= new SearchOverlay(() => _view.Path, OpenSearchHit, () => _view.FocusList());
        if (!_overlayRoot!.Children.Contains(_search)) _overlayRoot.Children.Add(_search);
        _search.Open(initial);
    }

    private void OpenSearchHit(Wander.Services.SearchHit h, bool openIt)
    {
        string full = Path.Combine(h.Dir, h.Name);
        if (openIt) { if (h.IsDir) Navigate(full); else { string? err = FileLauncher.Open(full); if (err != null) Toast.Show(err, true); } return; }
        if (h.IsDir) Navigate(full); else Navigate(h.Dir + "|" + h.Name);
    }

    // ---------- Color labels ----------
    private void SetLabel(int label)
    {
        var t = Targets();
        if (t.Count == 0) return;
        LabelStore.Set(t.Select(i => i.FullPath), label);
    }

    // ---------- Folder sizes ----------
    private readonly Dictionary<FolderView, System.Threading.CancellationTokenSource> _sizeJobs = new();

    /// <summary>Computes the size of the displayed folders in the background (2 at a time) and updates their row as results come in.</summary>
    private void StartFolderSizes(FolderView v, IEnumerable<FileItem>? only = null)
    {
        if (_sizeJobs.TryGetValue(v, out var old)) old.Cancel();
        var cts = new System.Threading.CancellationTokenSource();
        _sizeJobs[v] = cts;
        if (v.IsInZip) return;           // known from the archive already
        var dirs = (only ?? v.AllShown).Where(i => i.IsDir && !i.IsDrive).ToList();
        if (dirs.Count == 0) return;
        int next = -1;
        async Task Work()
        {
            for (int i; (i = System.Threading.Interlocked.Increment(ref next)) < dirs.Count && !cts.IsCancellationRequested;)
            {
                var d = dirs[i];
                try
                {
                    long size = FolderSizes.Compute(d.FullPath, cts.Token);
                    // after the mouse and the keyboard: thousands of small folders must not slow the window down
                    await Dispatcher.InvokeAsync(() => { if (!cts.IsCancellationRequested) { d.FolderSize = size; d.Touch(); v.OnFolderSized(); } },
                        System.Windows.Threading.DispatcherPriority.Background).Task.ConfigureAwait(false);
                }
                catch (OperationCanceledException) { return; }
                catch { /* the next one */ }
            }
        }
        for (int n = 0; n < 2; n++) _ = Task.Run(Work);
    }

    private async void ComputeSizeOfSelection()
    {
        var dirs = Targets().Where(i => i.IsDir).ToList();
        if (dirs.Count == 0) { Toast.Show(Tr("Select a folder.")); return; }
        StartFolderSizes(_view, dirs);
        if (dirs.Count == 1)
        {
            try
            {
                long s = await FolderSizes.ComputeAsync(dirs[0].FullPath, default);
                Toast.Show($"{dirs[0].Name}: {Format.Size(s)}");
            }
            catch { }
        }
    }

    private bool _sizesOn;

    private void ToggleFolderSizes()
    {
        AppSettings.Current.FolderSizes = !AppSettings.Current.FolderSizes;
        AppSettings.Notify();
    }

    private void ApplyFolderSizesSetting()
    {
        bool on = AppSettings.Current.FolderSizes;
        if (on == _sizesOn) return;
        _sizesOn = on;
        if (on) { StartFolderSizes(_viewL); if (_dual) StartFolderSizes(_viewR); }
        else
        {
            foreach (var cts in _sizeJobs.Values) cts.Cancel();
            foreach (var v in new[] { _viewL, _viewR }) foreach (var it in v.AllShown) if (it.FolderSize >= 0) { it.FolderSize = -1; it.Touch(); }
        }
    }

    // ---------- ZIP ----------
    public void ZipSelection()
    {
        var t = Targets();
        if (t.Count == 0 || _view.IsVirtual) return;
        Enqueue(ArchiveJobs.Zip(t.Select(i => i.FullPath).ToList(), _view.Path));
    }

    /// <summary>A ZIP operation has ended: it can be undone, and what is missing is said.</summary>
    private void OnArchiveFinished(OperationJob job)
    {
        if (job.Made.Length == 0)      // canceled, or failed: said by the operations panel; or files added to an archive
        {
            if (job.State != JobState.Done) return;
            string zip = job.Sources[^1];
            foreach (var v in new[] { _viewL, _viewR }) if (ZipFolder.Split(v.Path, out var shown, out _) && shown.Equals(zip, StringComparison.OrdinalIgnoreCase)) v.Refresh();
            if (job.LeftOut.Count > 0) Dialogs.Info(this, Tr("Incomplete archive"), Tr("These items were not added to {0}: another program is using them, or they cannot be read.", Path.GetFileName(zip)), job.LeftOut);
            return;
        }
        string name = Path.GetFileName(job.Made);
        if (job.Kind == OpKind.Zip)
        {
            _undo.Push(new CreateUndo(Tr("Archive “{0}”", name), new() { job.Made }, new()));
            if (job.LeftOut.Count > 0)
                Dialogs.Info(this, Tr("Incomplete archive"), Tr("{0} was created without these items: another program is using them, or they cannot be read. Keep the originals.", name), job.LeftOut);
            else Toast.Show(Tr("Archive created: {0}", name));
            return;
        }
        _undo.Push(new CreateUndo(Tr("Extraction of “{0}”", name), new() { job.Made }, new()));
        if (job.LeftOut.Count == 0) Toast.Show(Tr("Extracted to: {0}", name));
        else Dialogs.Info(this, Tr("Damaged archive"), Tr("These files are damaged or protected by a password. They were not extracted; the others are in “{0}”.", name), job.LeftOut);
    }

    public void ExtractSelection()
    {
        var zips = Targets().Where(i => !i.IsDir && i.Ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
        if (zips.Count == 0) { Toast.Show(Tr("Select a .zip file.")); return; }
        foreach (var z in zips) Enqueue(ArchiveJobs.Extract(new[] { z.FullPath }));
    }

    // ---------- Nouveau ▸ ----------
    private void NewFromEntry(NewEntry e)
    {
        string dir = _view.Path;
        if (FolderReader.IsVirtual(dir)) return;
        string? name = ShellExtras.CreateNew(dir, e, out string? err);
        if (name == null) { Toast.Show(err ?? Tr("Could not create the item."), true); return; }
        _undo.Push(new CreateUndo(Tr("New file “{0}”", name), new() { Path.Combine(dir, name) }, new()));
        var it = _view.AddCreated(name, false);
        if (it != null) _view.BeginRename(it);
    }

    private void NewShortcut()
    {
        string dir = _view.Path;
        if (FolderReader.IsVirtual(dir)) return;
        string? target = Dialogs.Prompt(this, Tr("Create shortcut"), Tr("Location of the item (path of a file, a folder or an Internet address):"));
        if (string.IsNullOrWhiteSpace(target)) return;
        target = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));
        string baseName = Directory.Exists(target) || File.Exists(target) ? Path.GetFileName(target.TrimEnd('\\')) : Tr("Shortcut");
        if (baseName.Length == 0) baseName = Tr("Shortcut");
        string name = PathUtil.UniqueName(dir, baseName + Tr(" - Shortcut.lnk"), false);
        if (ShellExtras.CreateShortcut(Path.Combine(dir, name), target, out string? err) == null) { Toast.Show(Tr("Could not create the shortcut: {0}", err), true); return; }
        var it = _view.AddCreated(name, false);
        if (it != null) _view.BeginRename(it);
    }

    private void ShortcutToSelection()
    {
        var t = Targets();
        if (t.Count != 1) return;
        string dir = _view.Path;
        string name = PathUtil.UniqueName(dir, t[0].Name + Tr(" - Shortcut.lnk"), false);
        if (ShellExtras.CreateShortcut(Path.Combine(dir, name), t[0].FullPath, out string? err) == null) { Toast.Show(Tr("Could not create the shortcut: {0}", err), true); return; }
        _view.AddCreated(name, false);
    }

    private void ShowForTest()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "--show");
        if (i < 0 || i + 1 >= args.Length) return;
        string what = args[i + 1];
        Dispatcher.BeginInvoke(new Action(() =>
        {
            switch (what)
            {
                case "palette": ShowPalette(); break;
                case "run": ShowRun(); break;
                case "settings": SettingsDialog.Show(this); break;
                case "setup": SetupWindow.Show(this); break;
                case "uninstall": UninstallWindow.Show(this); break;
                case "delete": Enqueue(new OperationJob(OpKind.Recycle, new[] { Environment.GetEnvironmentVariable("WANDER_DELETE_TEST")! })); break;   // the bench's own file
                case "queue":   // the test's own folders: the first copy is held, so that the others wait
                    string work = Environment.GetEnvironmentVariable("WANDER_QUEUE_TEST")!;
                    foreach (var (name, first) in new[] { ("first", true), ("second", false), ("third", false) })
                    {
                        var copy = new OperationJob(OpKind.Copy, new[] { Path.Combine(work, name) }, Path.Combine(work, "out"));
                        if (first) copy.PauseGate.Reset();
                        Enqueue(copy);
                    }
                    Enqueue(ArchiveJobs.Zip(new[] { Path.Combine(work, "fourth") }, Path.Combine(work, "out")));
                    break;
                case "dual": ToggleDualPane(); break;
                case "drives": _side.ClickHeaderForTest("drives"); break;
                case "sizes":
                    LabelStore.Set(new[] { Path.Combine(_view.Path, "src"), Path.Combine(_view.Path, "docs") }, 5);
                    LabelStore.Set(new[] { Path.Combine(_view.Path, "README.md") }, 1);
                    AppSettings.Current.FolderSizes = true; AppSettings.Notify();
                    break;
                case "search": ShowSearch("bulk"); break;
                case "group":
                    AppSettings.Current.GroupBy = "date";
                    ColumnModel.Get("created").Visible = true; ColumnModel.Get("attrs").Visible = true; ColumnModel.Get("dims").Visible = true;
                    ColumnModel.Commit(); AppSettings.Notify();
                    break;
                case "skeleton": _view.ShowSkeletonForTest(); break;
                case "sync": ShowSync(); break;
                case "dupes": ShowDuplicates(); break;
                case "searches": ShowSearch(); break;
                case "checkup": SettingsDialog.Show(this, "checkup"); break;
                case "versions": ShowVersions(); break;
                case "whatsnew": WhatsNew.Show(this, ShowVersions); break;
                case "both":
                    ToggleDualPane(); TogglePreview();
                    _viewL.SelectByName("README.md");
                    break;
            }
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private static readonly (string Label, int Size)[] IconPresets =
    {
        (TrLater("Extra large icons"), 240), (TrLater("Large icons"), 160), (TrLater("Medium icons"), 112), (TrLater("Small icons"), 80),
    };

    /// <summary>Windows tools Explorer offers in its "This PC" ribbon, opened through their normal Windows entry points.</summary>
    private static readonly (string Title, string File, string Args, string Glyph)[] WindowsTools =
    {
        (TrLater("Open Windows Settings"), "ms-settings:", "", "\uE713"),
        (TrLater("Uninstall or change a program"), "appwiz.cpl", "", "\uE74D"),
        (TrLater("Map network drive…"), "rundll32.exe", "shell32.dll,SHHelpShortcuts_RunDLL Connect", "\uE839"),
        (TrLater("Disconnect network drive…"), "rundll32.exe", "shell32.dll,SHHelpShortcuts_RunDLL Disconnect", "\uE839"),
        (TrLater("Disk Cleanup"), "cleanmgr.exe", "", "\uEDA2"),
        (TrLater("Optimize drives"), "dfrgui.exe", "", "\uEDA2"),
        (TrLater("Disk Management"), "diskmgmt.msc", "", "\uEDA2"),
        (TrLater("Computer Management"), "compmgmt.msc", "", "\uE770"),
        (TrLater("Device Manager"), "devmgmt.msc", "", "\uE770"),
        (TrLater("System properties"), "sysdm.cpl", "", "\uE770"),
        (TrLater("Control Panel"), "control.exe", "", "\uE713"),
        (TrLater("Task Manager"), "taskmgr.exe", "", "\uE9D9"),
    };

    private void ApplyIconPreset(int size)
    {
        AppSettings.Current.IconSize = Math.Clamp(size, IconCell.MinSize, IconCell.MaxSize);
        if (AppSettings.Current.View != "icons") SetView("icons"); else AppSettings.Notify();
    }

    private void LaunchTool(string file, string args)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, args) { UseShellExecute = true }); }
        catch (Exception ex) { Toast.Show(Tr("Could not open this file: {0}", ex.Message), true); }
    }

    private partial void ExtraCommands(Action<string, string, string, Action, string, bool> c)
    {
        c(Tr("Undo: {0}", _undo.UndoText ?? Tr("nothing")), "Files", "Ctrl+Z", UndoLast, "\uE7A7", _undo.CanUndo);
        c(Tr("Redo: {0}", _undo.RedoText ?? Tr("nothing")), "Files", "Ctrl+Y", RedoLast, "\uE7A6", _undo.CanRedo);
        c("Rename in bulk", "Files", "F2", BulkRenameSelection, "\uE8AC", _view.SelectedCount > 1);
        c("Zoom in (Icons view)", "View", "Ctrl+Wheel", () => FolderView.Zoom(IconCell.Step), "\uE8A3", true);
        c("Zoom out (Icons view)", "View", "Ctrl+Wheel", () => FolderView.Zoom(-IconCell.Step), "\uE71F", true);
        c("Reset zoom", "View", "Ctrl+0", () => FolderView.Zoom(0), "\uE71F", true);
        foreach (var (label, size) in IconPresets) { string l0 = label; int sz = size; c(l0, "View", "", () => ApplyIconPreset(sz), "\uE8A3", true); }
        c("Select none", "Files", "Esc", () => _view.SelectNone(), "\uE8B3", _view.SelectedCount > 0);
        foreach (var (title, file, args, glyph) in WindowsTools) { string f0 = file, a0 = args; c(title, "Windows", "", () => LaunchTool(f0, a0), glyph, true); }
        c("Open PowerShell here", "Tools", "", () => ShellExtras.OpenPowerShell(_view.Path), "\uE756", _view.Path.Length > 0 && !_view.IsVirtual);
        foreach (var gm in Wander.Core.Grouping.Modes) { string gmode = gm; c(Tr("Group by: {0}", FileHeader.GroupName(gmode)), "View", "", () => { AppSettings.Current.GroupBy = gmode; AppSettings.Notify(); }, "\uE8FD", true); }
        c("Versions and updates…", "Wander", "", ShowVersions, "\uE777", true);
        c("What's new in this version", "Wander", "", () => WhatsNew.Show(this, ShowVersions), "\uE789", true);
        c("Compare the two panes", "Tools", "", ComparePanes, "\uE8F1", _dual);
        c("Save workspace…", "Workspaces", "", SaveWorkspace, "\uE74E", true);
        foreach (var ws in AppSettings.Current.Workspaces.ToList()) { var w0 = ws; c(Tr("Open workspace: {0}", w0.Name), "Workspaces", "", () => OpenWorkspace(w0), "\uE8A7", true); c(Tr("Delete workspace: {0}", w0.Name), "Workspaces", "", () => DeleteWorkspace(w0), "\uE74D", true); }
        c("Keyboard shortcuts", "Wander", "F1", ShowShortcuts, "\uE765", true);
        c("Customize keyboard shortcuts…", "Wander", "", EditShortcuts, "\uE765", true);
        c("Analyze disk usage…", "Tools", "", ShowDiskUsage, "\uEDA2", true);
        c("Find duplicate files…", "Tools", "", ShowDuplicates, "\uE8C8", true);
        c("Synchronize two folders…", "Tools", "", ShowSync, "\uE895", true);
        c("Select by pattern…", "Files", "Num +", () => SelectByPattern(true), "\uE8B3", true);
        c("Deselect by pattern…", "Files", "Num -", () => SelectByPattern(false), "\uE8B3", true);
        c("Search in subfolders", "Search", "Ctrl+E", () => ShowSearch(), "\uE721", true);
        c("Show/hide folder sizes", "View", "", ToggleFolderSizes, "\uE9D9", true);
        c("Calculate size of selected folder", "Files", "", ComputeSizeOfSelection, "\uE9D9", _view.SelectedCount > 0);
        for (int li = 1; li < LabelStore.Palette.Length; li++) { int lv = li; c(Tr("Label: {0}", LabelStore.Palette[li].Name), "Files", "", () => SetLabel(lv), "\uE7C1", _view.SelectedCount > 0); }
        c("Remove label", "Files", "", () => SetLabel(0), "\uE7C1", _view.SelectedCount > 0);
        c("Dual pane (show/hide)", "View", "F3", ToggleDualPane, "\uE89F", true);
        c("Preview and details (show/hide)", "View", "Alt+P", TogglePreview, "\uE8A1", true);
        c("Copy to the other pane", "Dual pane", "F5", () => TransferToOtherPane(false), "\uE8C8", _dual && _view.SelectedCount > 0);
        c("Move to the other pane", "Dual pane", "F6", () => TransferToOtherPane(true), "\uE8C6", _dual && _view.SelectedCount > 0);
        c("Open this folder in the other pane", "Dual pane", "", MirrorToOtherPane, "\uE89F", true);
        c("Switch pane", "Dual pane", "Tab", SwitchPane, "\uE89F", _dual);
    }
}
