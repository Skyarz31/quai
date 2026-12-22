using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>The Recycle Bin, inside Wander: restore, delete for good, empty. Nothing here opens the Windows Explorer.</summary>
public sealed partial class MainWindow
{
    private void WireRecycleBin(FolderView v)
    {
        v.RestoreSelectedRequested += RestoreSelected;
        v.RestoreAllRequested += RestoreAll;
        v.EmptyBinRequested += EmptyBin;
    }

    private void RestoreSelected() => RestoreItems(_view.Selected.Where(i => i.Bin != null).ToList());

    private void RestoreAll() => RestoreItems(_view.AllShown.Where(i => i.Bin != null).ToList());

    private async void RestoreItems(List<FileItem> items)
    {
        var infos = items.Select(i => i.Bin).Where(b => b != null).Select(b => b!).ToList();
        if (infos.Count == 0) { Toast.Show(Tr("Nothing to restore.")); return; }
        List<string> errors;
        try { errors = await Task.Run(() => RecycleBinStore.Restore(infos)); }
        catch (Exception ex) { errors = new List<string> { ex.Message }; }
        int ok = infos.Count - errors.Count;
        if (errors.Count > 0) Toast.Show(Tr("Could not restore everything: {0}", errors[0]), true);
        else Toast.Show(Tr("{0} restored.", Format.Count(ok, "item", "items")));
        _viewL.Refresh(); if (_dual) _viewR.Refresh();
    }

    /// <summary>Permanently deletes items of the Recycle Bin (after asking).</summary>
    private void PurgeFromBin(List<FileItem> items, bool everything)
    {
        var paths = everything ? RecycleBinStore.AllPaths() : RecycleBinStore.PathsOf(items);
        if (paths.Count == 0) return;
        bool ok = Dialogs.Confirm(this, Tr("Permanent deletion"),
            everything ? Tr("Permanently delete everything in the Recycle Bin? It cannot be recovered.")
            : items.Count == 1 ? Tr("Permanently delete this item? It cannot be recovered.")
            : Tr("Permanently delete these {0} items? They cannot be recovered.", items.Count),
            items.Take(12).Select(i => i.Name), everything ? Tr("Empty Recycle Bin") : Tr("Delete permanently"), true);
        if (!ok) return;
        Enqueue(new OperationJob(OpKind.Delete, paths));
    }

    private void EmptyBin()
    {
        var all = _view.IsRecycleBin ? _view.AllShown.ToList() : RecycleBinStore.List();
        if (all.Count == 0) { Toast.Show(Tr("The Recycle Bin is already empty.")); return; }
        PurgeFromBin(all, true);
    }
}
