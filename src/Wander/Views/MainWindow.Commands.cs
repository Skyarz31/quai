using System.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

public sealed partial class MainWindow
{
    // ============================================================================================
    //  Keyboard and mouse
    // ============================================================================================

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool ctrl = mods.HasFlag(ModifierKeys.Control), alt = mods.HasFlag(ModifierKeys.Alt), shift = mods.HasFlag(ModifierKeys.Shift);
        bool inText = Keyboard.FocusedElement is TextBox;

        if (SheetTakes(key)) { e.Handled = true; return; }
        if (_sheet is { IsOpen: true }) return;
        if (TryCustomKey(key, mods)) { e.Handled = true; return; }

        // --- raccourcis valables partout ---
        if (ctrl && !alt && !shift && key == Key.K) { ShowPalette(); e.Handled = true; return; }
        if (key == Key.F1 && mods == ModifierKeys.None) { ShowShortcuts(); e.Handled = true; return; }
        if (ctrl && !alt && !shift && key == Key.OemComma) { SettingsDialog.Show(this); e.Handled = true; return; }
        if (ctrl && shift && !alt && key == Key.R) { ShowRun(); e.Handled = true; return; }
        if (ctrl && !shift && !alt && key == Key.N) { ShellExtras.NewWindow(_view.Path); e.Handled = true; return; }
        if ((ctrl && !alt && key == Key.E) || (ctrl && shift && !alt && key == Key.F)) { ShowSearch(); e.Handled = true; return; }
        if (ctrl && !shift && !alt && key == Key.B) { ToggleSidebar(); e.Handled = true; return; }
        if (ctrl && !alt && !shift && key is Key.OemPlus or Key.Add) { FolderView.Zoom(IconCell.Step); e.Handled = true; return; }
        if (ctrl && !alt && !shift && key is Key.OemMinus or Key.Subtract) { FolderView.Zoom(-IconCell.Step); e.Handled = true; return; }
        if (ctrl && !alt && !shift && key is Key.D0 or Key.NumPad0) { FolderView.Zoom(0); e.Handled = true; return; }
        if (HandleSelectionKeys(key, Keyboard.Modifiers)) { e.Handled = true; return; }
        if (key == Key.F4 && !ctrl && !alt) { _crumb.BeginEdit(); e.Handled = true; return; }
        if ((ctrl && !alt && key == Key.L) || (alt && !ctrl && key == Key.D)) { _crumb.BeginEdit(); e.Handled = true; return; }
        if (ctrl && shift && !alt && key == Key.T) { ReopenTab(); e.Handled = true; return; }
        if (ctrl && key == Key.T) { OpenInNewTab(_tab.Path.Length > 0 ? _tab.Path : Known.Home); e.Handled = true; return; }
        if (ctrl && key == Key.W) { if (_active == 1) ToggleDualPane(); else CloseTab(_tabL); e.Handled = true; return; }
        if (ctrl && key == Key.Tab) { CycleTab(shift ? -1 : 1); e.Handled = true; return; }
        if (ctrl && !alt && key is Key.D1 or Key.D2 or Key.D3 && !shift) { SetView(key == Key.D1 ? "details" : key == Key.D2 ? "list" : "icons"); e.Handled = true; return; }
        if (ctrl && key == Key.H) { ToggleHidden(); e.Handled = true; return; }
        if (ctrl && key == Key.F) { FocusFilter(); e.Handled = true; return; }
        if (key == Key.F3 && !ctrl && !alt) { ToggleDualPane(); e.Handled = true; return; }
        if (alt && !ctrl && key == Key.P) { TogglePreview(); e.Handled = true; return; }
        if (_dual && !ctrl && !alt && !shift && key is Key.F5 or Key.F6 && Keyboard.FocusedElement is not TextBox) { TransferToOtherPane(key == Key.F6); e.Handled = true; return; }
        if (_dual && key == Key.Tab && !ctrl && !alt && Keyboard.FocusedElement is not TextBox) { SwitchPane(); e.Handled = true; return; }
        if (key == Key.F5 || (ctrl && key == Key.R)) { _view.Refresh(); e.Handled = true; return; }
        if (alt && key == Key.Left) { GoBack(); e.Handled = true; return; }
        if (alt && key == Key.Right) { GoForward(); e.Handled = true; return; }
        if (alt && key == Key.Up) { GoUp(); e.Handled = true; return; }

