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
/// What the memory cannot hold is written to the disk first, straight from a buffer; the end of the file is then left in memory and written right after.
/// Dates, attributes and small alternate streams (the "downloaded from the Internet" mark) are kept, like Windows does.
/// </summary>
internal static class FastCopy
{
    private const int Chunk = 4 << 20;
    private static readonly int Workers = Math.Clamp(Environment.ProcessorCount / 2, 4, 8);     // more only get in each other's way
    private const long MaxStream = 1 << 20;
    private const FileAttributes Special = FileAttributes.Compressed | FileAttributes.Encrypted | FileAttributes.SparseFile | FileAttributes.ReparsePoint
        | FileAttributes.Offline | (FileAttributes)0x40000 /* recall on open */ | (FileAttributes)0x400000 /* recall on data access */;

    /// <summary>Copies to a file that must not exist. False: not a case for this method, nothing was done.</summary>
    public static bool TryCopy(string src, string dest, long length, CancellationToken ct, Action wait, Action<long> copied) => TryCopy(src, dest, length, ct, wait, copied, out _);

    /// <param name="inMemory">The source did not have to be read from a hard disk.</param>
    /// <param name="onDisk">Return only once everything is on the disk (a move is about to delete the source).</param>
    public static bool TryCopy(string src, string dest, long length, CancellationToken ct, Action wait, Action<long> copied, out bool inMemory, bool onDisk = false)
    {
        inMemory = false;
        bool solid = IsSolidState(src) && IsSolidState(dest);
        if (length <= (solid ? CopyPool.MediumFile : CopyPool.SmallFile) || !IsInternalNtfs(src) || !IsInternalNtfs(dest)) return false;   // smaller ones are copied side by side (CopyPool)
        string s = PathUtil.ToLong(src), d = PathUtil.ToLong(dest);
        FileAttributes attrs = File.GetAttributes(s);
        if ((attrs & Special) != 0 || Streams(s) is not { } streams) return false;

        // no other program may write to the source meanwhile; when one already does, CopyFileEx decides
        Microsoft.Win32.SafeHandles.SafeFileHandle input;
        bool ready, straight;      // from an SSD: without going through Windows' own copy in memory, unless the file is there already
        try
        {
            ready = InMemory(s, length, IsSolidState(src));
            straight = IsSolidState(src) && !ready;
            // opened after the question and before anything else: Windows then forgets the few pages it read, which would slow down every read
            input = File.OpenHandle(s, FileMode.Open, FileAccess.Read, FileShare.Read, straight ? Direct : FileOptions.SequentialScan);
        }
        catch (IOException) { return false; }
        using (input)
        {
            if (RandomAccess.GetLength(input) != length) return false;
            bool created = false;
            try
            {
                using (var output = File.OpenHandle(d, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, Direct, length))
                {
                    created = true;
                    RandomAccess.SetLength(output, length);
                    using var map = CreateFileMappingW(output, IntPtr.Zero, 4 /* PAGE_READWRITE */, 0, 0, null);
                    if (map.IsInvalid) throw Failure();
                    // The start of the file goes straight to the disk, the part the memory can hold comes last: a huge copy never fills the memory.
                    long head = Math.Max(0, length - Room(onDisk, IsSolidState(dest)));
                    head = Math.Min((head + Chunk - 1) / Chunk * Chunk, length / Chunk * Chunk);
                    using var kept = ready ? Kept.End(input, length) : null;
                    long next = 0, stop = head; Exception? failure = null;
                    bool patient = !IsSolidState(src), waited = false;
                    System.Collections.Generic.List<Thread> threads = new();
                    unsafe void Work(bool first)
                    {
                        byte* buffer = null;
                        try
                        {
                            using var own = first ? null : File.OpenHandle(s, FileMode.Open, FileAccess.Read, FileShare.Read, straight ? Direct : FileOptions.SequentialScan);
                            var from = own ?? input;
                            while (Volatile.Read(ref failure) == null)
                            {
                                wait();
                                ct.ThrowIfCancellationRequested();
                                long at = Interlocked.Add(ref next, Chunk) - Chunk;
                                if (at >= stop) return;
                                int want = (int)Math.Min(Chunk, length - at), got = 0;
                                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                                bool toDisk = at < head;
                                if (toDisk && buffer == null) buffer = (byte*)NativeMemory.AlignedAlloc(Chunk, 4096);
                                byte* view = toDisk ? buffer : MapViewOfFile(map, 2 /* FILE_MAP_WRITE */, (uint)(at >> 32), (uint)at, want);
                                if (view == null) throw Failure();
                                try
                                {
                                    while (got < want)
                                    {
                                        int n = RandomAccess.Read(from, new Span<byte>(view + got, straight ? (want - got + Sector - 1) / Sector * Sector : want - got), at + got);
                                        if (n == 0) throw new EndOfStreamException();
                                        got += n;
                                        if (straight && got < want) got = got / Sector * Sector;
                                    }
                                    if (got > want) throw new IOException("The file grew.");
                                    if (straight && want % Sector != 0) new Span<byte>(view + want, Sector - want % Sector).Clear();     // what follows the end of the file in its last page
                                    bool slow = patient && System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds > (ready ? 60 : 12);   // really read from the hard disk
                                    if (slow) Volatile.Write(ref waited, true);
                                    if (toDisk) RandomAccess.Write(output, new ReadOnlySpan<byte>(view, want), at);
                                    copied(want);
                                    if (slow && !first) return;                       // one reader is best there
                                    if (first && !slow && threads.Count == 0 && stop - at > Chunk) Help();
                                }
                                finally { if (!toDisk) UnmapViewOfFile(view); }
                            }
                        }
                        catch (Exception ex) { Interlocked.CompareExchange(ref failure, ex, null); }
                        finally { NativeMemory.AlignedFree(buffer); }
                    }
                    void Help()
                    {
                        for (int i = 1; i < Workers; i++) { var t = new Thread(() => Work(false)) { IsBackground = true, Name = "fast-copy" }; threads.Add(t); t.Start(); }
                    }
                    if (patient && !ready && Letter(src) == Letter(dest)) { WithinHardDisk(input, output, map, length, head, ct, wait, copied); waited = true; }
                    else foreach (long end in head > 0 && head < length ? new[] { head, length } : new[] { length })
                    {
                        next = end == length ? head == length ? 0 : head : 0; stop = end;
                        if (!patient || ready) Help();
                        Work(true);
                        foreach (var t in threads) t.Join();
                        threads.Clear();
                        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                    }
                    if (onDisk) RandomAccess.FlushToDisk(output);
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

    /// <summary>
    /// When the memory cannot hold the source and its copy, Windows takes back the oldest pages: those of the source that are still to be copied.
    /// The end of the source is therefore held by this process until the copy is over. Without effect on the result: only on the speed.
    /// </summary>
    private sealed unsafe class Kept : IDisposable
    {
        private byte* _view;

        public static Kept? End(Microsoft.Win32.SafeHandles.SafeFileHandle source, long length)
        {
            const int block = 1 << 20, step = 64 << 10;     // a view starts on a multiple of 64 KB
            long missing = 2 * length + (1L << 30) - Memory().Free;
            if (missing <= 0 || missing > length / 2) return null;
            long from = (length - missing) / step * step, next = from;
            using var map = CreateFileMappingW(source, IntPtr.Zero, 2 /* PAGE_READONLY */, 0, 0, null);
            byte* view = map.IsInvalid ? null : MapViewOfFile(map, 4 /* FILE_MAP_READ */, (uint)(from >> 32), (uint)from, (nint)(length - from));
            if (view == null) return null;
            System.Threading.Tasks.Parallel.For(0, Workers, _ =>
            {
                var buffer = new byte[block];
                fixed (byte* b = buffer)
                    for (long at; (at = Interlocked.Add(ref next, block) - block) < length;)
                        if (!ReadProcessMemory(-1, view + (at - from), b, (nint)Math.Min(block, length - at), out nint _)) return;    // read this way, a damaged disk gives an error and not a crash
            });
            return new Kept { _view = view };
        }

        public void Dispose() { if (_view != null) UnmapViewOfFile(_view); _view = null; }
    }

    /// <summary>
    /// From one place to another of the same hard disk: much is read before anything is written, because the disk loses its time going back and forth.
    /// The last part waits in our own memory until everything is read: Windows would start writing a mapped file at once.
    /// </summary>
    private static unsafe void WithinHardDisk(Microsoft.Win32.SafeHandles.SafeFileHandle input, Microsoft.Win32.SafeHandles.SafeFileHandle output,
        Microsoft.Win32.SafeHandles.SafeMemoryMappedFileHandle map, long length, long head, CancellationToken ct, Action wait, Action<long> copied)
    {
        const long window = 512L << 20;
        var pieces = new System.Collections.Generic.Queue<IntPtr>();
        try
        {
            for (long start = 0, end; start < length; start = end)
            {
                bool last = start >= head;
                end = last ? length : Math.Min(start + window, head);
                for (long at = start; at < end; at += Chunk)
                {
                    wait();
                    ct.ThrowIfCancellationRequested();
                    IntPtr newest;
                    try { pieces.Enqueue(newest = (IntPtr)NativeMemory.AlignedAlloc(Chunk, Sector)); }
                    catch (OutOfMemoryException) when (at > start) { end = at; last = false; break; }      // less memory than announced: write what we have
                    byte* p = (byte*)newest;
                    int want = (int)Math.Min(Chunk, length - at);
                    for (int got = 0, n; got < want; got += n)
                        if ((n = RandomAccess.Read(input, new Span<byte>(p + got, want - got), at + got)) == 0) throw new EndOfStreamException();
                    copied(want);
                }
                for (long at = start; at < end; at += Chunk)
                {
                    ct.ThrowIfCancellationRequested();
                    byte* p = (byte*)pieces.Peek();
                    int want = (int)Math.Min(Chunk, length - at);
                    if (!last) RandomAccess.Write(output, new ReadOnlySpan<byte>(p, want), at);
                    else
                    {
                        byte* view = MapViewOfFile(map, 2 /* FILE_MAP_WRITE */, (uint)(at >> 32), (uint)at, want);
                        if (view == null) throw Failure();
                        try { Buffer.MemoryCopy(p, view, want, want); } finally { UnmapViewOfFile(view); }
                    }
                    NativeMemory.AlignedFree((void*)pieces.Dequeue());
                }
            }
        }
        finally { while (pieces.TryDequeue(out var p)) NativeMemory.AlignedFree((void*)p); }
    }

    private const FileOptions Direct = (FileOptions)0x20000000;     // FILE_FLAG_NO_BUFFERING
    internal const long SoonOnDisk = 256L << 20;

    /// <summary>Set by the tests, which cannot copy files larger than the memory.</summary>
    internal static long? RoomForTests;
    /// <summary>Set by the tests: every drive is taken for a hard disk.</summary>
    internal static bool HardDisksForTests;

    /// <summary>How much of a copy may wait in memory for the disk: never the last 4 GB that are free, and no more than an SSD writes in about 20 seconds or a hard disk in a minute.</summary>
    private static long Room(bool onDisk, bool solid)
    {
        if (RoomForTests is { } r) return r;
        if (onDisk) return 512L << 20;
        var (total, free) = Memory();
        return Math.Min(solid ? 24L << 30 : 12L << 30, Math.Max(free / 4, free - Math.Max(4L << 30, total / 8)));
    }

    /// <summary>
    /// Is most of this file in memory? Reading a page takes a few microseconds there, and ten times more from an SSD. Asked once, at a few places, before
    /// the copy: a file read both ways at the same time is read slowly.
    /// </summary>
    private static bool InMemory(string path, long length, bool solid)
    {
        const int places = 16;
        int found = 0;
        var page = new byte[Sector];
        using var h = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
        for (int i = 0; i < places; i++)
        {
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            RandomAccess.Read(h, page, length / places * i / Sector * Sector);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMicroseconds < (solid ? 30 : 500)) found++;      // a hard disk needs several milliseconds
            else if (!solid) return false;      // a hard disk has to move for each question, and must not be read by several threads
        }
        return found > places / 2;
    }
    private const int Sector = 4096;

    /// <summary>
    /// Asks Windows to write what waits in memory now: by itself it may leave it there for minutes. Through a read-only view and not an open file,
    /// so that nobody is kept from opening, renaming or deleting the copy meanwhile.
    /// </summary>
    internal static unsafe void WriteSoon(string path, long length)
    {
        if (length <= SoonOnDisk) return;
        path = PathUtil.ToLong(path);
        new Thread(() =>
        {
            try
            {
                for (long at = 0; at < length; at += Piece)
                {
                    int n = (int)Math.Min(Piece, length - at);
                    lock (Writing)      // one at a time: a hard disk would lose its time going from one file to the other
                    {
                        // opened again for each piece: the file may have been renamed or deleted, then Windows does the rest alone
                        Microsoft.Win32.SafeHandles.SafeMemoryMappedFileHandle map;
                        using (var h = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            if (RandomAccess.GetLength(h) != length) return;
                            map = CreateFileMappingW(h, IntPtr.Zero, 2 /* PAGE_READONLY */, 0, 0, null);
                        }
                        using (map)
                        {
                            byte* v = map.IsInvalid ? null : MapViewOfFile(map, 4 /* FILE_MAP_READ */, (uint)(at >> 32), (uint)at, n);
                            if (v == null) return;
                            FlushViewOfFile(v, n);
                            UnmapViewOfFile(v);
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }) { IsBackground = true, Name = "write-soon", Priority = ThreadPriority.BelowNormal }.Start();
    }
    private const int Piece = 64 << 20;

    /// <summary>Has all that waits in memory for this file written now, whatever its name has become. Errors are left to the FlushFileBuffers that follows.</summary>
    internal static unsafe void WriteOut(Microsoft.Win32.SafeHandles.SafeFileHandle file)
    {
        long length = RandomAccess.GetLength(file);
        for (long at = 0; at < length; at += Piece)
            lock (Writing)
            {
                using var map = CreateFileMappingW(file, IntPtr.Zero, 2 /* PAGE_READONLY */, 0, 0, null);
                byte* v = map.IsInvalid ? null : MapViewOfFile(map, 4 /* FILE_MAP_READ */, (uint)(at >> 32), (uint)at, (nint)Math.Min(Piece, length - at));
                if (v == null) return;
                FlushViewOfFile(v, (nint)Math.Min(Piece, length - at));
                UnmapViewOfFile(v);
            }
    }

    /// <summary>Returns once this file is on the disk.</summary>
    internal static void WriteNow(string path)
    {
        using var h = File.OpenHandle(PathUtil.ToLong(path), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        RandomAccess.FlushToDisk(h);
    }
    private static readonly object Writing = new();

    /// <summary>Folders can have alternate streams too (notes of some programs): Windows does not copy them when it makes the folder. What cannot be read is left.</summary>
    internal static void CopyFolderStreams(string from, string to)
    {
        from = PathUtil.ToLong(from); to = PathUtil.ToLong(to);
        foreach (var name in Streams(from, long.MaxValue) ?? new())
        {
            try
            {
                using var a = new FileStream(from + name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var b = new FileStream(to + name, FileMode.Create, FileAccess.Write);
                a.CopyTo(b);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
        }
    }

    /// <summary>The names (":name:$DATA") of the alternate streams, or null when they cannot be listed or one is large.</summary>
    private static System.Collections.Generic.List<string>? Streams(string path, long max = MaxStream)
    {
        var list = new System.Collections.Generic.List<string>();
        IntPtr h = FindFirstStreamW(path, 0, out var data, 0);
        if (h == new IntPtr(-1)) return Marshal.GetLastWin32Error() is 38 or 87 ? list : null;   // none, or a file system without streams
        try
        {
            do
            {
                if (data.Name == "::$DATA") continue;
                if (data.Size > max) return null;
                list.Add(data.Name);
            } while (FindNextStreamW(h, out data));
            return list;
        }
        finally { FindClose(h); }
    }

    private static Exception Failure() { int e = Marshal.GetLastWin32Error(); return new IOException(new System.ComponentModel.Win32Exception(e).Message, unchecked((int)(0x80070000u | (uint)e))); }

    private static (long Total, long Free) Memory()
    {
        var m = new long[8]; m[0] = 64;      // MEMORYSTATUSEX: length and load, total, available…
        return GlobalMemoryStatusEx(m) ? (m[1], m[2]) : (0, 0);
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
        string full = PathUtil.IsOdd(path) ? path : Path.GetFullPath(path);
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal)) full = full.Substring(4);
        return full.Length < 3 || full[1] != ':' ? null : char.ToUpperInvariant(full[0]);
    }

    private static readonly ConcurrentDictionary<char, string> Disks = new();

    /// <summary>The disk a path is on: two drives cut from one disk are the same one. A network folder: its computer.</summary>
    internal static string DiskOf(string path)
    {
        if (Letter(path) is not { } l) return @"\\" + PathUtil.Plain(path).TrimStart('\\').Split('\\')[0].ToLowerInvariant();
        return Disks.GetOrAdd(l, letter =>
        {
            try
            {
                var type = new DriveInfo(letter + ":").DriveType;
                using var h = CreateFileW($@"\\.\{letter}:", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                var answer = new int[3];      // STORAGE_DEVICE_NUMBER: type, number, partition
                if (type != DriveType.Network && !h.IsInvalid && DeviceIoControl(h, 0x2D1080, new long[1], 0, answer, 12, out _, IntPtr.Zero)) return answer[0] + ":" + answer[1];
            }
            catch { }
            return letter.ToString();
        });
    }

    /// <summary>A letter can be given to another disk: asked again after a change.</summary>
    internal static void ForgetDisks() => Disks.Clear();

    private static readonly ConcurrentDictionary<char, bool> Solid = new();

    /// <summary>A local drive that says it has no seek penalty (SSD). Unknown, network and USB sticks that do not answer: false.</summary>
    internal static bool IsSolidState(string path)
    {
        if (HardDisksForTests || Letter(path) is not { } l) return false;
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
    [DllImport("kernel32.dll", SetLastError = true)] private static extern unsafe bool ReadProcessMemory(nint process, byte* from, byte* to, nint length, out nint read);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx([In, Out] long[] status);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, long[] input, int inLen, int[] output, int outLen, out int ret, IntPtr ov);
}
