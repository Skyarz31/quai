using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Wander.Services;

namespace Wander.Core;

/// <summary>
/// The order of names in the Windows Explorer, in the language of the session: "école" beside "ecole", "_notes" before the letters,
/// "file2" before "file10". Windows gives each name a key once; two keys are then compared byte by byte, which is what keeps a folder of
/// 100,000 files instant.
/// </summary>
internal static class NameOrder
{
    private const uint SortKey = 0x400, IgnoreCase = 0x1, DigitsAsNumbers = 0x8;

    public static int Compare(string a, string b)
    {
        int r = CompareStringEx(null, IgnoreCase | DigitsAsNumbers, a, a.Length, b, b.Length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return r == 0 ? string.Compare(a, b, StringComparison.OrdinalIgnoreCase) : r - 2;
    }

    public static byte[] Key(string name)
    {
        if (name.Length == 0) return Array.Empty<byte>();
        Span<byte> room = stackalloc byte[1024];
        int n = LCMapStringEx(null, SortKey | IgnoreCase | DigitsAsNumbers, name, name.Length, ref MemoryMarshal.GetReference(room), room.Length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (n > 0) return room.Slice(0, n).ToArray();
        // longer than the room: asks for the size first
        n = LCMapStringEx(null, SortKey | IgnoreCase | DigitsAsNumbers, name, name.Length, ref MemoryMarshal.GetReference(Span<byte>.Empty), 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (n <= 0) return System.Text.Encoding.BigEndianUnicode.GetBytes(name.ToUpperInvariant());
        var key = new byte[n];
        LCMapStringEx(null, SortKey | IgnoreCase | DigitsAsNumbers, name, name.Length, ref key[0], n, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return key;
    }

    private static readonly ConcurrentDictionary<string, byte[]> Types = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The key of the type name shown in the "Type" column, for a file extension.</summary>
    public static byte[] TypeKey(FileItem f) => Types.TryGetValue(f.Ext, out var key) ? key : Types[f.Ext] = Key(IconCache.TypeName(f));

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int CompareStringEx(string? locale, uint flags, string a, int na, string b, int nb, IntPtr version, IntPtr reserved, IntPtr param);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int LCMapStringEx(string? locale, uint flags, string source, int n, ref byte dest, int room, IntPtr version, IntPtr reserved, IntPtr param);
}
