using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Wander.Core;
using Wander.Native;
using Wander.Services;

namespace Wander.Views;

/// <summary>Wander's right-click menu on the files, folders and shortcuts of the desktop. Copies and deletions go through the main window, which can undo them.</summary>
internal static class DesktopMenu
{
    private static ContextMenu? _open;

    public static void Show(MainWindow main, DesktopPick pick)
    {
        if (_open != null) _open.IsOpen = false;
        // a window of one invisible point where the mouse is: it holds the keyboard for the menu and gives it the scale of that screen
        var root = new Border();
        var anchor = new HwndSource(new HwndSourceParameters("Wander desktop menu") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80 /* not in the taskbar */, PositionX = pick.X, PositionY = pick.Y, Width = 1, Height = 1 }) { RootVisual = root };
        var paths = pick.Paths;
        bool oneFolder = paths.Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1;     // yours and the one of all accounts look like one desktop
        Task<ShellContextMenu?>? native = oneFolder ? ShellContextMenu.CreateAsync(paths, false, false, anchor.Handle) : null;
        bool more = false;
        var menu = Build(main, paths, pick.Rename);
        if (native != null)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(MainWindow.Item(Tr("Show more options"), "\uE712", () => { more = true; _ = ShowMoreAsync(native, anchor, root, pick); }));
        }
        menu.Closed += (_, _) => main.Dispatcher.BeginInvoke(() =>
        {
            if (more) return;
            _ = native?.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result?.DisposeAsync(); });
            anchor.Dispose();
        });
        Open(menu, anchor, root, pick);
    }

    private static void Open(ContextMenu menu, HwndSource anchor, Border root, DesktopPick pick)
    {
        var at = anchor.CompositionTarget!.TransformFromDevice.Transform(new Point(pick.X, pick.Y));
        menu.PlacementTarget = root; menu.Placement = PlacementMode.AbsolutePoint; menu.HorizontalOffset = at.X; menu.VerticalOffset = at.Y;
        menu.MaxHeight = SystemParameters.WorkArea.Height - 40;
        _open = menu;
        menu.Closed += (_, _) => { if (ReferenceEquals(_open, menu)) _open = null; };
        DesktopClicks.BringToFront(anchor.Handle);
        menu.IsOpen = true;
    }

    /// <summary>The whole Windows menu, drawn by Wander: 7-Zip, OneDrive, Defender…</summary>
    private static async Task ShowMoreAsync(Task<ShellContextMenu?> native, HwndSource anchor, Border root, DesktopPick pick)
    {
        ShellContextMenu? s = null;
        try { s = await native; } catch { }
        if (s == null || s.Items.Count == 0) { s?.DisposeAsync(); anchor.Dispose(); Say(Tr("Windows did not give a menu for this item.")); return; }
        var menu = new ContextMenu();
        foreach (var n in s.Items) menu.Items.Add(MainWindow.ToWpf(n, s, pick.Rename));
        menu.Closed += (_, _) => { s.DisposeAsync(); root.Dispatcher.BeginInvoke(anchor.Dispose); };
        Open(menu, anchor, root, pick);
    }

    internal static ContextMenu Build(MainWindow main, IReadOnlyList<string> paths, Action rename)
    {
        var m = new ContextMenu();
        void Add(string header, string glyph, Action click, string keys = "", bool on = true) => m.Items.Add(MainWindow.Item(header, glyph, click, keys, on));
        string? one = paths.Count == 1 ? paths[0] : null;
        bool folder = one != null && Directory.Exists(one);
        string ext = one == null || folder ? "" : Path.GetExtension(one).ToLowerInvariant();
        string? target = ext == ".lnk" ? FileLauncher.ShortcutTarget(one!) : null;
        bool program = ext is ".exe" or ".bat" or ".cmd" || (target != null && Path.GetExtension(target).ToLowerInvariant() is ".exe" or ".bat" or ".cmd");

        Add(Tr("Open"), "\uE8E5", () => { foreach (var p in paths) OpenOne(main, p); }, "Enter");
        if (program) Add(Tr("Run as administrator"), "\uE7EF", () => FileLauncher.RunAsAdmin(one!));
        if (one != null && !folder && !program && ext is not (".lnk" or ".url")) m.Items.Add(MainWindow.OpenWithMenu(one));
        if (target != null && Path.GetDirectoryName(target) is { Length: > 0 } where) Add(Tr("Open file location"), "\uE8B7", () => main.OpenFromOutside(where + "|" + target));
        m.Items.Add(new Separator());
        Add(Tr("Cut"), "\uE8C6", () => Set(true));
        Add(Tr("Copy"), "\uE8C8", () => Set(false));
        if (folder) Add(Tr("Paste into this folder"), "\uE77F", () => PasteInto(main, one!), "", ClipboardFiles.HasFiles());
        Add(Tr("Rename"), "\uE8AC", rename, "", one != null);
        Add(Tr("Delete"), "\uE74D", () => { main.DeleteAsked(paths.Select(p => new FileItem(Path.GetDirectoryName(p)!, Path.GetFileName(p), Directory.Exists(p))).ToList(), false); });
        m.Items.Add(new Separator());
        if (Path.GetDirectoryName(paths[0]) is { } dir) Add(Tr("Compress to ZIP"), "\uF012", () => Run(main, ArchiveJobs.Zip(paths.ToList(), dir)));
        if (ext == ".zip") Add(Tr("Extract all"), "\uF012", () => Run(main, ArchiveJobs.Extract(new[] { one! })));
        if (folder) Add(Tr("Open in Terminal"), "\uE756", () => ShellExtras.OpenTerminal(one!));
        Add(Tr("Copy path"), "\uE71B", () => ClipboardFiles.SetText(string.Join("\r\n", paths.Select(p => "\"" + p + "\""))));
        Add(Tr("Properties"), "\uE946", () => FileLauncher.Properties(paths[0]));
        return m;

        void Set(bool cut) { if (!ClipboardFiles.Set(paths.ToArray(), cut)) Say(Tr("The clipboard is busy, try again.")); }
    }

    private static void OpenOne(MainWindow main, string path)
    {
        if (Directory.Exists(path)) { main.OpenFromOutside(path); return; }
        if (Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase) && FileLauncher.ShortcutTarget(path) is { } t && Directory.Exists(t)) { main.OpenFromOutside(t); return; }
        if (FileLauncher.Open(path) is { } error) Say(Tr("Could not open this file: {0}", error));
    }

    private static void PasteInto(MainWindow main, string folder)
    {
        var files = ClipboardFiles.Get(out bool cut).Where(PathUtil.Exists).ToArray();
        if (files.Length == 0) { Say(Tr("Nothing to paste.")); return; }
        Run(main, new OperationJob(cut ? OpKind.Move : OpKind.Copy, files, folder));
        if (cut) { try { Clipboard.Clear(); } catch (System.Runtime.InteropServices.COMException) { } }
    }

    /// <summary>The main window is often hidden: it comes up when the work lasts, to show it, and when something went wrong.</summary>
    private static async void Run(MainWindow main, OperationJob job)
    {
        job.Finished += j => main.Dispatcher.BeginInvoke(() => { if (j.State == JobState.Failed) main.OpenFromOutside(""); });
        main.Enqueue(job);
        await Task.Delay(1500);
        if (!job.IsFinished) main.OpenFromOutside("");
    }

    private static void Say(string text) => Dialogs.Info(null, "Wander", text);
}