        if (inText)
        {
            if (key == Key.Escape && ReferenceEquals(Keyboard.FocusedElement, _filter)) { _filter.Text = ""; _view.FocusList(); e.Handled = true; }
            return;
        }

        // --- list shortcuts ---
        if (ctrl && !shift && key == Key.C) { CopySelection(false); e.Handled = true; }
        else if (ctrl && !shift && key == Key.X) { CopySelection(true); e.Handled = true; }
        else if (ctrl && !shift && key == Key.V) { Paste(); e.Handled = true; }
        else if (ctrl && !shift && key == Key.Z) { UndoLast(); e.Handled = true; }
        else if (ctrl && (key == Key.Y || (shift && key == Key.Z))) { RedoLast(); e.Handled = true; }
        else if (ctrl && !shift && key == Key.A) { _view.SelectAll(); e.Handled = true; }
        else if (ctrl && shift && key == Key.N) { NewFolder(); e.Handled = true; }
        else if (ctrl && shift && key == Key.C) { CopyPath(); e.Handled = true; }
        else if (key == Key.F2) { RenameSelection(); e.Handled = true; }
        else if (key == Key.F10 && shift && !ctrl) { ShowMoreOptionsFromKeyboard(); e.Handled = true; }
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
    //  File operations
    // ============================================================================================

    /// <summary>Not in the test modes, unless the test is about it (with a portable copy: the journal is then in its own folder).</summary>
    private static bool KeepsJournal => !App.Secondary || Environment.GetEnvironmentVariable("WANDER_JOURNAL_TEST") != null;

    /// <summary>Offers to finish file operations that were interrupted by a crash or a power cut.</summary>
    private void RecoverInterruptedOperations()
    {
        var prev = _queue.Journal.Previous;
        if (prev.Count == 0 || !KeepsJournal) return;
        _ = System.Threading.Tasks.Task.Run(() => QueueJournal.RemoveUnfinished(prev));
        prev = prev.Where(e => e.Kind != "None").ToList();
        if (prev.Count == 0) { _queue.Journal.Reset(); return; }
        var names = prev.Select(e => Tr("{0}: {1} → {2}", Tr(e.Kind), Format.Count(e.Sources.Count, "item", "items"), e.DestDir.Length > 0 ? e.DestDir : "…")).ToList();
        bool resume = Dialogs.Confirm(this, Tr("Interrupted operations"),
            Tr("Wander was closed while these operations were running. Resume them? Files already copied are skipped."), names, Tr("Resume"), false);
        _queue.Journal.Reset();
        if (!resume) return;
        foreach (var e in prev)
        {
            if (!Enum.TryParse<OpKind>(e.Kind, out var kind)) continue;
            if (kind is not (OpKind.Zip or OpKind.Extract)) { Enqueue(new OperationJob(kind, e.Sources, e.DestDir) { ResumeMode = true }); continue; }
            // begun again from the start; the folder that was being filled goes to the Recycle Bin, it is not whole
            if (kind == OpKind.Extract && e.Temps is { Count: > 0 } half) Enqueue(new OperationJob(OpKind.Recycle, half.Where(PathUtil.Exists)));
            try { Enqueue(kind == OpKind.Zip ? ArchiveJobs.Zip(e.Sources, e.DestDir) : ArchiveJobs.Extract(e.Sources)); }
            catch (FileNotFoundException) { Toast.Show(Tr("“{0}” no longer exists.", Path.GetFileName(e.Sources[0])), true); }
        }
    }

    /// <summary>Selected items that file commands (copy, delete, rename…) may act on. Computers and shares of the Network are never targets.</summary>
    private List<FileItem> Targets() => _view.IsVirtual && !_view.IsRecycleBin && !_view.IsThisPc ? new() : _view.Selected.Where(i => !i.IsDrive).ToList();

