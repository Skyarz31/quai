using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// The files a copy or a move replaces, kept in the Recycle Bin. The bin receives a second name (hard link) of the file, and only then does the new one
/// take its place: at no moment is the name missing. Where that is not possible (another kind of drive, no room in the bin, file of OneDrive that is only online…) the file is
/// replaced for good, like in the Windows explorer, and the question says so beforehand.
/// </summary>
public sealed class ReplacedFiles
{
    /// <summary>A replaced file still takes its place on the disk: below this, a copy that used to fit might not any more.</summary>
    internal const long FreeSpaceKept = 5L << 30;

    private readonly object _gate = new();
    private readonly FastRecycle.Session _bin = new();
    private readonly List<(string Path, BinInfo Bin)> _kept = new();

    private bool _room;

    public int Count { get { lock (_gate) return _kept.Count; } }

    /// <summary>Whether this file would go to the bin (asked before the question is shown).</summary>
    public static bool CanKeep(string path) => Room(path) && new FastRecycle.Session().Takes(path);

    private static bool Room(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(PathUtil.Plain(path))!).AvailableFreeSpace > FreeSpaceKept; } catch { return false; }
    }

    /// <summary>Null: not kept, it will be lost.</summary>
    internal BinInfo? Keep(string path)
    {
        path = PathUtil.Plain(path);
        lock (_gate)
        {
            if (_kept.Count % 64 == 0) _room = Room(path);      // asked now and then: thousands of small files in a row
            if (!_room || _bin.Link(path) is not { } b) return null;
            _kept.Add((path, b));
            return b;
        }
    }

    /// <summary>The file was not replaced after all: its second name goes.</summary>
    internal void Forget(BinInfo b, string path)
    {
        lock (_gate) _kept.RemoveAll(k => k.Bin == b);
        if (!File.Exists(PathUtil.ToLong(path))) return;      // never the last name of a file
        try { File.Delete(b.DataPath); File.Delete(b.InfoPath); } catch { }
    }

    /// <summary>Undo: each file comes back where its name is free again. Null when all went well.</summary>
    internal string? PutBack()
    {
        lock (_gate)
        {
            string? first = null;
            foreach (var k in _kept.ToList())
            {
                if (PathUtil.Exists(k.Path)) { first ??= Tr("“{0}” already exists at the original location.", Path.GetFileName(k.Path)); continue; }
                if (!File.Exists(k.Bin.DataPath) || RecycleBinStore.Restore(new[] { k.Bin }).Count > 0) first ??= Tr("“{0}” was not found in the Recycle Bin (emptied?).", Path.GetFileName(k.Path));
                else _away.Add(k.Path);
                _kept.Remove(k);
            }
            return first;
        }
    }

    private readonly List<string> _away = new();      // put back by an undo: they leave again with a redo

    /// <summary>Redo: they make room again.</summary>
    internal void PutAway()
    {
        lock (_gate)
        {
            foreach (var p in _away) if (File.Exists(PathUtil.ToLong(p)) && _bin.Take(p) is { } b) _kept.Add((p, b));
            _away.Clear();
        }
    }
}
