using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Wander.Core;

namespace Wander.Services;

/// <summary>A file action that can be undone and then redone. Permanent deletions never enter it.</summary>
public abstract class UndoAction
{
    public abstract string Description { get; }
    /// <summary>Returns null if everything went well, otherwise a message.</summary>
    public abstract string? Undo();
    public abstract string? Redo();
    /// <summary>After a failure: some of the items were treated all the same.</summary>
    public virtual bool Partly => false;
}

public sealed class UndoStack
{
    private readonly List<UndoAction> _undo = new(), _redo = new();
    private const int Max = 100;
    public event Action? Changed;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoText => _undo.Count > 0 ? _undo[^1].Description : null;
    public string? RedoText => _redo.Count > 0 ? _redo[^1].Description : null;

    private readonly object _gate = new();      // an undo may last (another drive): it runs beside the window, and an operation may end meanwhile

    public void Push(UndoAction a)
    {
        lock (_gate)
        {
            _undo.Add(a); _redo.Clear();
            if (_undo.Count > Max) _undo.RemoveAt(0);
        }
        Changed?.Invoke();
    }

    private UndoAction? _stuck;
    private string? _stuckOn;

    /// <summary>The first failure keeps the action, to try again. The same failure again leaves it aside: it must not block the older ones for ever.</summary>
    private string Failed(UndoAction a, string err, List<UndoAction> from, List<UndoAction> to)
    {
        if (!ReferenceEquals(_stuck, a) || _stuckOn != err) { _stuck = a; _stuckOn = err; return err; }
        _stuck = null; _stuckOn = null;
        lock (_gate) { from.Remove(a); if (a.Partly) to.Add(a); }
        Changed?.Invoke();
        return err + " " + Tr("This action is left aside: the same keys now act on the one before.");
    }

    public string? Undo(out string? done)
    {
        done = null;
        UndoAction a;
        lock (_gate) { if (_undo.Count == 0) return Tr("Nothing to undo."); a = _undo[^1]; }
        string? err = a.Undo();
        if (err != null) return Failed(a, err, _undo, _redo);
        _stuck = null;
        lock (_gate) { _undo.Remove(a); _redo.Add(a); }
        done = a.Description;
        Changed?.Invoke();
        return null;
    }

    public string? Redo(out string? done)
    {
        done = null;
        UndoAction a;
        lock (_gate) { if (_redo.Count == 0) return Tr("Nothing to redo."); a = _redo[^1]; }
        string? err = a.Redo();
        if (err != null) return Failed(a, err, _redo, _undo);
        _stuck = null;
        lock (_gate) { _redo.Remove(a); _undo.Add(a); }
        done = a.Description;
        Changed?.Invoke();
        return null;
    }
}

/// <summary>Rename(s): undo = put the old names back (in two steps, like the application).</summary>
public sealed class RenameUndo : UndoAction
{
    private readonly List<(string From, string To)> _pairs;
    public RenameUndo(List<(string From, string To)> pairs) => _pairs = pairs;
    public override string Description => _pairs.Count == 1 ? Tr("Rename “{0}”", Path.GetFileName(_pairs[0].From)) : Tr("Rename {0} items", _pairs.Count);

    private static string? Run(IReadOnlyList<(string From, string To)> pairs)
    {
        var plan = pairs.Select(p => new RenamePlan(new RenameEntry(Path.GetDirectoryName(p.From)!, Path.GetFileName(p.From), Directory.Exists(PathUtil.ToLong(p.From)), default), Path.GetFileName(p.To), null)).ToList();
        foreach (var p in pairs) if (!PathUtil.Exists(p.From)) return Tr("“{0}” no longer exists.", Path.GetFileName(p.From));
        BulkRename.Apply(plan, out var err);
        return err;
    }

    public override string? Undo() => Run(_pairs.Select(p => (p.To, p.From)).ToList());
    public override string? Redo() => Run(_pairs);
}

/// <summary>Move(s): undo = put each item back at its original location (if it is free).</summary>
public sealed class MoveUndo : UndoAction
{
    private readonly List<(string From, string To)> _moved;
    private readonly bool[] _back;      // items at their first place again: a second try only treats the others
    private readonly List<(string From, string To)> _folders;      // made at the destination: gone from the first place, even when they were empty
    private readonly ReplacedFiles? _replaced;
    public MoveUndo(List<(string From, string To)> moved, List<(string From, string To)>? folders = null, ReplacedFiles? replaced = null)
    {
        _moved = moved; _back = new bool[moved.Count];
        _folders = folders ?? new(); _replaced = replaced;
    }
    public override bool Partly => _back.Distinct().Count() == 2;
    public override string Description => _moved.Count == 1 || _folders.Count == 1 && _moved.Count == 0 ? Tr("Move “{0}”", Path.GetFileName((_moved.Count == 1 ? _moved : _folders)[0].From)) : Tr("Move {0} items", _moved.Count);

