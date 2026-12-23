using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// Moves items to the Windows Recycle Bin without the shell: a "$I…" record (original path, size, date) and a rename to "$R…" next to it,
/// exactly what Windows writes, so its own bin lists and restores them. Nothing is ever deleted here, and nothing already in the bin is touched.
/// Everything unusual is left to Windows: other kinds of drives, cloud folders, links, system folders, long paths, a bin that is
/// turned off, set by a policy or full (only Windows decides what to drop from a full bin), and Wander running with administrator rights.
/// </summary>
internal static class FastRecycle
{
    private const string Settings = @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\";
    private const string Policies = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
    private const FileAttributes Unusual = FileAttributes.ReparsePoint | FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    private sealed class Bin { public string Folder = ""; public long Room; }

    /// <summary>Moves what it can and returns the rest, untouched, for Windows to handle.</summary>
    public static List<string> Move(IReadOnlyList<string> paths, CancellationToken ct = default, Action? wait = null, Action<string>? moved = null)
    {
        if (Elevation.SelfElevated || HasPolicy()) return paths.ToList();
        var bins = new Dictionary<char, Bin?>();
        var left = new List<string>();
        // One at a time on purpose: Windows makes simultaneous renames into one folder wait for each other (20 times slower, measured).
        foreach (var p in paths)
        {
            ct.ThrowIfCancellationRequested();
            wait?.Invoke();
            bool ok = false;
            try { ok = MoveOne(p, bins, ct, Act.Move, out _); }
            catch (OperationCanceledException) { throw; }
            catch { /* Windows will try, and say why it cannot */ }
            if (ok) moved?.Invoke(p); else left.Add(p);
        }
        if (left.Count < paths.Count) ThreadPool.QueueUserWorkItem(_ => { try { SHUpdateRecycleBinIcon(); } catch { } });
        return left;
    }

    /// <summary>The same rules for one file at a time, with what is known of each bin kept from one to the next.</summary>
    internal sealed class Session
    {
        private readonly Dictionary<char, Bin?> _bins = new();
        private bool? _refused;

        private T? Try<T>(Func<T?> act) { try { return (_refused ??= Elevation.SelfElevated || HasPolicy()) ? default : act(); } catch { return default; } }
        public bool Takes(string path) => Try(() => MoveOne(path, _bins, default, Act.Ask, out _));
        /// <summary>Moves the file to the bin.</summary>
        public BinInfo? Take(string path) => Try(() =>
        {
            if (MoveOne(path, _bins, default, Act.Move, out var b)) return b;
            if (CloudSync.RootOf(path) == null || !MoveOne(path, _bins, default, Act.Link, out b)) return null;
            File.Delete(PathUtil.ToLong(path));      // OneDrive: its content is in the bin
            return b;
        });
        /// <summary>Gives the file a second name in the bin; it also stays where it is.</summary>
        public BinInfo? Link(string path) => Try(() => MoveOne(path, _bins, default, Act.Link, out var b) ? b : null);
    }

    private enum Act { Move, Link, Ask }

    /// <summary>
    /// A file of a OneDrive folder that is replaced: the bin receives a copy, because a second name of a file OneDrive follows would confuse it.
    /// Not when its content is only online (it would have to be downloaded), nor above this size (the copy would be long): the question says so.
    /// </summary>
    internal const long CloudCopyMax = 256L << 20;

    private static bool MoveOne(string path, Dictionary<char, Bin?> bins, CancellationToken ct, Act act, out BinInfo? made)
    {
        made = null;
        string full = Path.TrimEndingDirectorySeparator(PathUtil.IsOdd(path) ? path : Path.GetFullPath(path));      // "notes." is not "notes"
        string exact = PathUtil.ToLong(full);
        if (full.Length < 4 || full.Length >= 260 || full[1] != ':' || full[2] != '\\') return false;
        if (full.AsSpan(3).StartsWith("$Recycle.Bin", StringComparison.OrdinalIgnoreCase)) return false;
        bool cloud = CloudSync.RootOf(full) != null;
        if (cloud && act == Act.Move) return false;
        var attrs = File.GetAttributes(exact);
        bool dir = (attrs & FileAttributes.Directory) != 0;
        if (cloud) { if (dir || (attrs & Unusual & ~FileAttributes.ReparsePoint) != 0 || new FileInfo(exact) is var f && (f.LinkTarget != null || f.Length > CloudCopyMax)) return false; }
        else if ((attrs & Unusual) != 0 || dir && (attrs & (FileAttributes.ReadOnly | FileAttributes.System)) != 0) return false;

        char letter = char.ToUpperInvariant(full[0]);
        if (!bins.TryGetValue(letter, out var bin)) bins[letter] = bin = Open(letter);
        if (bin == null) return false;
        long size = dir ? FolderSize(exact, ct) : new FileInfo(exact).Length;
        if (size > bin.Room) return false;
        if (act == Act.Ask) return true;
        if (!Store(full, size, bin.Folder, act == Act.Link, out made, cloud)) return false;
        bin.Room -= size;
        return true;
    }

