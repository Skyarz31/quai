using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Security.Principal;
using System.Text;

namespace Wander.Core;

/// <summary>What the Recycle Bin remembers about one deleted item.</summary>
public sealed class BinInfo
{
    /// <summary>Full path the item had before it was deleted.</summary>
    public string Original { get; init; } = "";
    public DateTime Deleted { get; init; }
    /// <summary>The "$I…" record holding the original path and the deletion time.</summary>
    public string InfoPath { get; init; } = "";
    /// <summary>The "$R…" file or folder holding the data.</summary>
    public string DataPath { get; init; } = "";
}

/// <summary>
/// The Windows Recycle Bin, read and managed directly on disk (no Explorer window, no shell object).
/// Each drive has <c>X:\$Recycle.Bin\&lt;user SID&gt;</c>; a deleted item is a pair: <c>$I…</c> (record) and <c>$R…</c> (data).
/// Everything here only touches the current user's own bin folders.
/// </summary>
public static class RecycleBinStore
{
    private const string BinFolder = "$Recycle.Bin";

    /// <summary>The current user's bin folders (one per drive that has one).</summary>
    public static List<string> Folders()
    {
        var res = new List<string>();
        string? sid = null;
        try { sid = WindowsIdentity.GetCurrent().User?.Value; } catch { }
        if (sid == null) return res;
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType is not (DriveType.Fixed or DriveType.Removable) || !d.IsReady) continue;
                string dir = Path.Combine(d.Name, BinFolder, sid);
                if (Directory.Exists(dir)) res.Add(dir);
            }
            catch { }
        }
        return res;
    }

    /// <summary>Every deleted item, as list rows (original name, real data path, deletion date…).</summary>
    public static List<FileItem> List(bool includeHidden = true)
    {
        var res = new List<FileItem>();
        foreach (var folder in Folders())
        {
            var data = new Dictionary<string, (bool IsDir, long Length, DateTime Modified, FileAttributes Attr)>(StringComparer.OrdinalIgnoreCase);
            var infos = new List<string>();
            try
            {
                var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, RecurseSubdirectories = false };
                var en = new FileSystemEnumerable<(string Name, bool IsDir, long Length, DateTime Modified, FileAttributes Attr)>(folder,
                    (ref FileSystemEntry e) => (e.FileName.ToString(), e.IsDirectory, e.IsDirectory ? -1 : e.Length, e.LastWriteTimeUtc.LocalDateTime, e.Attributes), opt);
                foreach (var e in en)
                {
                    if (e.Name.StartsWith("$R", StringComparison.OrdinalIgnoreCase)) data[e.Name.Substring(2)] = (e.IsDir, e.Length, e.Modified, e.Attr);
                    else if (e.Name.StartsWith("$I", StringComparison.OrdinalIgnoreCase)) infos.Add(e.Name);
                }
            }
            catch { continue; }

            foreach (var iname in infos)
            {
                string key = iname.Substring(2);
                if (!data.TryGetValue(key, out var d)) continue;   // orphan record
                var rec = ReadRecord(Path.Combine(folder, iname));
                if (rec == null) continue;
                string original = rec.Value.Path;
                string dir = Path.GetDirectoryName(original) ?? "";
                string name = Path.GetFileName(original);
                if (name.Length == 0) name = key;
                var item = new FileItem(dir, name, d.IsDir)
                {
                    Path2 = Path.Combine(folder, "$R" + key),
                    Attributes = d.Attr & ~FileAttributes.Hidden & ~FileAttributes.System,
                    Bin = new BinInfo { Original = original, Deleted = rec.Value.Deleted, InfoPath = Path.Combine(folder, iname), DataPath = Path.Combine(folder, "$R" + key) },
                    Modified = d.Modified,
                    Created = rec.Value.Deleted,
                };
                if (d.IsDir) { item.Size = -1; item.FolderSize = rec.Value.Size; }
                else item.Size = d.Length >= 0 ? d.Length : rec.Value.Size;
                res.Add(item);
            }
        }
        return res;
    }

    /// <summary>Parses a "$I" record: version 1 (fixed 520-byte path) or version 2 (length-prefixed path).</summary>
    public static (string Path, long Size, DateTime Deleted)? ReadRecord(string infoPath)
    {
        try
        {
            byte[] b = File.ReadAllBytes(infoPath);
            if (b.Length < 24) return null;
            long version = BitConverter.ToInt64(b, 0);
            long size = BitConverter.ToInt64(b, 8);
            long ft = BitConverter.ToInt64(b, 16);
            string path;
            if (version == 2)
            {
                if (b.Length < 28) return null;
                int chars = BitConverter.ToInt32(b, 24);
                int bytes = Math.Clamp(chars * 2, 0, b.Length - 28);
                path = Encoding.Unicode.GetString(b, 28, bytes);
            }
            else if (version == 1) path = Encoding.Unicode.GetString(b, 24, b.Length - 24);
            else return null;
            int nul = path.IndexOf('\0');
            if (nul >= 0) path = path.Substring(0, nul);
            if (path.Length == 0) return null;
            DateTime deleted = ft > 0 ? DateTime.FromFileTimeUtc(ft).ToLocalTime() : DateTime.MinValue;
            return (path, size, deleted);
        }
        catch { return null; }
    }

    /// <summary>Restores the given items to where they were deleted from. Returns the error messages (empty: all restored).</summary>
    /// <param name="where">Receives where each restored item is now.</param>
    public static List<string> Restore(IEnumerable<BinInfo> items, List<string>? where = null)
    {
        var errors = new List<string>();
        foreach (var it in items)
        {
            try
            {
                string dest = it.Original;
                string? parent = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(PathUtil.ToLong(parent));
                dest = FreeName(dest);
                string src = PathUtil.ToLong(it.DataPath), to = PathUtil.ToLong(dest);
                if (Directory.Exists(src)) PathUtil.MoveDir(src, to); else File.Move(src, to);
                try { File.Delete(it.InfoPath); } catch { }
                where?.Add(dest);
            }
            catch (Exception ex) { errors.Add(Path.GetFileName(it.Original) + ": " + ex.Message); }
        }
        return errors;
    }

    /// <summary>The path, or "name (restored).ext" if something already has that name: a restore never overwrites.</summary>
    internal static string FreeName(string path)
    {
        if (!PathUtil.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path) ?? "", name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        for (int i = 1; ; i++)
        {
            string cand = Path.Combine(dir, $"{name} ({Tr("restored")}{(i > 1 ? " " + i : "")}){ext}");
            if (!PathUtil.Exists(cand)) return cand;
        }
    }

    /// <summary>Restores by original path (for "Undo"): the most recently deleted match wins. Returns the paths not found or not restored.</summary>
    public static List<string> Restore(IReadOnlyList<string> originals)
    {
        var bin = Latest(originals);
        return originals.Where(o => !bin.TryGetValue(o, out var m) || Restore(new[] { m }).Count > 0).ToList();
    }

    /// <summary>For each original path, the item deleted last.</summary>
    internal static Dictionary<string, BinInfo> Latest(IReadOnlyList<string> originals)
    {
        var want = new HashSet<string>(originals, StringComparer.OrdinalIgnoreCase);
        var found = new Dictionary<string, BinInfo>(StringComparer.OrdinalIgnoreCase);
        if (want.Count > 0)
            foreach (var b in List().Where(i => i.Bin != null).Select(i => i.Bin!))
                if (want.Contains(b.Original) && !(found.TryGetValue(b.Original, out var m) && m.Deleted >= b.Deleted)) found[b.Original] = b;
        return found;
    }

    /// <summary>Every file behind the bin (data + records), to hand to the delete engine.</summary>
    public static List<string> AllPaths()
    {
        var res = new List<string>();
        foreach (var f in Folders())
        {
            try { res.AddRange(Directory.EnumerateFileSystemEntries(f)); }
            catch { }
        }
        return res;
    }

    /// <summary>Paths to delete to remove these items for good: the data and its record.</summary>
    public static List<string> PathsOf(IEnumerable<FileItem> items) =>
        items.Where(i => i.Bin != null).SelectMany(i => new[] { i.Bin!.DataPath, i.Bin.InfoPath }).ToList();
}