    /// <param name="asker">The Open or Save window it was asked from: questions are shown above it while it is open.</param>
    internal void Enqueue(OperationJob job, Window? asker = null)
    {
        Window Above() => asker is { IsVisible: true } ? asker : this;
        bool several = job.Sources.Count > 1 || job.Sources.Any(p => System.IO.Directory.Exists(PathUtil.ToLong(p)));
        job.ResolveConflict = info => Dispatcher.Invoke(() => ConflictDialog.AskFile(Above(), info, job.Kind == OpKind.Move, several));
        job.SpaceShort = (need, free) => Dispatcher.BeginInvoke(() => Toast.Show(Tr("Not enough room on {0}: {1} needed, {2} free.", System.IO.Path.GetPathRoot(job.DestDir)!.TrimEnd('\\'), Format.Size(need), Format.Size(free)), true));
        job.ResolveFolder = info => Dispatcher.Invoke(() => ConflictDialog.AskFolder(Above(), info, job.Sources.Count > 1));
        job.Replaced = new ReplacedFiles();
        job.Verify = AppSettings.Current.VerifyCopies;
        job.Finished += OnJobFinished;
        _queue.Enqueue(job);
    }

    private void OnJobFinished(OperationJob job)
    {
        if (job.Kind is OpKind.Zip or OpKind.Extract) OnArchiveFinished(job);
        if (_view.IsRecycleBin && job.Kind is OpKind.Recycle or OpKind.Delete) _view.Refresh();
        if (job.IsFinished && !(job.State == JobState.Failed && job.Kind == OpKind.Recycle))      // canceled too: what was already done can be undone
        {
            // Everything reversible feeds "Undo" (Ctrl+Z).
            if (job.Kind == OpKind.Copy && job.CopiedTo.Count > 0)
                _undo.Push(new CreateUndo(job.CopiedTo.Count == 1 ? Tr("Copy “{0}”", Path.GetFileName(job.CopiedTo[0])) : Tr("Copy {0} items", job.CopiedTo.Count), job.CopiedTo.ToList(), job.CopiedFrom.ToList(), false, job.Replaced));
            else if (job.Kind == OpKind.Move && job.Moved.Count + job.MadeFolders.Count > 0)
            {
                foreach (var (from, to) in job.Moved) LabelStore.Move(PathUtil.Plain(from), PathUtil.Plain(to));
                _undo.Push(new MoveUndo(job.Moved.ToList(), job.MadeFolders.ToList(), job.Replaced));
            }
            else if (job.Kind == OpKind.Recycle) { var gone = job.Sources.Where(s => !PathUtil.Exists(s)).ToList(); if (gone.Count > 0) _undo.Push(new RecycleUndo(gone)); }
        }
        if (job.State == JobState.Failed && job.Kind == OpKind.Recycle && job.RecycleFailures.Count > 0)
        {
            // Items Windows refuses to delete at all (in use, no permission…) are explained; the others only lack a Recycle Bin (too large, network).
            var blocked = job.RecycleFailures.Where(p => FileProblem.ProbeDelete(p) != 0 || RunningPrograms.From(p).Count > 0).Select(p => FileProblem.Diagnose(p, null)).ToList();
            var noBin = job.RecycleFailures.Where(p => !blocked.Any(b => b.Path == p)).ToList();
            if (blocked.Count > 0) ShowProblems(job, blocked);
            if (noBin.Count > 0)
            {
                bool ok = Dialogs.Confirm(this, Tr("Permanent deletion"),
                    Tr("Windows could not move these items to the Recycle Bin (too large, network drive or Recycle Bin disabled). Delete them permanently? This cannot be undone."),
                    noBin.Select(Path.GetFileName).Cast<string>().ToList(), Tr("Delete permanently"), true);
                if (ok) Enqueue(new OperationJob(OpKind.Delete, noBin));
            }
        }
        else if (job.State == JobState.Failed && job.Problems.Count > 0)
            ShowProblems(job, job.Problems.ToList());
        else if (job.State == JobState.Failed && job.Errors.Count > 0)
            Toast.Show($"{job.Title}: {job.Errors[0]}" + (job.Errors.Count > 1 ? " " + Tr("(+{0} more)", job.Errors.Count - 1) : ""), true);
    }

