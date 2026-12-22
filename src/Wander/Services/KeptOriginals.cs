using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using Wander.Core;

namespace Wander.Services;

/// <summary>What is needed to finish or undo one move, whatever happens to Wander or to the PC.</summary>
public sealed record KeptOriginal(string Id, string Original, string Hidden, int Attributes, string Dest, ulong DestFile, long Length, long Written, long Boot);

[JsonSerializable(typeof(KeptOriginal))]
internal sealed partial class KeptJson : JsonSerializerContext { }

/// <summary>
/// A big file moved to another drive is copied in memory first, and the disk needs up to a minute to write it. Deleting the original at once would lose the
/// file if the power went off meanwhile. So the original is only hidden (renamed, next to what was moved) and deleted once the copy is really on the disk.
/// Each one is noted in <c>%APPDATA%\Wander\moving</c> before it is hidden. At its next start Wander finishes the move, or puts the original back
/// if the copy is missing or damaged. When in doubt, both files are kept.
/// </summary>
internal static class KeptOriginals
{
    /// <summary>On in Wander itself; off in the administrator companion and in test windows, which wait for the disk instead.</summary>
    public static bool Enabled;
    /// <summary>An original was put back (its path).</summary>
    public static event Action<string>? PutBack;

    internal static string? DirForTests;
    internal static long? BootForTests;
    /// <summary>What to do with a damaged copy: the Recycle Bin.</summary>
    internal static Action<string> Discard = p => FileOperations.RecycleNow(new[] { p });

    private static string Dir => DirForTests ?? Path.Combine(AppSettings.Dir, "moving");
    private static string NoteOf(string id) => Path.Combine(Dir, id + ".json");
    /// <summary>When Windows started, in ms: what was in memory is still there as long as it does not change.</summary>
    private static long Boot => BootForTests ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Environment.TickCount64;

