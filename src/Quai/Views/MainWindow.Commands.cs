using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

public sealed partial class MainWindow
{
    // ============================================================================================
    //  Clavier et souris
    // ============================================================================================

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool ctrl = mods.HasFlag(ModifierKeys.Control), alt = mods.HasFlag(ModifierKeys.Alt), shift = mods.HasFlag(ModifierKeys.Shift);
        bool inText = Keyboard.FocusedElement is TextBox;

        // --- raccourcis valables partout ---
        if (ctrl && !alt && !shift && key == Key.K) { ShowPalette(); e.Handled = true; return; }
        if (ctrl && shift && !alt && key == Key.R) { ShowRun(); e.Handled = true; return; }
        if (ctrl && !shift && !alt && key == Key.N) { ShellExtras.NewWindow(_view.Path); e.Handled = true; return; }
        if (ctrl && !shift && !alt && key == Key.B) { ToggleSidebar(); e.Handled = true; return; }
        if (key == Key.F4 && !ctrl && !alt) { _crumb.BeginEdit(); e.Handled = true; return; }
        if ((ctrl && !alt && key == Key.L) || (alt && !ctrl && key == Key.D)) { _crumb.BeginEdit(); e.Handled = true; return; }
        if (ctrl && key == Key.T) { OpenInNewTab(_tab.Path.Length > 0 ? _tab.Path : Known.Home); e.Handled = true; return; }
        if (ctrl && key == Key.W) { CloseTab(_tab); e.Handled = true; return; }
        if (ctrl && key == Key.Tab) { CycleTab(shift ? -1 : 1); e.Handled = true; return; }
        if (ctrl && !alt && key is Key.D1 or Key.D2 or Key.D3 && !shift) { SetView(key == Key.D1 ? "details" : key == Key.D2 ? "list" : "icons"); e.Handled = true; return; }
        if (ctrl && key == Key.H) { ToggleHidden(); e.Handled = true; return; }
        if (ctrl && key == Key.F) { _filter.Focus(); _filter.SelectAll(); e.Handled = true; return; }
        if (key == Key.F5 || (ctrl && key == Key.R)) { _view.Refresh(); e.Handled = true; return; }
        if (alt && key == Key.Left) { GoBack(); e.Handled = true; return; }
        if (alt && key == Key.Right) { GoForward(); e.Handled = true; return; }
        if (alt && key == Key.Up) { GoUp(); e.Handled = true; return; }

        if (inText)
        {
            if (key == Key.Escape && ReferenceEquals(Keyboard.FocusedElement, _filter)) { _filter.Text = ""; _view.FocusList(); e.Handled = true; }
            return;
        }

