using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Wander.Core;

namespace Wander.Services;

/// <summary>Links that stand for a folder: junctions (and mounted drives) and symbolic links. Other special folders (OneDrive…) are ordinary ones here.</summary>
internal static class FolderLink
{
    private const uint Junction = 0xA0000003, Symbolic = 0xA000000C;

    public static bool Is(string path, FileSystemInfo? known = null)
    {
        try { if (((known?.Attributes ?? File.GetAttributes(PathUtil.ToLong(path))) & FileAttributes.ReparsePoint) == 0) return false; } catch { return false; }
        return Read(path) is { } d && BitConverter.ToUInt32(d) is Junction or Symbolic;
    }

    public static bool SameTarget(string a, string b) => Read(a) is { } x && Read(b) is { } y && x.AsSpan().SequenceEqual(y);

    /// <summary>Makes the same link under another name (it must be free). Returns why it could not, or null.</summary>
    public static string? Clone(string link, string made)
    {
        if (Read(link) is not { } data) return Tr("Windows refused the operation");
        string to = PathUtil.ToLong(made);
        try
        {
            if (BitConverter.ToUInt32(data) == Symbolic)
            {
                Directory.CreateSymbolicLink(to, new DirectoryInfo(PathUtil.ToLong(link)).LinkTarget!);
                return null;
            }
            Directory.CreateDirectory(to);
            using (var h = CreateFileW(to, 0x40000000 /* GENERIC_WRITE */, 7, IntPtr.Zero, 3, Flags, IntPtr.Zero))
                if (!h.IsInvalid && DeviceIoControl(h, 0x900A4 /* FSCTL_SET_REPARSE_POINT */, data, data.Length, null, 0, out _, IntPtr.Zero)) return null;
            string why = new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message;
            Directory.Delete(to);
            return why;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
    }

    private const uint Flags = 0x02000000 /* BACKUP_SEMANTICS */ | 0x00200000 /* OPEN_REPARSE_POINT: the link, not what it leads to */;

    private static byte[]? Read(string path)
    {
        using var h = CreateFileW(PathUtil.ToLong(path), 0x80 /* attributes */, 7, IntPtr.Zero, 3, Flags, IntPtr.Zero);
        var data = new byte[16 * 1024];
        return !h.IsInvalid && DeviceIoControl(h, 0x900A8 /* FSCTL_GET_REPARSE_POINT */, null, 0, data, data.Length, out int n, IntPtr.Zero) ? data[..n] : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[]? input, int inLen, [Out] byte[]? output, int outLen, out int ret, IntPtr ov);
}
