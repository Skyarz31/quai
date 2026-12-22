using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// Whether two paths lead to the same file or folder: a mapped drive or a share of this PC, a <c>subst</c> letter, a junction. Replacing a file
/// by itself would destroy it. When Windows cannot tell for sure, the answer is "the same": nothing is replaced nor deleted then.
/// </summary>
internal static class SameItem
{
    public static bool Is(string a, string b)
    {
        using var ha = Open(a, 0x80 /* attributes */, 7);
        using var hb = Open(b, 0x80, 7);
        if (ha.IsInvalid || hb.IsInvalid || !GetFileInformationByHandle(ha, out var ia) || !GetFileInformationByHandle(hb, out var ib)) return false;
        if (ia.Serial != ib.Serial || ia.IndexHigh != ib.IndexHigh || ia.IndexLow != ib.IndexLow || ia.IndexHigh == 0 && ia.IndexLow == 0) return false;

        string? va = Volume(a), vb = Volume(b);
        if (va != null && vb != null)
        {
            if (!va.Equals(vb, StringComparison.OrdinalIgnoreCase)) return false;                  // a cloned disk has the same numbers
            return ia.Links < 2 || (ia.Attributes & 0x10) != 0 || string.Equals(FinalPath(ha), FinalPath(hb), StringComparison.OrdinalIgnoreCase);   // two names (hard links) of one file are two items
        }
        // through the network: the same numbers may still be another disk. Held open by one name, the same file cannot be opened alone by the other.
        using var held = Open(a, 0x80000000 /* GENERIC_READ */, 7);
        if (held.IsInvalid) return true;
        using var alone = Open(b, 0x80000000, 0);
        return alone.IsInvalid;
    }

    /// <summary>Whether <paramref name="folder"/> is <paramref name="item"/> or somewhere under it, whatever the way it is written.</summary>
    public static bool IsInside(string item, string folder)
    {
        string? p;
        using (var h = Open(folder, 0x80, 7)) p = h.IsInvalid ? folder : FinalPath(h) ?? folder;
        for (; !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p)) if (Is(item, p)) return true;
        return false;
    }

    /// <summary>The real place of an item, links and junctions of the way resolved. Null when it cannot be opened.</summary>
    public static string? RealPath(string path) { using var h = Open(path, 0x80, 7); return h.IsInvalid ? null : FinalPath(h); }

    private static string? FinalPath(SafeFileHandle h)
    {
        var sb = new StringBuilder(32768);
        uint n = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, 0);
        return n == 0 || n >= sb.Capacity ? null : sb.ToString();
    }

    /// <summary>The volume of a drive of this PC, or null (network, subst).</summary>
    private static string? Volume(string path)
    {
        var root = new StringBuilder(1024); var name = new StringBuilder(64);
        return GetVolumePathNameW(PathUtil.ToLong(path), root, root.Capacity) && GetVolumeNameForVolumeMountPointW(root.ToString(), name, name.Capacity) ? name.ToString() : null;
    }

    private static SafeFileHandle Open(string path, uint access, uint share) =>
        CreateFileW(PathUtil.ToLong(path), access, share, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0x02000000 /* BACKUP_SEMANTICS: folders too */, IntPtr.Zero);

    [StructLayout(LayoutKind.Sequential)]
    private struct Info { public uint Attributes; public uint C1, C2, A1, A2, W1, W2; public uint Serial, SizeHigh, SizeLow, Links, IndexHigh, IndexLow; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetFileInformationByHandle(SafeFileHandle h, out Info info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder path, uint size, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool GetVolumePathNameW(string path, StringBuilder root, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool GetVolumeNameForVolumeMountPointW(string mount, StringBuilder name, int size);
}
