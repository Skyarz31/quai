using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// Copies one big file straight into the memory of the new one (a mapped file): one copy in memory instead of two, by several threads at once,
/// each with its own handle on the source (Windows serves the requests made on one handle one after the other).
/// A hard disk is read by one thread, in order, unless the file turns out to be in memory already. Only between internal NTFS drives, and only for plain files:
/// anything special (compressed, encrypted, sparse, link, cloud file, large alternate streams) is left to CopyFileEx.
/// Dates, attributes and small alternate streams (the "downloaded from the Internet" mark) are kept, like Windows does.
/// </summary>
internal static class FastCopy
{
    private const int Chunk = 4 << 20;
    private static readonly int Workers = Math.Clamp(Environment.ProcessorCount, 4, 16);
    private const long MaxStream = 1 << 20;
    private const FileAttributes Special = FileAttributes.Compressed | FileAttributes.Encrypted | FileAttributes.SparseFile | FileAttributes.ReparsePoint
        | FileAttributes.Offline | (FileAttributes)0x40000 /* recall on open */ | (FileAttributes)0x400000 /* recall on data access */;

    /// <summary>Copies to a file that must not exist. False: not a case for this method, nothing was done.</summary>
    public static bool TryCopy(string src, string dest, long length, CancellationToken ct, Action wait, Action<long> copied) => TryCopy(src, dest, length, ct, wait, copied, out _);