    /// <summary>One item that cannot move does not stop the others.</summary>
    private string? Do(bool back)
    {
        string? first = null;
        if (!back) _replaced?.PutAway();
        foreach (var (from, to) in _folders)      // from the top down
        {
            string gone = back ? to : from, made = PathUtil.ToLong(back ? from : to);
            if (Directory.Exists(made) || !Directory.Exists(PathUtil.ToLong(gone))) continue;
            try { Directory.CreateDirectory(made); File.SetAttributes(made, File.GetAttributes(PathUtil.ToLong(gone))); } catch { }
        }
        for (int i = 0; i < _moved.Count; i++)
        {
            if (_back[i] == back) continue;
            string? err = MoveOne(back ? _moved[i].To : _moved[i].From, back ? _moved[i].From : _moved[i].To);
            if (err == null) _back[i] = back; else first ??= err;
        }
        for (int i = _folders.Count - 1; i >= 0; i--)      // only the empty ones go
        {
            string gone = PathUtil.ToLong(back ? _folders[i].To : _folders[i].From);
            try { if (Directory.Exists(gone) && !Directory.EnumerateFileSystemEntries(gone).Any()) { File.SetAttributes(gone, FileAttributes.Normal); Directory.Delete(gone); } } catch { }
        }
        if (back) first ??= _replaced?.PutBack();
        return first;
    }

    private static string? MoveOne(string from, string to)
    {
        {
            if (!PathUtil.Exists(from)) return Tr("“{0}” no longer exists.", Path.GetFileName(from));
            if (PathUtil.Exists(to)) return Tr("“{0}” already exists at the original location.", Path.GetFileName(to));
            try
            {
                Directory.CreateDirectory(PathUtil.ToLong(Path.GetDirectoryName(to)!));
                if (Directory.Exists(PathUtil.ToLong(from))) PathUtil.MoveDir(PathUtil.ToLong(from), PathUtil.ToLong(to));
                else File.Move(PathUtil.ToLong(from), PathUtil.ToLong(to));
            }
            catch (Exception ex) { return ex.Message; }
        }
        return null;
    }

    public override string? Undo() => Do(true);
    public override string? Redo() => Do(false);
}

/// <summary>Copy or creation: undo = move the created items to the Recycle Bin; redo = take them out of it, or copy them again from the source.</summary>
public sealed class CreateUndo : UndoAction
{
    private readonly string _label;
    private readonly List<string> _created;
    private readonly Dictionary<string, string> _origins = new(StringComparer.OrdinalIgnoreCase);   // created item → its source, to redo a copy
    private readonly bool _isFolderCreation, _isCopy;
    private List<string> _binned = new();
    private readonly ReplacedFiles? _replaced;

    public CreateUndo(string label, List<string> created, List<(string Source, string Dest)>? origins = null, bool isFolderCreation = false, ReplacedFiles? replaced = null)
    {
        _replaced = replaced;
        _label = label; _isFolderCreation = isFolderCreation; _isCopy = origins != null;
        // a copied folder stands for all it contains
        var all = created.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _created = created.Where(p => !Above(p).Any(all.Contains)).ToList();
        foreach (var (source, dest) in origins ?? new()) if (source.Length > 0) _origins[dest] = source;
    }