        // --- raccourcis de la liste ---
        if (ctrl && !shift && key == Key.C) { CopySelection(false); e.Handled = true; }
        else if (ctrl && !shift && key == Key.X) { CopySelection(true); e.Handled = true; }
        else if (ctrl && !shift && key == Key.V) { Paste(); e.Handled = true; }
        else if (ctrl && !shift && key == Key.A) { _view.SelectAll(); e.Handled = true; }
        else if (ctrl && shift && key == Key.N) { NewFolder(); e.Handled = true; }
        else if (ctrl && shift && key == Key.C) { CopyPath(); e.Handled = true; }
        else if (key == Key.F2) { RenameSelection(); e.Handled = true; }
        else if (key == Key.Delete) { DeleteSelection(shift); e.Handled = true; }
        else if (key == Key.Enter && alt) { ShowProperties(); e.Handled = true; }
        else if (key == Key.Enter && !ctrl && !shift) { _view.OpenSelection(); e.Handled = true; }
        else if (key == Key.Back) { GoUp(); e.Handled = true; }
        else if (key == Key.Escape) { _view.SelectNone(); e.Handled = true; }
    }

    private void OnMouseNav(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1) { GoBack(); e.Handled = true; }
        else if (e.ChangedButton == MouseButton.XButton2) { GoForward(); e.Handled = true; }
    }

    // ============================================================================================
    //  Opérations de fichiers
    // ============================================================================================

    private List<FileItem> Targets() => _view.Selected.Where(i => !i.IsDrive).ToList();

    private void Enqueue(OperationJob job)
    {
        job.ResolveConflict = info => Dialogs.AskConflict(this, info);
        job.Finished += OnJobFinished;
        _queue.Enqueue(job);
    }

    private void OnJobFinished(OperationJob job)
    {
        if (job.State == JobState.Failed && job.Kind == OpKind.Recycle && job.RecycleFailures.Count > 0)
        {
            var names = job.RecycleFailures.Select(Path.GetFileName).Cast<string>().ToList();
            bool ok = Dialogs.Confirm(this, "Suppression définitive",
                "Windows n'a pas pu placer ces éléments dans la corbeille (trop volumineux, disque réseau ou corbeille désactivée). Les supprimer définitivement ? Cette action est irréversible.",
                names, "Supprimer définitivement", true);
            if (ok) Enqueue(new OperationJob(OpKind.Delete, job.RecycleFailures.ToList()));
        }
        else if (job.State == JobState.Failed && job.Errors.Count > 0)
            Toast.Show($"{job.Title} : {job.Errors[0]}" + (job.Errors.Count > 1 ? $" (+{job.Errors.Count - 1} autre(s))" : ""), true);
    }

    public void CopySelection(bool cut)
    {
        var t = Targets();
        if (t.Count == 0) return;
        if (!ClipboardFiles.Set(t.Select(i => i.FullPath).ToArray(), cut)) Toast.Show("Le presse-papiers est occupé, réessayez.", true);
        else Toast.Show(cut ? $"{Format.Count(t.Count, "élément coupé", "éléments coupés")}" : $"{Format.Count(t.Count, "élément copié", "éléments copiés")}");
    }

    public void Paste(string? into = null)
    {
        string dest = into ?? _view.Path;
        if (dest == FolderReader.ThisPc || dest.Length == 0) return;
        var files = ClipboardFiles.Get(out bool cut).Where(PathUtil.Exists).ToArray();
        if (files.Length == 0) { Toast.Show("Rien à coller."); return; }
        Enqueue(new OperationJob(cut ? OpKind.Move : OpKind.Copy, files, dest));
        if (cut) { try { Clipboard.Clear(); } catch { } }
    }

    private void OnDropped(string[] paths, string dest, DragDropEffects fx)
    {
        Enqueue(new OperationJob(fx.HasFlag(DragDropEffects.Move) ? OpKind.Move : OpKind.Copy, paths, dest));
    }

    public void DeleteSelection(bool permanent)
    {
        var t = Targets();
        if (t.Count == 0) return;
        var paths = t.Select(i => i.FullPath).ToList();
        if (permanent)
        {
            bool ok = Dialogs.Confirm(this, "Suppression définitive",
                t.Count == 1 ? "Supprimer définitivement cet élément ? Il ne pourra pas être récupéré."
                             : $"Supprimer définitivement ces {t.Count} éléments ? Ils ne pourront pas être récupérés.",
                t.Select(i => i.Name), "Supprimer définitivement", true);
            if (!ok) return;
            Enqueue(new OperationJob(OpKind.Delete, paths));
        }
        else Enqueue(new OperationJob(OpKind.Recycle, paths));
    }

    public void RenameSelection()
    {
        var sel = Targets();
        if (sel.Count == 0) return;
        if (sel.Count > 1) { Toast.Show("Sélectionnez un seul élément pour le renommer (renommage en masse : phase 2)."); return; }
        _view.BeginRename(sel[0]);
    }

    private void OnRenameRequested(FileItem item, string newName)
    {
        newName = newName.Trim();
        if (newName == item.Name) return;
        string? err = FileOperations.Rename(item.FullPath, newName);
        if (err != null)
        {
            Toast.Show(err, true);
            _view.BeginRename(item);
            return;
        }
        _view.ApplyRename(item, newName);
    }

    public void NewFolder() => Create(true);
    public void NewFile() => Create(false);

    private void Create(bool folder)
    {
        string dir = _view.Path;
        if (dir == FolderReader.ThisPc) return;
        string? err = folder ? FileOperations.CreateFolder(dir, out string name) : FileOperations.CreateFile(dir, out name);
        name = folder ? name : name;
        if (err != null) { Toast.Show(err, true); return; }
        // re-lecture des noms : CreateFolder / CreateFile ont rempli `name`
        string created = folder ? name : name;
        var it = _view.AddCreated(created, folder);
        if (it != null) _view.BeginRename(it);
    }

    public void CopyPath()
    {
        var t = Targets();
        string text = t.Count > 0 ? string.Join("\r\n", t.Select(i => "\"" + i.FullPath + "\"")) : "\"" + _view.Path + "\"";
        ClipboardFiles.SetText(text);
        Toast.Show("Chemin copié.");
    }

    public void ShowProperties()
    {
        var t = _view.Selected;
        if (t.Count > 0) FileLauncher.Properties(t[0].FullPath);
        else if (_view.Path != FolderReader.ThisPc) FileLauncher.Properties(_view.Path);
    }
}