    /// <summary>Explains why items failed, and offers to try again (as administrator when a missing permission is the cause).</summary>
    private async void ShowProblems(OperationJob job, List<Problem> problems)
    {
        var protectedOnes = problems.Where(p => p.AdminMayHelp).ToList();
        List<string>? handled = null;
        if (protectedOnes.Count > 0 && await WithCompanionAsync(job, protectedOnes))
        {
            handled = protectedOnes.Select(p => p.Path).ToList();
            problems = problems.Where(p => !p.AdminMayHelp).ToList();
            if (problems.Count == 0) return;
        }
        bool deleting = job.Kind is OpKind.Delete or OpKind.Recycle;
        bool admin = deleting && problems.Any(p => p.AdminMayHelp);
        var answer = ProblemDialog.Show(this, job.Title, problems, canRetry: true, canAdmin: admin);
        if (answer == ProblemAnswer.Retry)
        {
            if (deleting) Enqueue(new OperationJob(job.Kind, problems.Select(p => p.Path).ToList()));
            else Enqueue(job.Retry(handled));
        }
        else if (answer == ProblemAnswer.CloseProgram)
        {
            var progs = problems.SelectMany(p => p.Running).Where(r => r.CanClose).GroupBy(r => r.Pid).Select(g => g.First()).ToList();
            _ = CloseThenRetryAsync();
            async Task CloseThenRetryAsync()
            {
                if (!await CloseProgramsAsync(progs)) return;
                await Task.Delay(300);   // Windows releases the file a moment after the program ends
                if (deleting) Enqueue(new OperationJob(job.Kind, problems.Select(p => p.Path).ToList()));
                else Enqueue(job.Retry(handled));
            }
        }
        else if (answer == ProblemAnswer.RetryAsAdmin)
        {
            var paths = problems.Where(p => p.AdminMayHelp).Select(p => p.Path).ToList();
            bool ok = Dialogs.Confirm(this, Tr("Delete as administrator"),
                Tr("Windows will ask you to confirm. These items will be deleted permanently (not to the Recycle Bin) and this cannot be undone. Wander refuses to touch the Windows folder, drive roots and profile folders."),
                paths.Select(Path.GetFileName).Cast<string>(), Tr("Delete permanently"), true);
            if (!ok) return;
            _ = AdminDeleteAsync(paths);
        }
    }

    /// <summary>
    /// Closes the programs: first politely (like their own close button, so they can ask to save), then, only if the user agrees,
    /// by force. Never for a program of Windows (those never reach here: <see cref="RunningProgram.CanClose"/>). True when all are gone.
    /// </summary>
    internal async Task<bool> CloseProgramsAsync(List<RunningProgram> progs)
    {
        progs = progs.Where(p => p.CanClose).ToList();
        if (progs.Count == 0) return false;
        // Terminus installed and proven genuine (shared key, see TerminusBridge): it closes the programs, with its own protections
        // and its own confirmation before a forced stop. Otherwise Wander does it itself, the same way.
        if (await Task.Run(TerminusBridge.Detect) is { } terminus)
        {
            Toast.Show(progs.Count == 1 ? Tr("Terminus is closing {0}…", progs[0].Name) : Tr("Terminus is closing {0} programs…", progs.Count));
            var answers = await Task.WhenAll(progs.Select(TerminusBridge.CloseAsync));
            if (answers.All(a => a is TerminusBridge.CloseAnswer.Closed or TerminusBridge.CloseAnswer.NotFound))
            {
                Toast.Show(progs.Count == 1 ? Tr("{0} is closed.", progs[0].Name) : Tr("{0} programs are closed.", progs.Count));
                return true;
            }
            if (answers.Any(a => a == TerminusBridge.CloseAnswer.StillRunning)) { Toast.Show(Tr("The program is still running."), true); return false; }
            // Terminus stopped answering: Wander finishes the job itself
        }
        Toast.Show(progs.Count == 1 ? Tr("Closing {0}…", progs[0].Name) : Tr("Closing {0} programs…", progs.Count));
        var asked = await Task.WhenAll(progs.Select(p => RunningPrograms.AskToCloseAsync(p)));
        var left = progs.Where((p, i) => asked[i] == RunningPrograms.CloseResult.StillRunning).ToList();
        if (left.Count > 0)
        {
            bool force = Dialogs.Confirm(this, Tr("Stop the program?"),
                Tr("These programs did not close: they may be waiting for you (to save a document), or have no window to close. Stopping them now loses the work they have not saved."),
                left.Select(p => Tr("{0} (process {1})", p.Name, p.Pid)), Tr("Stop now"), true);
            if (!force) return false;
            var forced = await Task.WhenAll(left.Select(RunningPrograms.ForceAsync));
            if (forced.Any(r => r == RunningPrograms.CloseResult.Refused)) { Toast.Show(Tr("Windows refused to stop the program."), true); return false; }
        }
        Toast.Show(progs.Count == 1 ? Tr("{0} is closed.", progs[0].Name) : Tr("{0} programs are closed.", progs.Count));
        return true;
    }