    /// <param name="inMemory">The source did not have to be read from a hard disk.</param>
    public static bool TryCopy(string src, string dest, long length, CancellationToken ct, Action wait, Action<long> copied, out bool inMemory)
    {
        inMemory = false;
        bool solid = IsSolidState(src) && IsSolidState(dest);
        if (length <= (solid ? CopyPool.MediumFile : CopyPool.SmallFile) || !IsInternalNtfs(src) || !IsInternalNtfs(dest)) return false;   // smaller ones are copied side by side (CopyPool)
        string s = PathUtil.ToLong(src), d = PathUtil.ToLong(dest);
        FileAttributes attrs = File.GetAttributes(s);
        if ((attrs & Special) != 0 || Streams(s) is not { } streams) return false;

        // no other program may write to the source meanwhile; when one already does, CopyFileEx decides
        Microsoft.Win32.SafeHandles.SafeFileHandle input;
        try { input = File.OpenHandle(s, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (IOException) { return false; }
        using (input)
        {
            if (RandomAccess.GetLength(input) != length) return false;
            bool created = false;
            try
            {
                using (var output = File.OpenHandle(d, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.None, length))
                {
                    created = true;
                    RandomAccess.SetLength(output, length);
                    using var map = CreateFileMappingW(output, IntPtr.Zero, 4 /* PAGE_READWRITE */, 0, 0, null);
                    if (map.IsInvalid) throw Failure();
                    long keep = Math.Min(8L << 30, FreeMemory() / 4);     // past this, each piece is written to the disk before the next: a huge copy never fills the memory
                    long next = 0; Exception? failure = null;
                    bool patient = !IsSolidState(src), waited = false;
                    System.Collections.Generic.List<Thread> threads = new();
                    unsafe void Work(bool first)
                    {
                        try
                        {
                            using var own = first ? null : File.OpenHandle(s, FileMode.Open, FileAccess.Read, FileShare.Read);
                            var from = own ?? input;
                            while (Volatile.Read(ref failure) == null)
                            {
                                wait();
                                ct.ThrowIfCancellationRequested();
                                long at = Interlocked.Add(ref next, Chunk) - Chunk;
                                if (at >= length) return;
                                int want = (int)Math.Min(Chunk, length - at), got = 0;
                                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                                byte* view = MapViewOfFile(map, 2 /* FILE_MAP_WRITE */, (uint)(at >> 32), (uint)at, want);
                                if (view == null) throw Failure();
                                try
                                {
                                    while (got < want)
                                    {
                                        int n = RandomAccess.Read(from, new Span<byte>(view + got, want - got), at + got);
                                        if (n == 0) throw new EndOfStreamException();
                                        got += n;
                                    }
                                    bool slow = patient && System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds > 12;   // really read from the hard disk
                                    if (slow) Volatile.Write(ref waited, true);
                                    if (at + want > keep && !FlushViewOfFile(view, want)) throw Failure();
                                    copied(want);
                                    if (slow && !first) return;                       // one reader is best there
                                    if (first && !slow && threads.Count == 0 && length - at > Chunk) Help();
                                }
                                finally { UnmapViewOfFile(view); }
                            }
                        }
                        catch (Exception ex) { Interlocked.CompareExchange(ref failure, ex, null); }
                    }
                    void Help()
                    {
                        for (int i = 1; i < Workers; i++) { var t = new Thread(() => Work(false)) { IsBackground = true, Name = "fast-copy" }; threads.Add(t); t.Start(); }
                    }
                    if (!patient) Help();
                    Work(true);
                    foreach (var t in threads) t.Join();
                    if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                    inMemory = !waited;
                    if (RandomAccess.GetLength(output) != length) throw new EndOfStreamException();
                    File.SetLastWriteTimeUtc(output, File.GetLastWriteTimeUtc(input));
                }
                foreach (var name in streams)
                {
                    using var a = new FileStream(s + name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var b = new FileStream(d + name, FileMode.Create, FileAccess.Write);
                    a.CopyTo(b);
                }
                File.SetLastWriteTimeUtc(d, File.GetLastWriteTimeUtc(s));
                File.SetAttributes(d, attrs | FileAttributes.Archive);
                return true;
            }
            catch
            {
                if (created) { try { File.Delete(d); } catch { } }
                throw;
            }
        }
    }

    /// <summary>The names (":name:$DATA") of the alternate streams, or null when they cannot be listed or one is large.</summary>
    private static System.Collections.Generic.List<string>? Streams(string path)
    {
        var list = new System.Collections.Generic.List<string>();
        IntPtr h = FindFirstStreamW(path, 0, out var data, 0);
        if (h == new IntPtr(-1)) return Marshal.GetLastWin32Error() is 38 or 87 ? list : null;   // none, or a file system without streams
        try
        {
            do
            {
                if (data.Name == "::$DATA") continue;
                if (data.Size > MaxStream) return null;
                list.Add(data.Name);
            } while (FindNextStreamW(h, out data));
            return list;
        }
        finally { FindClose(h); }
    }

    private static Exception Failure() { int e = Marshal.GetLastWin32Error(); return new IOException(new System.ComponentModel.Win32Exception(e).Message, unchecked((int)(0x80070000u | (uint)e))); }

    private static long FreeMemory()
    {
        var m = new long[8]; m[0] = 64;      // MEMORYSTATUSEX: length and load, total, available…
        return GlobalMemoryStatusEx(m) ? m[2] : 0;
    }

    private static readonly ConcurrentDictionary<char, bool> Internal = new();

    /// <summary>An NTFS drive inside the PC. One that can be unplugged is left to Windows, which writes to it without delay.</summary>
    internal static bool IsInternalNtfs(string path)
    {
        if (Letter(path) is not { } l) return false;
        return Internal.GetOrAdd(l, letter =>
        {
            try
            {
                var drive = new DriveInfo(letter + ":");
                if (drive.DriveType != DriveType.Fixed || drive.DriveFormat != "NTFS") return false;
                using var h = CreateFileW($@"\\.\{letter}:", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                var answer = new int[256];      // STORAGE_DEVICE_DESCRIPTOR: the bus is at byte 28
                return !h.IsInvalid && DeviceIoControl(h, 0x2D1400, new long[] { 0, 0 }, 12, answer, 1024, out _, IntPtr.Zero)
                    && answer[7] is 3 /* ATA */ or 8 /* RAID */ or 10 /* SAS */ or 11 /* SATA */ or 17 /* NVMe */;
            }
            catch { return false; }
        });
    }

    private static char? Letter(string path)
    {
        string full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal)) full = full.Substring(4);
        return full.Length < 3 || full[1] != ':' ? null : char.ToUpperInvariant(full[0]);
    }

    private static readonly ConcurrentDictionary<char, bool> Solid = new();

    /// <summary>A local drive that says it has no seek penalty (SSD). Unknown, network and USB sticks that do not answer: false.</summary>
    internal static bool IsSolidState(string path)
    {
        if (Letter(path) is not { } l) return false;
        return Solid.GetOrAdd(l, letter =>
        {
            try
            {
                if (new DriveInfo(letter + ":").DriveType != DriveType.Fixed) return false;
                using var h = CreateFileW($@"\\.\{letter}:", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h.IsInvalid) return false;
                var query = new long[] { 7 /* StorageDeviceSeekPenaltyProperty */, 0 };
                var answer = new int[3];
                return DeviceIoControl(h, 0x2D1400 /* IOCTL_STORAGE_QUERY_PROPERTY */, query, 12, answer, 12, out _, IntPtr.Zero) && (answer[2] & 0xFF) == 0;
            }
            catch { return false; }
        });
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StreamData { public long Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 296)] public string Name; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr FindFirstStreamW(string file, int level, out StreamData data, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool FindNextStreamW(IntPtr h, out StreamData data);
    [DllImport("kernel32.dll")] private static extern bool FindClose(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern Microsoft.Win32.SafeHandles.SafeMemoryMappedFileHandle CreateFileMappingW(Microsoft.Win32.SafeHandles.SafeFileHandle file, IntPtr sec, uint protect, uint high, uint low, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern unsafe byte* MapViewOfFile(Microsoft.Win32.SafeHandles.SafeMemoryMappedFileHandle map, uint access, uint high, uint low, nint length);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern unsafe bool FlushViewOfFile(byte* view, nint length);
    [DllImport("kernel32.dll")] private static extern unsafe bool UnmapViewOfFile(byte* view);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx([In, Out] long[] status);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, long[] input, int inLen, int[] output, int outLen, out int ret, IntPtr ov);
}
