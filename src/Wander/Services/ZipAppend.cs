using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// Adds files to a ZIP archive. What it holds already is copied as it is, never decompressed: nothing in it can change. The new archive is written
/// beside the old one, checked, and only then takes its place.
/// </summary>
internal static class ZipAppend
{
    /// <param name="inner">The folder of the archive that receives them ("": the top).</param>
    public static void Run(string zip, string inner, IReadOnlyList<string> paths, List<string> missed, OperationJob job)
    {
        var before = new FileInfo(PathUtil.ToLong(zip));
        var (length, date) = (before.Length, before.LastWriteTimeUtc);
        HashSet<string> top; int count;
        string prefix = inner.Length == 0 ? "" : inner.Replace('\\', '/').Trim('/') + "/";
        using (var za = ZipFolder.Open(zip))
        {
            count = za.Entries.Count;
            top = za.Entries.Select(e => e.FullName.Replace('\\', '/')).Where(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && n.Length > prefix.Length)
                .Select(n => n[prefix.Length..].Split('/')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        string added = QueueJournal.TempFor(zip), whole = QueueJournal.TempFor(zip);
        foreach (var t in new[] { added, whole }) job.Writing?.Invoke(t, true);
        try
        {
            using (var fs = new FileStream(PathUtil.ToLong(added), FileMode.CreateNew))
            using (var za = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
                ShellExtras.AddItems(za, paths, prefix, top, zip, missed, job);
            int more = Join(zip, added, whole, job);
            using (var za = ZipFolder.Open(whole)) if (za.Entries.Count != count + more) throw new InvalidDataException();
            before.Refresh();
            if (!before.Exists || before.Length != length || before.LastWriteTimeUtc != date) throw new IOException(Tr("the archive was changed by another program meanwhile"));
            File.Replace(PathUtil.ToLong(whole), PathUtil.ToLong(zip), null);      // keeps its attributes and rights
        }
        finally
        {
            foreach (var t in new[] { added, whole }) { try { File.Delete(PathUtil.ToLong(t)); } catch { } job.Writing?.Invoke(t, false); }
        }
    }

    private sealed record End(long Offset, long Size, int Count, byte[] Comment);

    /// <summary>The files of both, then the two lists, those of the second one moved further. Returns how many the second one brings.</summary>
    internal static int Join(string first, string second, string to, OperationJob? job)
    {
        using var a = new FileStream(PathUtil.ToLong(first), FileMode.Open, FileAccess.Read, FileShare.Read);
        using var b = new FileStream(PathUtil.ToLong(second), FileMode.Open, FileAccess.Read, FileShare.Read);
        End x = Read(a), y = Read(b);
        if (x.Offset + y.Offset + x.Size + y.Size > uint.MaxValue - 1000L || x.Count + y.Count >= ushort.MaxValue) throw new IOException(TooBig());
        var list = new byte[y.Size];
        b.Position = y.Offset; b.ReadExactly(list);
        for (int p = 0; p < list.Length; )
        {
            if (p + 46 > list.Length || BitConverter.ToUInt32(list, p) != 0x02014b50) throw new InvalidDataException();
            BitConverter.TryWriteBytes(list.AsSpan(p + 42), (uint)(BitConverter.ToUInt32(list, p + 42) + x.Offset));
            p += 46 + BitConverter.ToUInt16(list, p + 28) + BitConverter.ToUInt16(list, p + 30) + BitConverter.ToUInt16(list, p + 32);
        }
        using var o = new FileStream(PathUtil.ToLong(to), FileMode.CreateNew);
        Copy(a, 0, x.Offset); Copy(b, 0, y.Offset); Copy(a, x.Offset, x.Size); o.Write(list);
        var end = new byte[22];
        BitConverter.TryWriteBytes(end, 0x06054b50u);
        BitConverter.TryWriteBytes(end.AsSpan(8), (ushort)(x.Count + y.Count)); BitConverter.TryWriteBytes(end.AsSpan(10), (ushort)(x.Count + y.Count));
        BitConverter.TryWriteBytes(end.AsSpan(12), (uint)(x.Size + y.Size)); BitConverter.TryWriteBytes(end.AsSpan(16), (uint)(x.Offset + y.Offset));
        BitConverter.TryWriteBytes(end.AsSpan(20), (ushort)x.Comment.Length);
        o.Write(end); o.Write(x.Comment);
        o.Flush(true);
        return y.Count;

        void Copy(Stream s, long at, long n)
        {
            s.Position = at;
            var buffer = new byte[1 << 20];
            while (n > 0) { int r = s.Read(buffer, 0, (int)Math.Min(n, buffer.Length)); if (r == 0) throw new EndOfStreamException(); o.Write(buffer, 0, r); n -= r; job?.Step(0); }
        }
    }

    private static string TooBig() => Tr("Wander cannot add files to this archive: it is too large or of an unusual kind. Extract it, then compress again.");

    private static End Read(FileStream s)
    {
        int n = (int)Math.Min(s.Length, 22 + 65535);
        var tail = new byte[n];
        s.Position = s.Length - n; s.ReadExactly(tail);
        for (int i = n - 22; i >= 0; i--)
        {
            if (BitConverter.ToUInt32(tail, i) != 0x06054b50 || i + 22 + BitConverter.ToUInt16(tail, i + 20) != n) continue;
            int count = BitConverter.ToUInt16(tail, i + 10); long size = BitConverter.ToUInt32(tail, i + 12), offset = BitConverter.ToUInt32(tail, i + 16);
            // a part of a set, the large format, or something before the archive (a program that extracts itself)
            if (BitConverter.ToUInt32(tail, i + 4) != 0 || count == ushort.MaxValue || size == uint.MaxValue || offset == uint.MaxValue || offset + size != s.Length - n + i) throw new IOException(TooBig());
            return new End(offset, size, count, tail[(i + 22)..]);
        }
        throw new InvalidDataException(Tr("the archive is damaged or protected by a password"));
    }
}