    /// <summary>
    /// Does the items Windows refused for lack of rights through the administrator companion (which shows the yellow message).
    /// False when it is not set up or not there: the usual window and the Windows prompt follow.
    /// </summary>
    private async Task<bool> WithCompanionAsync(OperationJob job, List<Problem> problems)
    {
        var requests = new List<AdminRequest>();
        if (job.Kind is OpKind.Recycle or OpKind.Delete)
            requests.Add(new AdminRequest { Kind = job.Kind == OpKind.Recycle ? "recycle" : "delete", Paths = problems.Select(p => p.Path).ToList() });
        else
        {
            bool exists = false;
            foreach (var p in problems)
            {
                string? source = job.Sources.FirstOrDefault(s => s.Equals(p.Path, StringComparison.OrdinalIgnoreCase) || PathUtil.IsSubPath(s, p.Path));
                if (source == null) return false;
                string dest = Path.GetFullPath(Path.Combine(job.DestDir, Path.GetRelativePath(Path.GetDirectoryName(source) ?? source, Path.GetDirectoryName(p.Path) ?? p.Path)));
                exists |= PathUtil.Exists(Path.Combine(dest, Path.GetFileName(p.Path)));
                var r = requests.FirstOrDefault(x => x.Dest.Equals(dest, StringComparison.OrdinalIgnoreCase));
                if (r == null) requests.Add(r = new AdminRequest { Kind = job.Kind == OpKind.Copy ? "copy" : "move", Dest = dest });
                r.Paths.Add(p.Path);
            }
            // moved but still at its first place (copied, the original could not be deleted), or a file to replace: the user decides
            if (exists && job.Kind == OpKind.Move) return false;
            if (exists)
            {
                if (!AdminCompanion.IsInstalled) return false;
                if (!Dialogs.Confirm(this, Tr("Replace?"), Tr("Items with the same name already exist in this protected folder. Replace them?"), problems.Select(p => Path.GetFileName(p.Path)), Tr("Replace"), true)) return true;
                foreach (var r in requests) r.Replace = true;
            }
        }
        foreach (var r in requests)
        {
            var answer = await AdminCompanion.AskAsync(r);
            if (answer == null) return false;
            if (!answer.Ok) Toast.Show(answer.Error ?? Tr("Windows refused the operation"), true);
        }
        _view.Refresh();
        return true;
    }

    private async Task AdminDeleteAsync(List<string> paths)
    {
        int rc = await AdminOps.RunElevatedDelete(paths);
        _view.Refresh();
        if (rc == 0) Toast.Show(Tr("Deleted as administrator."), warn: true, seconds: 5);
        else if (rc == -1) Toast.Show(Tr("Cancelled: Windows did not get your confirmation."), true);
        else if (rc == 2) Toast.Show(Tr("Wander refused: this is a protected system location."), true);
        else Toast.Show(Tr("Some items are still there. Another program may be using them."), true);
    }