    private static IEnumerable<string> Above(string p)
    {
        for (string? d = Path.GetDirectoryName(p); !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d)) yield return d;
    }

    public override string Description => _label;
    public override bool Partly => _binned.Count > 0 && _binned.Count < _created.Count;

    public override string? Undo()
    {
        var existing = _created.Where(PathUtil.Exists).ToList();
        if (existing.Count == 0) return _replaced?.PutBack();
        var failed = FileOperations.RecycleNow(existing);
        _binned = _binned.Concat(existing.Except(failed)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string? back = _replaced?.PutBack();
        return failed.Count == 0 ? back : Tr("Could not move “{0}” to the Recycle Bin.", Path.GetFileName(failed[0]));
    }

    public override string? Redo()
    {
        string? first = null;
        var latest = RecycleBinStore.Latest(_binned);      // before the files they replaced join them in the bin, under the same names
        _replaced?.PutAway();
        var left = _binned.Where(PathUtil.Exists).ToList();
        if (left.Count > 0) first = Tr("“{0}” already exists.", Path.GetFileName(left[0]));
        // as they were when they were undone, with what the user had written in them; what is no longer in the bin is made again
        foreach (var path in _binned.Except(left).ToList())
            if (!(latest.TryGetValue(path, out var b) && RecycleBinStore.Restore(new[] { b }).Count == 0) && Again(path) is { } err) { first ??= err; left.Add(path); }
        _binned = left;
        return first;
    }

    private string? Again(string path)
    {
        try
        {
            if (_origins.TryGetValue(path, out var source) && PathUtil.Exists(source))
            {
                if (Directory.Exists(PathUtil.ToLong(source))) CopyDir(source, path); else File.Copy(PathUtil.ToLong(source), PathUtil.ToLong(path));
            }
            else if (_isCopy) return Tr("“{0}” no longer exists.", Path.GetFileName(source ?? path));     // never an empty file in the place of the copy
            else if (_isFolderCreation) Directory.CreateDirectory(PathUtil.ToLong(path));
            else { Directory.CreateDirectory(PathUtil.ToLong(Path.GetDirectoryName(path)!)); using (File.Create(PathUtil.ToLong(path))) { } }
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    private static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(PathUtil.ToLong(dst));
        foreach (var f in Directory.EnumerateFiles(PathUtil.ToLong(src))) File.Copy(f, Path.Combine(PathUtil.ToLong(dst), Path.GetFileName(f)));
        foreach (var d in Directory.EnumerateDirectories(PathUtil.ToLong(src))) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }
}

/// <summary>Move to the Recycle Bin: undo = "Restore" from the Windows Recycle Bin; redo = move back to the Recycle Bin.</summary>
public sealed class RecycleUndo : UndoAction
{
    private readonly List<string> _paths;
    private List<string> _left;      // still in the bin: a second try only looks for these
    public RecycleUndo(List<string> paths) { _paths = paths; _left = paths; }
    public override string Description => _paths.Count == 1 ? Tr("Delete “{0}”", Path.GetFileName(_paths[0])) : Tr("Delete {0} items", _paths.Count);
    public override bool Partly => _left.Count > 0 && _left.Count < _paths.Count;

    public override string? Undo()
    {
        _left = RecycleBin.Restore(_left);
        return _left.Count == 0 ? null : Tr("“{0}” was not found in the Recycle Bin (emptied?).", Path.GetFileName(_left[0]));
    }

    public override string? Redo()
    {
        var failed = FileOperations.RecycleNow(_paths.Where(PathUtil.Exists).ToList());
        _left = _paths.Except(failed).ToList();
        return failed.Count == 0 ? null : Tr("Could not move “{0}” to the Recycle Bin.", Path.GetFileName(failed[0]));
    }
}

/// <summary>A rename that took the place of another item: undo = put the old name back, then the replaced item out of the Recycle Bin.</summary>
public sealed class ReplaceUndo : UndoAction
{
    private readonly string _from, _to;
    private bool _named;      // the old name is back already: a second try only looks for the replaced item
    public ReplaceUndo(string from, string to) { _from = from; _to = to; }
    public override string Description => Tr("Rename “{0}”", Path.GetFileName(_from));

    /// <summary>The item at <paramref name="to"/> goes to the Recycle Bin, never away for good; it comes back if the rename fails. Null when all went well.</summary>
    public static string? Replace(string from, string to)
    {
        if (!PathUtil.Exists(from)) return Tr("“{0}” no longer exists.", Path.GetFileName(from));
        if (PathUtil.Exists(to))
        {
            FileOperations.RecycleNow(new[] { to });
            if (PathUtil.Exists(to)) return Tr("Could not move “{0}” to the Recycle Bin.", Path.GetFileName(to));
        }
        string? err = FileOperations.Rename(from, Path.GetFileName(to));
        if (err != null) RecycleBin.Restore(new[] { to });
        return err;
    }

    public override string? Undo()
    {
        if (!_named && FileOperations.Rename(_to, Path.GetFileName(_from)) is { } err) return err;
        _named = true;
        if (RecycleBin.Restore(new[] { _to }).Count > 0) return Tr("“{0}” was not found in the Recycle Bin (emptied?).", Path.GetFileName(_to));
        _named = false;
        return null;
    }

    public override string? Redo() => Replace(_from, _to);
}

/// <summary>Restore from the Recycle Bin, read directly from disk (see <see cref="RecycleBinStore"/>).</summary>
public static class RecycleBin
{
    /// <summary>Restores the given original paths. Returns those that were not found or could not be restored.</summary>
    public static List<string> Restore(IReadOnlyList<string> originals) => RecycleBinStore.Restore(originals);
}
