using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>What can be done from inside a ZIP file: take everything or a part of it out, copy.</summary>
public partial class MainWindow
{
    private void WireZip(FolderView v) => v.ZipExtractRequested += names => ExtractFromZip(v, names);

    /// <summary>Everything goes to a new folder named after the archive, beside it; a selection, to a folder named after the archive too.</summary>
    private async void ExtractFromZip(FolderView v, IReadOnlyCollection<string>? names)
    {
        if (!ZipFolder.Split(v.Path, out var zip, out _)) return;
        string dir = Path.GetDirectoryName(zip)!, from = v.Path;
        string target = Path.Combine(dir, PathUtil.UniqueName(dir, Path.GetFileNameWithoutExtension(zip), true));
        var damaged = new List<string>();
        Toast.Show(Tr("Extracting…"));
        try
        {
            if (names == null) target = await ShellExtras.UnzipAsync(zip, damaged);
            else if (await Task.Run(() => ZipFolder.ExtractTo(from, names, target, damaged)) == 0)
            {
                try { Directory.Delete(target); } catch { }
                throw new InvalidDataException(Tr("the archive is damaged or protected by a password"));
            }
            if (damaged.Count == 0) Toast.Show(Tr("Extracted to: {0}", Path.GetFileName(target)));
            else Dialogs.Info(this, Tr("Damaged archive"), Tr("These files are damaged or protected by a password. They were not extracted; the others are in “{0}”.", Path.GetFileName(target)), damaged);
        }
        catch (Exception ex) { Toast.Show(Tr("Extraction failed: {0}", ex.Message), true); }
    }

    /// <summary>Ctrl+C inside an archive: the files are extracted to a temporary folder, and those are what gets pasted.</summary>
    private async void CopyFromZip()
    {
        var names = _view.Selected.Select(i => i.Name).ToList();
        if (names.Count == 0) return;
        string from = _view.Path;
        var damaged = new List<string>();
        Toast.Show(Tr("Extracting…"));
        try
        {
            var files = await Task.Run(() => ZipFolder.TakeOut(from, names, damaged));
            if (files.Count == 0) { Toast.Show(Tr("This file is damaged or protected by a password."), true); return; }
            if (!ClipboardFiles.Set(files.ToArray(), false)) Toast.Show(Tr("The clipboard is busy, try again."), true);
            else Toast.Show(Tr("{0} copied", Format.Count(files.Count, "item", "items")));
        }
        catch (Exception ex) { Toast.Show(Tr("Extraction failed: {0}", ex.Message), true); }
    }

    private void BuildZipMenu(ContextMenu menu, List<FileItem> sel)
    {
        if (sel.Count > 0)
        {
            menu.Items.Add(Item(Tr("Open"), "", () => _view.OpenSelection(), "Enter"));
            if (sel.All(s => s.IsDir)) menu.Items.Add(Item(Tr("Open in new tab"), "", () => { foreach (var d in sel) OpenInNewTab(d.FullPath); }));
            if (sel.Count == 1 && !sel[0].IsDir) menu.Items.Add(Item(Tr("Quick look"), "\uE8FF", ShowQuickLook, Tr("Space")));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(Tr("Copy"), "\uE8C8", CopyFromZip, "Ctrl+C"));
            var names = sel.Select(s => s.Name).ToList();
            menu.Items.Add(Item(Tr("Extract selected"), "\uF012", () => ExtractFromZip(_view, names)));
        }
        menu.Items.Add(Item(Tr("Extract all"), "\uF012", () => ExtractFromZip(_view, null)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("Refresh"), "", () => _view.Refresh(), "F5"));
    }
}