    public void CopySelection(bool cut)
    {
        if (_view.IsInZip) { if (!cut) CopyFromZip(); return; }
        var t = Targets();
        if (t.Count == 0) return;
        if (cut && _view.IsRecycleBin) { Toast.Show(Tr("Use Restore to take items out of the Recycle Bin."), true); return; }
        if (!ClipboardFiles.Set(t.Select(i => i.FullPath).ToArray(), cut)) Toast.Show(Tr("The clipboard is busy, try again."), true);
        else Toast.Show(cut ? Tr("{0} cut", Format.Count(t.Count, "item", "items")) : Tr("{0} copied", Format.Count(t.Count, "item", "items")));
    }

    public void Paste(string? into = null)
    {
        string dest = into ?? _view.Path;
        if (FolderReader.IsVirtual(dest) || dest.Length == 0) return;
        var copied = ClipboardFiles.Get(out bool cut).ToArray();
        var files = copied.Where(PathUtil.Exists).ToArray();
        if (files.Length == 0) { Toast.Show(copied.Length > 0 ? Tr("These files are no longer where you copied them from.") : Tr("Nothing to paste."), copied.Length > 0); return; }
        if (files.Length < copied.Length) Toast.Show(Tr("Not pasted, no longer there: {0}.", Format.Count(copied.Length - files.Length, "item", "items")), true);
        Enqueue(new OperationJob(cut ? OpKind.Move : OpKind.Copy, files, dest));
        if (cut) { try { Clipboard.Clear(); } catch { } }
    }

    private void OnDropped(string[] paths, string dest, DragDropEffects fx)
    {
        if (dest == FolderReader.RecycleBin) { Enqueue(new OperationJob(OpKind.Recycle, paths)); return; }   // dropped on the Recycle Bin
        string? temporary = VirtualDrop.FolderOf(paths);
        bool intoZip = dest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(PathUtil.ToLong(dest)) || ZipFolder.Split(dest, out _, out _);
        var job = intoZip ? ArchiveJobs.Add(paths, dest) : new OperationJob(fx.HasFlag(DragDropEffects.Move) && temporary == null ? OpKind.Move : OpKind.Copy, paths, dest);
        if (temporary != null) job.Finished += _ => VirtualDrop.Forget(temporary);
        Enqueue(job);
    }

    public void DeleteSelection(bool permanent)
    {
        var t = Targets();
        if (t.Count == 0) return;
        if (_view.IsRecycleBin) { PurgeFromBin(t, false); return; }   // inside the Recycle Bin, delete means delete for good
        DeleteAsked(t, permanent);
    }

    /// <summary>Deletes these items, from the list or from the desktop.</summary>
    internal void DeleteAsked(List<FileItem> t, bool permanent)
    {
        // A running program cannot be deleted (and sent to the Recycle Bin it would keep running from there): say so first,
        // and offer to close it (never for a program of Windows), then delete.
        var blocked = RunningBlockers(t);
        if (blocked.Count > 0)
        {
            var answer = ProblemDialog.Show(this, permanent ? Tr("Permanent deletion") : Tr("Move to Recycle Bin"), blocked, canRetry: false, canAdmin: false);
            if (answer != ProblemAnswer.CloseProgram) return;
            var progs = blocked.SelectMany(p => p.Running).Where(r => r.CanClose).GroupBy(r => r.Pid).Select(g => g.First()).ToList();
            _ = CloseThenDeleteAsync();
            async Task CloseThenDeleteAsync()
            {
                if (!await CloseProgramsAsync(progs)) return;
                await Task.Delay(300);   // Windows releases the file a moment after the program ends
                DeleteItems(t, permanent);
            }
            return;
        }
        DeleteItems(t, permanent);
    }

