using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Wander.Core;

/// <summary>
/// The "Network" place, inside Wander: computers found by Windows' network provider, mapped drives, and the shares of a computer.
/// Read-only; nothing is changed on the system. Computers that Windows cannot discover can be typed in the address bar (\\name).
/// </summary>
public static class NetworkBrowser
{
    /// <summary>Mapped network drives (instant).</summary>
    public static List<FileItem> MappedDrives()
    {
        var res = new List<FileItem>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Network) continue;
                res.Add(new FileItem(d.Name, d.Name.TrimEnd('\\'), true) { IsDrive = true, Path2 = d.Name, TypeOverride = Tr("Network drive") });
            }
            catch { }
        }
        return res;
    }

    /// <summary>Mapped network drives plus the computers the Windows network provider knows about (discovery is given a few seconds at most).</summary>
    public static List<FileItem> ListComputers(CancellationToken ct)
    {
        var res = MappedDrives();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var server in EnumerateServers(ct))
        {
            if (!seen.Add(server)) continue;
            res.Add(new FileItem(FolderReader.Network, server.TrimStart('\\'), true) { Path2 = "\\\\" + server.TrimStart('\\'), TypeOverride = Tr("Computer") });
        }
        return res;
    }

    /// <summary>The shared folders of a computer. Throws if the computer cannot be reached or refuses to list its shares.</summary>
    public static List<FileItem> ListShares(string server)
    {
        string name = server.TrimStart('\\').TrimEnd('\\');
        var res = new List<FileItem>();
        int resume = 0;
        int rc = NetShareEnum("\\\\" + name, 1, out IntPtr buf, -1, out int read, out int total, ref resume);
        try
        {
            if (rc == 5) throw new UnauthorizedAccessException(Tr("Windows refused to list the shares of {0}. Open a share directly (\\\\{0}\\share) to sign in.", name));
            if (rc is 53 or 1203 or 67) throw new IOException(Tr("The computer {0} cannot be reached.", name));
            if (rc != 0 && rc != 234) throw new IOException(new System.ComponentModel.Win32Exception(rc).Message);
            int size = Marshal.SizeOf<SHARE_INFO_1>();
            for (int i = 0; i < read; i++)
            {
                var s = Marshal.PtrToStructure<SHARE_INFO_1>(IntPtr.Add(buf, i * size));
                if (s.type != 0 || s.netname == null || s.netname.EndsWith('$')) continue; // disk shares only, no hidden admin shares
                res.Add(new FileItem("\\\\" + name, s.netname, true) { TypeOverride = Tr("Shared folder") });
            }
        }
        finally { if (buf != IntPtr.Zero) NetApiBufferFree(buf); }
        return res;
    }

    // ---------------------------------------------------------------------------------------------
    //  Computers: WNetEnumResource, breadth first, a few levels deep, bounded in time
    // ---------------------------------------------------------------------------------------------

    private static IEnumerable<string> EnumerateServers(CancellationToken ct)
    {
        var found = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        void Walk(NETRESOURCE? parent, int depth)
        {
            if (depth > 3 || clock.ElapsedMilliseconds > 6000 || ct.IsCancellationRequested) return;
            IntPtr h;
            int rc;
            if (parent is { } p) { var pp = p; rc = WNetOpenEnum(2, 0, 0, ref pp, out h); }
            else rc = WNetOpenEnum(2, 0, 0, IntPtr.Zero, out h);
            if (rc != 0) return;
            try
            {
                var children = new List<NETRESOURCE>();
                int bufSize = 16 * 1024;
                IntPtr buf = Marshal.AllocHGlobal(bufSize);
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        int count = -1, size = bufSize;
                        int r = WNetEnumResource(h, ref count, buf, ref size);
                        if (r == 234 && size > bufSize) { Marshal.FreeHGlobal(buf); bufSize = size; buf = Marshal.AllocHGlobal(bufSize); continue; }
                        if (r != 0) break;
                        int stride = Marshal.SizeOf<NETRESOURCE>();
                        for (int i = 0; i < count; i++) children.Add(Marshal.PtrToStructure<NETRESOURCE>(IntPtr.Add(buf, i * stride)));
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
                foreach (var c in children)
                {
                    if (c.dwDisplayType == 2 && !string.IsNullOrEmpty(c.lpRemoteName)) found.Enqueue(c.lpRemoteName);       // RESOURCEDISPLAYTYPE_SERVER
                    else if ((c.dwUsage & 2) != 0) Walk(c, depth + 1);                                                    // RESOURCEUSAGE_CONTAINER
                }
            }
            finally { WNetCloseEnum(h); }
        }
        // The network provider can take a long time (or never answer): wait a few seconds, keep what was found.
        var walker = System.Threading.Tasks.Task.Run(() => { try { Walk(null, 0); } catch { } }, CancellationToken.None);
        walker.Wait(4000);
        return found.ToArray();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NETRESOURCE
    {
        public int dwScope, dwType, dwDisplayType, dwUsage;
        public string? lpLocalName, lpRemoteName, lpComment, lpProvider;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHARE_INFO_1
    {
        public string? netname;
        public uint type;
        public string? remark;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] private static extern int WNetOpenEnum(int scope, int type, int usage, ref NETRESOURCE res, out IntPtr h);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] private static extern int WNetOpenEnum(int scope, int type, int usage, IntPtr res, out IntPtr h);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] private static extern int WNetEnumResource(IntPtr h, ref int count, IntPtr buf, ref int size);
    [DllImport("mpr.dll")] private static extern int WNetCloseEnum(IntPtr h);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetShareEnum(string server, int level, out IntPtr buf, int prefMax, out int read, out int total, ref int resume);
    [DllImport("netapi32.dll")] private static extern int NetApiBufferFree(IntPtr buf);
}
