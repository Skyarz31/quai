using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Quai.Core;

namespace Quai.Services;

/// <summary>A file action that can be undone and then redone. Permanent deletions never enter it.</summary>
public abstract class UndoAction
{
    public abstract string Description { get; }
    /// <summary>Returns null if everything went well, otherwise a message.</summary>
    public abstract string? Undo();
    public abstract string? Redo();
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

    public void Push(UndoAction a)
    {
        _undo.Add(a); _redo.Clear();
        if (_undo.Count > Max) _undo.RemoveAt(0);
        Changed?.Invoke();
    }

    public string? Undo(out string? done)
    {
        done = null;
        if (_undo.Count == 0) return Tr("Nothing to undo.");
        var a = _undo[^1];
        string? err = a.Undo();
        if (err != null) return err;
        _undo.RemoveAt(_undo.Count - 1); _redo.Add(a);
        done = a.Description;
        Changed?.Invoke();
        return null;
    }

    public string? Redo(out string? done)
    {
        done = null;
        if (_redo.Count == 0) return Tr("Nothing to redo.");
        var a = _redo[^1];
        string? err = a.Redo();
        if (err != null) return err;
        _redo.RemoveAt(_redo.Count - 1); _undo.Add(a);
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
    public MoveUndo(List<(string From, string To)> moved) => _moved = moved;
    public override string Description => _moved.Count == 1 ? Tr("Move “{0}”", Path.GetFileName(_moved[0].From)) : Tr("Move {0} items", _moved.Count);

    private static string? Do(IEnumerable<(string From, string To)> pairs)
    {
        foreach (var (from, to) in pairs)
        {
            if (!PathUtil.Exists(from)) return Tr("“{0}” no longer exists.", Path.GetFileName(from));
            if (PathUtil.Exists(to)) return Tr("“{0}” already exists at the original location.", Path.GetFileName(to));
            try
            {
                Directory.CreateDirectory(PathUtil.ToLong(Path.GetDirectoryName(to)!));
                if (Directory.Exists(PathUtil.ToLong(from))) Directory.Move(PathUtil.ToLong(from), PathUtil.ToLong(to));
                else File.Move(PathUtil.ToLong(from), PathUtil.ToLong(to));
            }
            catch (Exception ex) { return ex.Message; }
        }
        return null;
    }

    public override string? Undo() => Do(_moved.Select(m => (m.To, m.From)));
    public override string? Redo() => Do(_moved);
}

/// <summary>Copy or creation: undo = move the created items to the Recycle Bin; redo = copy them again from the source.</summary>
public sealed class CreateUndo : UndoAction
{
    private readonly string _label;
    private readonly List<string> _created;
    private readonly List<(string Source, string Dest)> _origins; // to redo a copy
    private readonly bool _isFolderCreation;
    public CreateUndo(string label, List<string> created, List<(string Source, string Dest)>? origins = null, bool isFolderCreation = false)
    { _label = label; _created = created; _origins = origins ?? new(); _isFolderCreation = isFolderCreation; }
    public override string Description => _label;

    public override string? Undo()
    {
        var existing = _created.Where(PathUtil.Exists).ToList();
        if (existing.Count == 0) return null;
        var failed = FileOperations.RecycleNow(existing);
        return failed.Count == 0 ? null : Tr("Could not move “{0}” to the Recycle Bin.", Path.GetFileName(failed[0]));
    }

    public override string? Redo()
    {
        foreach (var path in _created)
        {
            if (PathUtil.Exists(path)) return Tr("“{0}” already exists.", Path.GetFileName(path));
            try
            {
                var origin = _origins.FirstOrDefault(o => string.Equals(o.Dest, path, StringComparison.OrdinalIgnoreCase));
                if (origin.Source != null && PathUtil.Exists(origin.Source))
                {
                    if (Directory.Exists(PathUtil.ToLong(origin.Source))) CopyDir(origin.Source, path); else File.Copy(PathUtil.ToLong(origin.Source), PathUtil.ToLong(path));
                }
                else if (_isFolderCreation) Directory.CreateDirectory(PathUtil.ToLong(path));
                else { Directory.CreateDirectory(PathUtil.ToLong(Path.GetDirectoryName(path)!)); using (File.Create(PathUtil.ToLong(path))) { } }
            }
            catch (Exception ex) { return ex.Message; }
        }
        return null;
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
    public RecycleUndo(List<string> paths) => _paths = paths;
    public override string Description => _paths.Count == 1 ? Tr("Delete “{0}”", Path.GetFileName(_paths[0])) : Tr("Delete {0} items", _paths.Count);

    public override string? Undo()
    {
        var missing = RecycleBin.Restore(_paths);
        return missing.Count == 0 ? null : Tr("“{0}” was not found in the Recycle Bin (emptied?).", Path.GetFileName(missing[0]));
    }

    public override string? Redo()
    {
        var failed = FileOperations.RecycleNow(_paths.Where(PathUtil.Exists).ToList());
        return failed.Count == 0 ? null : Tr("Could not move “{0}” to the Recycle Bin.", Path.GetFileName(failed[0]));
    }
}

/// <summary>Restore from the Recycle Bin through the Windows Shell object (no undocumented API).</summary>
public static class RecycleBin
{
    /// <summary>Restores the given original paths. Returns those that were not found.</summary>
    public static List<string> Restore(IReadOnlyList<string> originals)
    {
        var notFound = new List<string>(originals);
        try
        {
            var t = Type.GetTypeFromProgID("Shell.Application");
            if (t == null) return notFound;
            dynamic shell = Activator.CreateInstance(t)!;
            dynamic bin = shell.NameSpace(10); // ssfBITBUCKET
            // most recently deleted first: if several items share the same original path, restore the last one
            var items = new List<(dynamic Item, string Orig, DateTime Deleted)>();
            foreach (dynamic item in bin.Items())
            {
                string loc = bin.GetDetailsOf(item, 1);
                string name = item.Name;
                string real = Path.GetExtension((string)item.Path);   // the real extension (the displayed name may hide it)
                string full = Path.Combine(loc, name);
                if (real.Length > 0 && !full.EndsWith(real, StringComparison.OrdinalIgnoreCase)) full += real;
                DateTime.TryParse((string)bin.GetDetailsOf(item, 2), out var deleted);
                items.Add((item, full, deleted));
            }
            foreach (var orig in originals)
            {
                var m = items.Where(i => string.Equals(i.Orig, orig, StringComparison.OrdinalIgnoreCase)).OrderByDescending(i => i.Deleted).FirstOrDefault();
                if (m.Item == null) continue;
                try { m.Item.InvokeVerb("undelete"); }
                catch
                {
                    foreach (dynamic v in m.Item.Verbs())
                    {
                        string vn = ((string)v.Name).Replace("&", "");
                        if (vn.Contains("estor", StringComparison.OrdinalIgnoreCase) || vn.Contains("estaur", StringComparison.OrdinalIgnoreCase)) { v.DoIt(); break; }
                    }
                }
                notFound.Remove(orig);
            }
        }
        catch { }
        // restoration is asynchronous on the Windows side: wait a moment before checking
        for (int i = 0; i < 20 && notFound.Any(o => !PathUtil.Exists(o) && originals.Contains(o)) && notFound.Count < originals.Count; i++) System.Threading.Thread.Sleep(50);
        return notFound.Where(o => !PathUtil.Exists(o)).ToList();
    }
}
