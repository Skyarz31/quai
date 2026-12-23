using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// The inside of a ZIP file, walked through like a folder: "C:\x\photos.zip\2024" is a place of Wander. Read only. A file that is opened, previewed
/// or copied is first extracted to a temporary folder, which is emptied after a day.
/// </summary>
public static class ZipFolder
{
    /// <summary>Is this path a ZIP file or something inside one?</summary>
    public static bool Is(string path) => Split(path, out _, out _);

    /// <summary>Cuts "C:\x\a.zip\docs\b" into the archive and what is inside ("docs\b", "" for the archive itself).</summary>
    public static bool Split(string path, out string zip, out string inner)
    {
        zip = inner = "";
        for (int from = 0; ;)
        {
            int at = path.IndexOf(".zip", from, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return false;
            from = at + 4;
            if (from < path.Length && path[from] != '\\') continue;
            string file = path.Substring(0, from);
            if (!File.Exists(PathUtil.ToLong(file))) continue;         // a folder may be called "something.zip"
            zip = file; inner = path.Substring(from).Trim('\\');
            return true;
        }
    }

    // ---------- what is inside ----------

    private sealed class Tree
    {
        public string Stamp = "";
        public readonly Dictionary<string, Node> Folders = new(StringComparer.OrdinalIgnoreCase);
    }
    private sealed class Node
    {
        public readonly Dictionary<string, (bool Dir, long Size, DateTime Date)> Items = new(StringComparer.OrdinalIgnoreCase);
        public long Total;
    }

    private static readonly object Gate = new();
    private static (string Zip, Tree Tree)? _last;           // going from folder to folder does not read the archive again

    private static string Stamp(string zip) { var f = new FileInfo(PathUtil.ToLong(zip)); return $"{f.Length}|{f.LastWriteTimeUtc.Ticks}"; }

    private static Tree Read(string zip, CancellationToken ct)
    {
        string stamp = Stamp(zip);
        lock (Gate) if (_last is { } l && string.Equals(l.Zip, zip, StringComparison.OrdinalIgnoreCase) && l.Tree.Stamp == stamp) return l.Tree;
        var tree = new Tree { Stamp = stamp };
        tree.Folders[""] = new Node();
        using (var za = Open(zip))
            foreach (var e in za.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var parts = Parts(e.FullName);
                if (parts == null) continue;
                bool folder = e.FullName.EndsWith('/') || e.FullName.EndsWith('\\');
                string at = "";
                for (int i = 0; i < parts.Count; i++)
                {
                    var node = tree.Folders[at];
                    bool dir = i < parts.Count - 1 || folder;
                    node.Total += folder ? 0 : e.Length;
                    var date = e.LastWriteTime.DateTime;
                    if (!node.Items.TryGetValue(parts[i], out var known) || (dir && i == parts.Count - 1)) node.Items[parts[i]] = (dir, dir ? -1 : e.Length, date);
                    else if (dir && known.Dir && known.Date < date) node.Items[parts[i]] = known with { Date = date };
                    if (!dir) break;
                    at = at.Length == 0 ? parts[i] : at + "\\" + parts[i];
                    if (!tree.Folders.ContainsKey(at)) tree.Folders[at] = new Node();
                }
            }
        lock (Gate) _last = (zip, tree);
        return tree;
    }

    /// <summary>Folders and name of an entry, as Windows can hold them; null for one that would leave the archive ("../x") or has no name.</summary>
    internal static List<string>? Parts(string name)
    {
        var parts = name.Split('/', '\\').Where(p => p.Length > 0 && p != ".").ToList();
        return parts.Count == 0 || parts.Contains("..") ? null : parts.Select(ShellExtras.SafeName).ToList();
    }

    internal static ZipArchive Open(string zip) =>
        new(new FileStream(PathUtil.ToLong(zip), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), ZipArchiveMode.Read, false, new NameEncoding());

    /// <summary>The items of a folder of the archive, not sorted. Throws like a folder of the disk.</summary>
    public static List<FileItem> List(string path, CancellationToken ct)
    {
        if (!Split(path, out var zip, out var inner)) throw new DirectoryNotFoundException();
        Tree tree;
        try { tree = Read(zip, ct); }
        catch (InvalidDataException) { throw new IOException(Tr("This ZIP file is damaged, or is not one.")); }
        if (!tree.Folders.TryGetValue(inner, out var node)) throw new DirectoryNotFoundException();
        return node.Items.Select(i => new FileItem(path, i.Key, i.Value.Dir)
        {
            Size = i.Value.Size, Modified = i.Value.Date, Created = i.Value.Date, Attributes = FileAttributes.ReadOnly,
            FolderSize = i.Value.Dir && tree.Folders.TryGetValue(inner.Length == 0 ? i.Key : inner + "\\" + i.Key, out var sub) ? sub.Total : -1,
        }).ToList();
    }

    // ---------- taking things out ----------

    private static string Temp => Path.Combine(Path.GetTempPath(), "Wander-zip");

    /// <summary>
    /// The path of a real file with the content of <paramref name="path"/>: extracted once, read-only so that nobody edits it by mistake
    /// (the archive would not change). Null when it cannot be read: damaged, or protected by a password.
    /// </summary>
    public static Task<string?> LocalAsync(string path) => Task.Run(() =>
    {
        if (!Split(path, out var zip, out var inner) || inner.Length == 0) return null;
        CleanOld();
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(zip.ToLowerInvariant() + "|" + Stamp(zip) + "|" + (Path.GetDirectoryName(inner) ?? "").ToLowerInvariant())), 0, 8);
        string dir = Path.Combine(Temp, key), file = Path.Combine(dir, Path.GetFileName(inner));
        if (File.Exists(PathUtil.ToLong(file))) return file;
        string made = Path.Combine(Temp, "new-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (ShellExtras.ExtractSome(zip, Path.GetDirectoryName(inner) ?? "", new[] { Path.GetFileName(inner) }, made, new List<string>()) == 0) return null;
            Directory.CreateDirectory(dir);
            try { File.Move(PathUtil.ToLong(Path.Combine(made, Path.GetFileName(inner))), PathUtil.ToLong(file)); } catch (IOException) when (File.Exists(PathUtil.ToLong(file))) { return file; }
            File.SetAttributes(PathUtil.ToLong(file), FileAttributes.ReadOnly);
            return file;
        }
        catch (InvalidDataException) { return null; }
        finally { try { if (Directory.Exists(made)) Directory.Delete(PathUtil.ToLong(made), true); } catch { } }
    });

    /// <summary>Extracts items of a folder of the archive to a temporary folder, to be copied elsewhere. Returns what was extracted.</summary>
    public static List<string> TakeOut(string folder, IReadOnlyCollection<string> names, List<string> damaged)
    {
        CleanOld();
        string dir = Path.Combine(Temp, "copy-" + Guid.NewGuid().ToString("N").Substring(0, 12));
        ExtractTo(folder, names, dir, damaged);
        return Directory.Exists(dir) ? Directory.GetFileSystemEntries(dir).ToList() : new();
    }

    /// <summary>Extracts items (null: all) of a folder of the archive into <paramref name="target"/>. Returns how many files and folders were written.</summary>
    public static int ExtractTo(string folder, IReadOnlyCollection<string>? names, string target, List<string> damaged)
    {
        if (!Split(folder, out var zip, out var inner)) throw new FileNotFoundException();
        return ShellExtras.ExtractSome(zip, inner, names, target, damaged);
    }

    private static bool _cleaned;
    /// <summary>Once per start: what was extracted more than a day ago is no longer of use to anybody.</summary>
    private static void CleanOld()
    {
        if (_cleaned) return;
        _cleaned = true;
        try
        {
            if (!Directory.Exists(Temp)) return;
            foreach (var d in new DirectoryInfo(Temp).GetDirectories())
            {
                if (d.CreationTimeUtc > DateTime.UtcNow.AddDays(-1)) continue;
                try
                {
                    foreach (var f in d.GetFiles("*", SearchOption.AllDirectories)) if (f.IsReadOnly) f.IsReadOnly = false;
                    d.Delete(true);
                }
                catch { /* still open in a program: next time */ }
            }
        }
        catch { }
    }

    // ---------- who opens ZIP files ----------

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryStringW(uint flags, uint what, string assoc, string? extra, StringBuilder? text, ref uint n);

    /// <summary>True when ZIP files open in Windows itself (as a folder). When the user has chosen 7-Zip or WinRAR, a double-click still goes there.</summary>
    public static bool OpensLikeFolder
    {
        get
        {
            try
            {
                const uint progId = 20;
                var sb = new StringBuilder(260); uint n = 260;
                return AssocQueryStringW(0, progId, ".zip", null, sb, ref n) == 0 && sb.ToString().StartsWith("CompressedFolder", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }

    /// <summary>Names of an archive that does not say they are in UTF-8: UTF-8 when they can be, else the old DOS encoding of this Windows ("été" from an older ZIP program).</summary>
    private sealed class NameEncoding : Encoding
    {
        [DllImport("kernel32.dll")] private static extern uint GetOEMCP();
        private static readonly Encoding Strict = new UTF8Encoding(false, true);
        private static readonly Encoding Dos = MakeDos();
        private static Encoding MakeDos()
        {
            try { return CodePagesEncodingProvider.Instance.GetEncoding(GetOEMCP() is var cp && cp == 65001 ? 850 : (int)cp) ?? Latin1; } catch { return Latin1; }
        }
        private static Encoding For(byte[] b, int at, int n) { try { Strict.GetCharCount(b, at, n); return Strict; } catch (DecoderFallbackException) { return Dos; } }

        public override int GetByteCount(char[] chars, int index, int count) => UTF8.GetByteCount(chars, index, count);
        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) => UTF8.GetBytes(chars, charIndex, charCount, bytes, byteIndex);
        public override int GetCharCount(byte[] bytes, int index, int count) => For(bytes, index, count).GetCharCount(bytes, index, count);
        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex) => For(bytes, byteIndex, byteCount).GetChars(bytes, byteIndex, byteCount, chars, charIndex);
        public override int GetMaxByteCount(int charCount) => UTF8.GetMaxByteCount(charCount);
        public override int GetMaxCharCount(int byteCount) => UTF8.GetMaxCharCount(byteCount);
    }
}
