using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// Copies one big file with several reads and writes in flight at once, which is what an SSD needs to run at full speed
/// (Windows' own copy sends them one after the other). Only between local drives without moving parts, and only for plain files:
/// anything special (compressed, encrypted, sparse, link, cloud file, large alternate streams) is left to CopyFileEx.
/// Dates, attributes and small alternate streams (the "downloaded from the Internet" mark) are kept, like Windows does.
/// </summary>
internal static class FastCopy
{
    public const long MinLength = 64L << 20;   // smaller files are copied side by side instead (CopyPool)
    private const int Chunk = 4 << 20, Workers = 4;
    private const long MaxStream = 1 << 20;
    private const FileAttributes Special = FileAttributes.Compressed | FileAttributes.Encrypted | FileAttributes.SparseFile | FileAttributes.ReparsePoint
        | FileAttributes.Offline | (FileAttributes)0x40000 /* recall on open */ | (FileAttributes)0x400000 /* recall on data access */;

    /// <summary>Copies to a file that must not exist. False: not a case for this method, nothing was done.</summary>
    public static bool TryCopy(string src, string dest, long length, CancellationToken ct, Action wait, Action<long> copied)
    {
        if (length < MinLength || !IsSolidState(src) || !IsSolidState(dest)) return false;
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
                using (var output = File.OpenHandle(d, FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.None, length))
                {
                    created = true;
                    long next = 0; Exception? failure = null;
                    void Work()
                    {
                        var buffer = GC.AllocateUninitializedArray<byte>(Chunk, pinned: true);
                        try
                        {
                            while (Volatile.Read(ref failure) == null)
                            {
                                wait();
                                ct.ThrowIfCancellationRequested();
                                long at = Interlocked.Add(ref next, Chunk) - Chunk;
                                if (at >= length) return;
                                int want = (int)Math.Min(Chunk, length - at), got = 0;
                                while (got < want)
                                {
                                    int n = RandomAccess.Read(input, buffer.AsSpan(got, want - got), at + got);
                                    if (n == 0) throw new EndOfStreamException();
                                    got += n;
                                }
                                RandomAccess.Write(output, buffer.AsSpan(0, want), at);
                                copied(want);
                            }
                        }
                        catch (Exception ex) { Interlocked.CompareExchange(ref failure, ex, null); }
                    }
                    var threads = Enumerable.Range(0, Workers - 1).Select(_ => new Thread(Work) { IsBackground = true, Name = "fast-copy" }).ToList();
                    foreach (var t in threads) t.Start();
                    Work();
                    foreach (var t in threads) t.Join();
                    if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                    if (RandomAccess.GetLength(output) != length) throw new EndOfStreamException();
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

    private static readonly ConcurrentDictionary<char, bool> Solid = new();

    /// <summary>A local drive that says it has no seek penalty (SSD). Unknown, network and USB sticks that do not answer: false.</summary>
    internal static bool IsSolidState(string path)
    {
        string full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal)) full = full.Substring(4);
        if (full.Length < 3 || full[1] != ':') return false;
        return Solid.GetOrAdd(char.ToUpperInvariant(full[0]), letter =>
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
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, long[] input, int inLen, int[] output, int outLen, out int ret, IntPtr ov);
}