    /// <summary>The selected programs (.exe…) and folders that a running program is started from, explained.</summary>
    internal static List<Problem> RunningBlockers(List<FileItem> items)
    {
        var res = new List<Problem>();
        foreach (var i in items.Where(i => !i.IsDrive && (i.IsDir || i.Ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) || i.Ext.Equals(".com", StringComparison.OrdinalIgnoreCase) || i.Ext.Equals(".scr", StringComparison.OrdinalIgnoreCase))).Take(50))
        {
            var running = RunningPrograms.From(i.FullPath);
            if (running.Count > 0) res.Add(FileProblem.RunningProblem(i.FullPath, running, new List<string>()));
        }
        return res;
    }

    private void DeleteItems(List<FileItem> t, bool permanent)
    {
        var paths = t.Select(i => i.FullPath).ToList();
        if (permanent)
        {
            bool ok = Dialogs.Confirm(this, Tr("Permanent deletion"),
                t.Count == 1 ? Tr("Permanently delete this item? It cannot be recovered.")
                             : Tr("Permanently delete these {0} items? They cannot be recovered.", t.Count),
                t.Select(i => i.Name), Tr("Delete permanently"), true);
            if (!ok) return;
            Enqueue(new OperationJob(OpKind.Delete, paths));
        }
        else
        {
            if (AppSettings.Current.ConfirmRecycle)
            {
                bool ok = Dialogs.Confirm(this, Tr("Move to Recycle Bin"),
                    t.Count == 1 ? Tr("Move this item to the Recycle Bin?") : Tr("Move these {0} items to the Recycle Bin?", t.Count),
                    t.Select(i => i.Name), Tr("Move to Recycle Bin"), false);
                if (!ok) return;
            }
            Enqueue(new OperationJob(OpKind.Recycle, paths));
        }
    }

    public void RenameSelection()
    {
        var sel = Targets();
        if (sel.Count == 0 || _view.IsRecycleBin) return;
        if (sel.Count > 1) { BulkRenameSelection(); return; }
        _view.BeginRename(sel[0]);
    }

    private async void OnRenameRequested(FileItem item, string newName)
    {
        newName = newName.Trim();
        if (newName == item.Name) return;
        string oldName = item.Name, taken = Path.Combine(item.Dir, newName);
        if (!string.Equals(newName, oldName, StringComparison.OrdinalIgnoreCase) && PathUtil.ValidateName(newName) == null && PathUtil.Exists(taken) && !SameItem.Is(item.FullPath, taken))
        {
            string free = PathUtil.UniqueName(item.Dir, newName, item.IsDir);
            switch (Dialogs.AskNameTaken(this, newName, Directory.Exists(PathUtil.ToLong(taken)), free))
            {
                case ConflictChoice.KeepBoth: newName = free; break;
                case ConflictChoice.Replace:
                    string from = item.FullPath;
                    string? failed = await Task.Run(() => ReplaceUndo.Replace(from, taken));
                    if (failed != null) { Toast.Show(failed, true); return; }
                    _view.ApplyRename(item, newName);
                    LabelStore.Move(from, taken);
                    _undo.Push(new ReplaceUndo(from, taken));
                    return;
                default: return;
            }
        }
        string? err = FileOperations.Rename(item.FullPath, newName);
        bool held = FileOperations.Held;
        if (err != null && FileOperations.LackedRights && await AdminCompanion.AskAsync(new AdminRequest { Kind = "rename", Paths = { item.FullPath }, Name = newName }) is { } renamed)
        {
            if (renamed.Ok) { _view.ApplyRename(item, newName); LabelStore.Move(Path.Combine(item.Dir, oldName), Path.Combine(item.Dir, newName)); return; }
            err = renamed.Error;
        }
        if (err != null && held)
        {
            string path = item.FullPath;
            var looking = Task.Run(() => RunningPrograms.Holders(path));
            if (await Task.WhenAny(looking, Task.Delay(400)) != looking) Toast.Show(Tr("Looking for the program that uses it…"));
            var holders = await looking;
            if (holders.Count > 0)
            {
                var answer = ProblemDialog.ShowHolders(this, item.Name, holders);
                if (answer == ProblemAnswer.Close) return;
                if (answer == ProblemAnswer.CloseProgram)
                {
                    if (!await CloseProgramsAsync(holders)) return;
                    await Task.Delay(300);   // Windows releases the file a moment after the program ends
                }
                OnRenameRequested(item, newName);
                return;
            }
        }
        if (err != null)
        {
            Toast.Show(err, true);
            _view.BeginRename(item);
            return;
        }
        _view.ApplyRename(item, newName);
        LabelStore.Move(Path.Combine(item.Dir, oldName), Path.Combine(item.Dir, newName));
        _undo.Push(new RenameUndo(new() { (Path.Combine(item.Dir, oldName), Path.Combine(item.Dir, newName)) }));
    }

    public void NewFolder() => Create(true);
    public void NewFile() => Create(false);

    private async void Create(bool folder)
    {
        string dir = _view.Path;
        if (FolderReader.IsVirtual(dir)) return;
        string? err = folder ? FileOperations.CreateFolder(dir, out string name) : FileOperations.CreateFile(dir, out name);
        if (err != null && FileOperations.LackedRights && await AdminCompanion.AskAsync(new AdminRequest { Kind = folder ? "folder" : "file", Dest = dir, Name = name }) is { } made)
        {
            if (made.Ok) { if (_view.Path == dir) _view.AddCreated(name, folder); return; }
            err = made.Error;
        }
        if (err != null) { Toast.Show(err, true); return; }
        // names re-read: CreateFolder / CreateFile filled in `name`
        string created = folder ? name : name;
        _undo.Push(new CreateUndo(folder ? Tr("New folder “{0}”", created) : Tr("New file “{0}”", created), new() { Path.Combine(dir, created) }, null, folder));
        var it = _view.AddCreated(created, folder);
        if (it != null) _view.BeginRename(it);
    }

    public void CopyPath()
    {
        var t = Targets();
        string text = t.Count > 0 ? string.Join("\r\n", t.Select(i => "\"" + i.FullPath + "\"")) : "\"" + _view.Path + "\"";
        ClipboardFiles.SetText(text);
        Toast.Show(Tr("Path copied."));
    }

    public void ShowProperties()
    {
        var t = _view.Selected;
        if (t.Count > 0) FileLauncher.Properties(t[0].FullPath);
        else if (!_view.IsVirtual) FileLauncher.Properties(_view.Path);
    }

    // ============================================================================================
    //  Bulk rename and undo / redo
    // ============================================================================================

    public async void BulkRenameSelection()
    {
        var sel = Targets();
        if (sel.Count < 2) { Toast.Show(Tr("Select at least two items.")); return; }
        var entries = sel.Select(i => new RenameEntry(i.Dir, i.Name, i.IsDir, i.Modified)).ToList();
        var plan = BulkRenameDialog.Show(this, entries);
        if (plan == null) return;
        string? err = null;
        var done = await Task.Run(() => BulkRename.Apply(plan, out err));      // thousands of names, or a slow drive: the window stays alive
        if (err != null) Toast.Show(Tr("Renaming stopped: {0}", err), true);
        if (done.Count > 0)
        {
            foreach (var (from, to) in done) LabelStore.Move(from, to);
            _undo.Push(new RenameUndo(done));
            Toast.Show(Tr("{0} renamed (Ctrl+Z to undo).", Format.Count(done.Count, "item", "items")));
            _view.Refresh();
        }
    }

    public void UndoLast()
    {
        Unwind(true);
    }

    private bool _unwinding;

    /// <summary>Undo or redo beside the window: putting files back on another drive takes as long as moving them did.</summary>
    private async void Unwind(bool undo)
    {
        if (_unwinding) { Toast.Show(Tr("The last undo is still running.")); return; }
        _unwinding = true;
        var slow = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        slow.Tick += (_, _) => { slow.Stop(); Toast.Show(undo ? Tr("Undoing…") : Tr("Redoing…"), seconds: 60); };
        slow.Start();
        try
        {
            string? done = null;
            string? err = await Task.Run(() => undo ? _undo.Undo(out done) : _undo.Redo(out done));
            if (err != null) Toast.Show(err, true);          // some items may have moved all the same
            else Toast.Show(undo ? Tr("Undone: {0}", done) : Tr("Redone: {0}", done));
        }
        catch (Exception ex) { Toast.Show(ex.Message, true); }
        finally { slow.Stop(); _unwinding = false; }
        _viewL.Refresh(); if (_dual) _viewR.Refresh();
    }

    public void RedoLast()
    {
        Unwind(false);
    }
}