    /// <summary>Hides the original of a finished copy and deletes it later. False: nothing was changed.</summary>
    /// <param name="place">A folder of the same drive that the move does not delete.</param>
    public static bool Keep(string original, string dest, string place)
    {
        if (!Enabled || !PathUtil.SameVolume(original, place)) return false;
        KeptOriginal? k = null;
        try
        {
            string id = Guid.NewGuid().ToString("N");
            var info = new FileInfo(PathUtil.ToLong(original));
            string hidden = Path.Combine(place, info.Name + ".wander-" + id[..8] + ".moving");
            k = new KeptOriginal(id, original, hidden, (int)info.Attributes, dest, FileNumber(dest), info.Length, new FileInfo(PathUtil.ToLong(dest)).LastWriteTimeUtc.Ticks, Boot);
            Note(k);
            File.Move(PathUtil.ToLong(original), PathUtil.ToLong(hidden));
            try { File.SetAttributes(PathUtil.ToLong(hidden), info.Attributes | FileAttributes.Hidden); } catch { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (k != null) Forget(k);
            return false;
        }
        InBackground(() => Finish(k), "kept-original");
        return true;
    }

    /// <summary>At the start of Wander: finishes what the last run could not.</summary>
    public static void Resume()
    {
        var left = Notes();      // now: not those of the moves about to start
        if (left.Count > 0) InBackground(() => { foreach (var k in left) { try { ResumeOne(k); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } } }, "kept-originals");
    }

    internal static List<KeptOriginal> Notes()
    {
        var list = new List<KeptOriginal>();
        try
        {
            if (Directory.Exists(Dir))
                foreach (var f in Directory.GetFiles(Dir, "*.json"))
                    try { if (JsonSerializer.Deserialize(File.ReadAllText(f), KeptJson.Default.KeptOriginal) is { } k) list.Add(k); } catch { }
        }
        catch { }
        return list;
    }

    internal static void ResumeOne(KeptOriginal k)
    {
        if (!Directory.Exists(Path.GetPathRoot(k.Dest)) || !Directory.Exists(Path.GetPathRoot(k.Hidden))) return;      // a drive is missing: next time
        bool hidden = File.Exists(PathUtil.ToLong(k.Hidden));
        if (Math.Abs(k.Boot - Boot) < 10_000)      // Wander was closed, not the PC: the copy is still whole in memory
        {
            if (hidden) Finish(k); else Forget(k);
            return;
        }
        string source = hidden ? k.Hidden : k.Original;      // the power may have gone off just before it was hidden
        if (!File.Exists(PathUtil.ToLong(source))) { Forget(k); return; }
        if (CopyOf(k) is not { } copy) { if (hidden) Restore(k); else Forget(k); return; }
        if (FileOperations.SameContent(new OperationJob(OpKind.Copy, new[] { source }), source, copy))
        {
            if (hidden) Finish(k); else Forget(k);      // not hidden: the move had not reached that point, both stay
            return;
        }
        var now = new FileInfo(PathUtil.ToLong(copy));
        bool untouched = now.Length == k.Length && now.LastWriteTimeUtc.Ticks == k.Written;     // damaged, and not a file someone changed since
        if (hidden) Restore(k); else Forget(k);
        if (untouched) Discard(copy);
    }

    /// <summary>Waits until the copy is on the disk, then deletes the original. Puts it back if the copy cannot be written or is gone.</summary>
    internal static void Finish(KeptOriginal k)
    {
        for (; ; Thread.Sleep(3000))
        {
            switch (Write(k))
            {
                case Written.Busy: continue;
                case Written.Yes: Delete(k); return;
                case Written.Gone when File.Exists(PathUtil.ToLong(k.Original)) && FileOperations.SameContent(new OperationJob(OpKind.Copy, new[] { k.Hidden }), k.Hidden, k.Original):
                    Delete(k); return;      // the move was undone: the file is back already
                default: Restore(k); return;
            }
        }
    }

    private enum Written { Yes, Busy, Gone, Failed }

    private static Written Write(KeptOriginal k)
    {
        using (var read = Open(k, 0x80000000 /* GENERIC_READ */, out int error))
        {
            if (read == null) return error is 2 or 3 or 87 ? Written.Gone : Written.Busy;
            FastCopy.WriteOut(read);      // most of the work, without keeping anybody from using the file
        }
        using var write = Open(k, 0x40000000 /* GENERIC_WRITE */, out int e2);
        if (write == null) return e2 is 2 or 3 or 87 ? Written.Gone : Written.Busy;
        return FlushFileBuffers(write) ? Written.Yes : Written.Failed;
    }

    private static void Delete(KeptOriginal k)
    {
        string h = PathUtil.ToLong(k.Hidden);
        try { File.SetAttributes(h, FileAttributes.Normal); File.Delete(h); Forget(k); }
        catch (FileNotFoundException) { Forget(k); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }      // in use: at the next start
    }

    private static void Restore(KeptOriginal k)
    {
        string dir = Path.GetDirectoryName(k.Original)!, name = Path.GetFileName(k.Original);
        Directory.CreateDirectory(PathUtil.ToLong(dir));
        string to = PathUtil.Exists(k.Original) ? Path.Combine(dir, PathUtil.UniqueName(dir, name, false)) : k.Original;
        File.Move(PathUtil.ToLong(k.Hidden), PathUtil.ToLong(to));
        try { File.SetAttributes(PathUtil.ToLong(to), (FileAttributes)k.Attributes); } catch { }
        Forget(k);
        PutBack?.Invoke(to);
    }

    /// <summary>Written through to the disk before anything is hidden.</summary>
    private static void Note(KeptOriginal k)
    {
        Directory.CreateDirectory(Dir);
        string tmp = NoteOf(k.Id) + ".tmp";
        using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write)) { f.Write(JsonSerializer.SerializeToUtf8Bytes(k, KeptJson.Default.KeptOriginal)); f.Flush(true); }
        File.Move(tmp, NoteOf(k.Id), true);
    }

    private static void Forget(KeptOriginal k) { try { File.Delete(NoteOf(k.Id)); } catch { } }

    private static void InBackground(Action work, string name) => new Thread(() =>
    {
        try { work(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { }     // the note stays: at the next start
    }) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal }.Start();

    // The copy is found by its number on the drive: it may have been renamed or put elsewhere since.

    private static ulong FileNumber(string path)
    {
        using var h = File.OpenHandle(PathUtil.ToLong(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var i = new uint[13];      // BY_HANDLE_FILE_INFORMATION: the number is in the last two
        if (!GetFileInformationByHandle(h, i)) throw new IOException("GetFileInformationByHandle");
        return (ulong)i[11] << 32 | i[12];
    }

    private static SafeFileHandle? Open(KeptOriginal k, uint access, out int error)
    {
        using var root = CreateFileW(Path.GetPathRoot(k.Dest)!, 0, 7, IntPtr.Zero, 3, 0x02000000 /* FILE_FLAG_BACKUP_SEMANTICS */, IntPtr.Zero);
        if (root.IsInvalid) { error = 21; return null; }
        var h = OpenFileById(root, new[] { 24UL, k.DestFile, 0UL }, access, 7, IntPtr.Zero, 0);      // FILE_ID_DESCRIPTOR: size, kind 0, number
        error = Marshal.GetLastWin32Error();
        if (!h.IsInvalid) return h;
        h.Dispose();
        return null;
    }

    private static string? CopyOf(KeptOriginal k)
    {
        using var h = Open(k, 0x80000000, out int error);
        if (h == null) return error is 2 or 3 or 87 ? null : throw new IOException("busy");
        var name = new char[32768];
        int n = GetFinalPathNameByHandleW(h, name, name.Length, 0);
        if (n <= 0 || n >= name.Length) throw new IOException("GetFinalPathNameByHandle");
        string p = new(name, 0, n);
        return p.StartsWith(@"\\?\", StringComparison.Ordinal) && !p.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? p[4..] : p;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeFileHandle OpenFileById(SafeFileHandle volume, ulong[] id, uint access, uint share, IntPtr sec, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetFileInformationByHandle(SafeFileHandle h, [Out] uint[] info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern int GetFinalPathNameByHandleW(SafeFileHandle h, [Out] char[] path, int length, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool FlushFileBuffers(SafeFileHandle h);
}