    /// <summary>Writes the record, then renames. The record goes away if the rename is refused, so there is never one without the other.</summary>
    internal static bool Store(string full, long size, string folder) => Store(full, size, folder, false, out _);

    private static bool Store(string full, long size, string folder, bool link, out BinInfo? made, bool copy = false)
    {
        made = null;
        string ext = Path.GetExtension(full).TrimEnd(' ', '.');
        for (int attempt = 0; attempt < 8; attempt++)
        {
            string key = Key() + ext, info = Path.Combine(folder, "$I" + key), data = Path.Combine(folder, "$R" + key);
            if (PathUtil.Exists(data)) continue;
            try { using var f = new FileStream(info, FileMode.CreateNew, FileAccess.Write, FileShare.None, 0); f.Write(Record(full, size, DateTime.UtcNow)); }
            catch (IOException) when (File.Exists(info)) { continue; }
            made = new BinInfo { Original = full, Deleted = DateTime.Now, InfoPath = info, DataPath = data };
            if (copy ? CopyFileW(PathUtil.ToLong(full), data, true) : link ? CreateHardLinkW(data, PathUtil.ToLong(full), IntPtr.Zero) : MoveFileExW(PathUtil.ToLong(full), data, 0)) return true;     // 0: a rename or nothing, never a copy to another drive
            if (copy) try { File.Delete(data); } catch { }
            try { File.Delete(info); } catch { }
            made = null;
            return false;
        }
        return false;
    }

    /// <summary>Version 2 of the record: version, size, deletion time, length of the path with its final zero, path.</summary>
    internal static byte[] Record(string original, long size, DateTime utc)
    {
        var b = new byte[28 + (original.Length + 1) * 2];
        BitConverter.TryWriteBytes(b.AsSpan(0), 2L);
        BitConverter.TryWriteBytes(b.AsSpan(8), size);
        BitConverter.TryWriteBytes(b.AsSpan(16), utc.ToFileTimeUtc());
        BitConverter.TryWriteBytes(b.AsSpan(24), original.Length + 1);
        Encoding.Unicode.GetBytes(original, b.AsSpan(28));
        return b;
    }

    private static string Key()
    {
        const string letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        return string.Create(6, 0, (s, _) => { for (int i = 0; i < s.Length; i++) s[i] = letters[Random.Shared.Next(letters.Length)]; });
    }

    /// <summary>The user's bin on a drive and the room left in it, or null when Windows must handle this drive.</summary>
    private static Bin? Open(char letter)
    {
        try
        {
            string root = letter + @":\";
            var drive = new DriveInfo(root);
            if (drive.DriveType != DriveType.Fixed || drive.DriveFormat != "NTFS") return null;
            string? sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
            string folder = Path.Combine(root, "$Recycle.Bin", sid ?? "?");
            if (sid == null || !Directory.Exists(folder)) return null;     // Windows creates it, with its rights

            var name = new StringBuilder(64);
            if (!GetVolumeNameForVolumeMountPointW(root, name, name.Capacity)) return null;
            string v = name.ToString();
            using var key = Registry.CurrentUser.OpenSubKey(Settings + v.Substring(v.IndexOf('{')).TrimEnd('\\'));
            if (key?.GetValue("MaxCapacity") is not int max || key.GetValue("NukeOnDelete") is not 0) return null;
            return new Bin { Folder = folder, Room = ((long)(uint)max << 20) - Used(folder) };
        }
        catch { return null; }
    }

    private static readonly ConcurrentDictionary<string, long> Sizes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What the bin holds, from its records. A record never changes, so each one is read once.</summary>
    private static long Used(string folder)
    {
        long total = 0;
        Parallel.ForEach(Directory.EnumerateFiles(folder, "$I*"), f => Interlocked.Add(ref total, Sizes.GetOrAdd(f + "|" + File.GetCreationTimeUtc(f).Ticks, _ =>
        {
            Span<byte> b = stackalloc byte[16];
            using var h = File.OpenHandle(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return RandomAccess.Read(h, b, 0) == 16 ? Math.Max(0, BitConverter.ToInt64(b.Slice(8))) : 0;
        })));
        return total;
    }

    /// <summary>A folder that cannot be read is an error here: Windows decides.</summary>
    private static long FolderSize(string dir, CancellationToken ct)
        => TreeWalk.Size(dir, new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0, BufferSize = 64 * 1024 }, ct);

    private static bool HasPolicy()
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try { using var k = hive.OpenSubKey(Policies); if (k?.GetValue("NoRecycleFiles") != null || k?.GetValue("RecycleBinSize") != null) return true; }
            catch { return true; }
        }
        return false;
    }

    [DllImport("shell32.dll")] private static extern int SHUpdateRecycleBinIcon();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateHardLinkW(string made, string existing, IntPtr sec);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CopyFileW(string from, string to, bool newOnly);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool MoveFileExW(string from, string to, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool GetVolumeNameForVolumeMountPointW(string mount, StringBuilder name, int length);
}
