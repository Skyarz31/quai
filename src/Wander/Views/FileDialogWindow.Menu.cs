using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>The right-click menu of an Open or Save window: what is needed to put files in order before choosing one.</summary>
public sealed partial class FileDialogWindow
{
    private void ShowMenu(FileItem? clicked)
    {
        var m = BuildMenu(clicked == null ? new() : _view.Selected);
        if (m.Items.Count == 0) return;
        m.PlacementTarget = _view; m.Placement = PlacementMode.MousePoint;
        if (_menuInViewForTest) { m.Placement = PlacementMode.Relative; m.HorizontalOffset = 60; m.VerticalOffset = 20; }
        m.IsOpen = true;
    }

    internal bool _menuInViewForTest;

    internal ContextMenu BuildMenu(List<FileItem> sel)
    {
        var m = new ContextMenu();
        void Add(string header, string glyph, Action click, string keys = "", bool on = true) => m.Items.Add(MainWindow.Item(header, glyph, click, keys, on));
        bool real = !FolderReader.IsVirtual(_view.Path);
        var paths = sel.Select(i => i.FullPath).ToList();
        if (sel.Count > 0)
        {
            var one = sel.Count == 1 ? sel[0] : null;
            if (one is { IsDir: true }) Add(Tr("Open"), "\uE8E5", () => Go(one.FullPath), "Enter");
            else if (sel.All(i => !i.IsDir)) Add(_okText, "\uE73E", () => { if (one != null) _name.Text = one.Name; _ = AcceptAsync(); }, "Enter", _d.Mode == FileDialogMode.Open);
            if (one is { IsDir: true }) Add(Tr("Add to favorites"), "\uE734", () => _side.AddFavorite(one.FullPath));
            if (sel.All(i => !i.IsDrive))
            {
                m.Items.Add(new Separator());
                Add(Tr("Cut"), "\uE8C6", () => ToClipboard(paths, true), "Ctrl+X");
                Add(Tr("Copy"), "\uE8C8", () => ToClipboard(paths, false), "Ctrl+C");
                Add(Tr("Rename"), "\uE8AC", () => _view.BeginRename(one!), "F2", one != null);
                Add(Tr("Delete"), "\uE74D", () => Delete(sel));
            }
            m.Items.Add(new Separator());
            Add(Tr("Copy path"), "\uE71B", () => ClipboardFiles.SetText(string.Join("\r\n", paths.Select(p => "\"" + p + "\""))));
            Add(Tr("Properties"), "\uE946", () => FileLauncher.Properties(paths[0]));
            return m;
        }
        if (real)
        {
            Add(Tr("New folder"), "\uE8F4", NewFolder, "Ctrl+Shift+N");
            Add(Tr("Paste"), "\uE77F", Paste, "Ctrl+V", ClipboardFiles.HasFiles() && Main != null);
            m.Items.Add(new Separator());
        }
        Add(Tr("Refresh"), "\uE72C", () => _view.Refresh(), "F5");
        if (real) Add(Tr("Properties"), "\uE946", () => FileLauncher.Properties(_view.Path));
        return m;
    }

    /// <summary>Copies and deletions go through the queue of the main window (often hidden): they can be undone there.</summary>
    private static MainWindow? Main => Application.Current.MainWindow as MainWindow;

    private void ToClipboard(IReadOnlyList<string> paths, bool cut) { if (!ClipboardFiles.Set(paths.ToArray(), cut)) Note(Tr("The clipboard is busy, try again.")); }

    private void Paste()
    {
        var files = ClipboardFiles.Get(out bool cut).Where(PathUtil.Exists).ToArray();
        if (files.Length == 0) { Note(Tr("Nothing to paste.")); return; }
        Run(new OperationJob(cut ? OpKind.Move : OpKind.Copy, files, _view.Path));
        if (cut) { try { Clipboard.Clear(); } catch (System.Runtime.InteropServices.COMException) { } }
    }

    private void Delete(List<FileItem> sel)
    {
        var running = MainWindow.RunningBlockers(sel);
        if (running.Count > 0) { Note(running[0].Name + ": " + running[0].Reason); return; }
        if (AppSettings.Current.ConfirmRecycle && !Dialogs.Confirm(this, Tr("Move to Recycle Bin"), sel.Count == 1 ? Tr("Move this item to the Recycle Bin?") : Tr("Move these {0} items to the Recycle Bin?", sel.Count), sel.Select(i => i.Name), Tr("Move to Recycle Bin"), false)) return;
        if (_d.Mode == FileDialogMode.Open && sel.Any(i => i.Name == _name.Text)) _name.Text = "";
        Run(new OperationJob(OpKind.Recycle, sel.Select(i => i.FullPath)));
    }

    private void Run(OperationJob job)
    {
        if (Main is not { } main) return;
        job.Finished += j => Dispatcher.BeginInvoke(() =>
        {
            if (!IsLoaded) return;
            _view.Refresh();
            if (j.State == JobState.Failed && j.Errors.Count > 0) Note(j.Errors[0]);
        });
        main.Enqueue(job, this);
    }
}
