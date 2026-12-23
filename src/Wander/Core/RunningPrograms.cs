using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;

namespace Wander.Core;

/// <summary>
/// A program that is running from a file. <see cref="CanClose"/> is false for programs of Windows, services, programs of another
/// account or running as administrator, and Wander itself: <see cref="NotClosableWhy"/> then says why, and Wander never offers to close it.
/// </summary>
public sealed record RunningProgram(int Pid, string Name, string ImagePath, long StartTime, string? NotClosableWhy)
{
    public bool CanClose => NotClosableWhy == null;
}

/// <summary>
/// Finds the programs that run from a file or from a folder, and closes them on request.
/// A program is matched by the identity of its file on the disk (volume + file number), never by its name: another "Terminus.exe"
/// elsewhere is not the one that was clicked. Closing asks the program to close (like its own close button); stopping it by force
/// is a separate step that the caller must confirm.
/// </summary>
public static class RunningPrograms
{
    /// <summary>Programs whose executable is <paramref name="path"/> (a file), or lies inside it (a folder, at any depth).</summary>
    public static List<RunningProgram> From(string path)
    {
        var res = new List<RunningProgram>();
        try
        {
            bool dir = Directory.Exists(path);
            var id = dir ? null : FileId(path);
            string? root = dir ? FinalPath(path) : null;
            if (!dir && id == null) return res;
            if (dir && root == null) return res;
            string rootSlash = root == null ? "" : root.TrimEnd('\\') + "\\";
            string name = Path.GetFileName(path);
            foreach (int pid in Pids())
            {
                string? image = ImageOf(pid);
                if (image == null) continue;
                if (!dir)
                {
                    // cheap filter first, then the real proof: same file on the same volume
                    if (!string.Equals(Path.GetFileName(image), name, StringComparison.OrdinalIgnoreCase)) continue;
                    if (FileId(image) is not { } other || !other.Equals(id)) continue;
                }
                else
                {
                    string? fin = FinalPath(image);
                    if (fin == null || !fin.StartsWith(rootSlash, StringComparison.OrdinalIgnoreCase)) continue;
                }
                var p = Describe(pid, image);
                if (p != null) res.Add(p);
            }
        }
        catch { }
        return res;
    }

    /// <summary>
    /// Every program that keeps <paramref name="path"/> from being renamed or moved: it runs from it, has a file of it open, or works in one of
    /// its folders. Windows refuses to rename a folder as long as anything inside is open. Read-only, and it stops looking after about
    /// <paramref name="maxMs"/>: a very large folder may then give an incomplete answer.
    /// </summary>
    public static List<RunningProgram> Holders(string path, int maxMs = 2500)
    {
        var clock = Stopwatch.StartNew();
        var res = From(path);
        var pids = new HashSet<int>();
        try
        {
            if (!Directory.Exists(PathUtil.ToLong(path))) pids.UnionWith(FileProblem.PidsUsing(new[] { path }));
            else
            {
                // the folders nearest to the top first: programs usually hold those
                var folders = new List<string> { path };
                var files = new List<string>();
                var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
                for (int i = 0; i < folders.Count && files.Count < 50000 && clock.ElapsedMilliseconds < maxMs / 3; i++)
                    try
                    {
                        foreach (var e in new DirectoryInfo(folders[i]).EnumerateFileSystemInfos("*", opt))
                            if (e is DirectoryInfo) folders.Add(e.FullName); else files.Add(e.FullName);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                for (int i = 0; i < files.Count && clock.ElapsedMilliseconds < maxMs * 2 / 3; i += 2000)
                    pids.UnionWith(FileProblem.PidsUsing(files.GetRange(i, Math.Min(2000, files.Count - i)).ToArray()));
                Parallel.ForEach(folders, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8) }, (f, state) =>
                {
                    if (clock.ElapsedMilliseconds > maxMs) { state.Stop(); return; }
                    var found = PidsOnFolder(f);
                    if (found.Count > 0) lock (pids) pids.UnionWith(found);
                });
            }
        }
        catch { }
        foreach (int pid in pids)
        {
            if (res.Any(r => r.Pid == pid)) continue;
            if (ImageOf(pid) is { } image) { if (Describe(pid, image) is { } p) res.Add(p); continue; }
            try
            {
                using var other = Process.GetProcessById(pid);
                res.Add(new RunningProgram(pid, other.ProcessName, "", 0, Tr("Windows does not let Wander look at it (protected or system program).")));
            }
            catch { }   // it ended meanwhile
        }
        return res;
    }

    /// <summary>The programs that have this very folder open (as their current folder, or to follow its changes). Windows' Restart Manager only knows files.</summary>
    internal static List<int> PidsOnFolder(string path)
    {
        var res = new List<int>();
        var h = CreateFileW(PathUtil.ToLong(path), 0x80 /* FILE_READ_ATTRIBUTES */, 7, IntPtr.Zero, 3, 0x02000000 | 0x00200000, IntPtr.Zero);
        if (h == new IntPtr(-1)) return res;
        try
        {
            var buf = new byte[8 + 8 * 1024];   // FILE_PROCESS_IDS_USING_FILE_INFORMATION: a count, then the process ids
            if (NtQueryInformationFile(h, out _, buf, (uint)buf.Length, 47) != 0) return res;
            int n = Math.Min(BitConverter.ToInt32(buf, 0), 1024);
            for (int i = 0; i < n; i++) if (BitConverter.ToInt64(buf, 8 + 8 * i) is > 4 and var pid) res.Add((int)pid);
        }
        finally { CloseHandle(h); }
        return res;
    }

    public enum CloseResult { Closed, StillRunning, Refused, Gone }

    /// <summary>Asks the program to close (WM_CLOSE to its windows) and waits up to <paramref name="waitMs"/>.</summary>
    public static async Task<CloseResult> AskToCloseAsync(RunningProgram p, int waitMs = 6000)
    {
        if (!p.CanClose) return CloseResult.Refused;
        if (!StillSame(p)) return CloseResult.Gone;
        int windows = 0;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint owner);
            if (owner == p.Pid && IsWindowVisible(h)) { PostMessageW(h, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero); windows++; }
            return true;
        }, IntPtr.Zero);
        if (windows == 0) return CloseResult.StillRunning;      // no window to ask (console or background program): only a forced stop remains
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < waitMs)
        {
            await Task.Delay(150);
            if (!StillSame(p)) return CloseResult.Closed;
        }
        return CloseResult.StillRunning;
    }

    /// <summary>Stops the program at once (unsaved work in it is lost): only after the user confirmed.</summary>
    public static async Task<CloseResult> ForceAsync(RunningProgram p)
    {
        if (!p.CanClose) return CloseResult.Refused;
        if (!StillSame(p)) return CloseResult.Gone;
        var h = OpenProcess(PROCESS_TERMINATE | PROCESS_QUERY_LIMITED | SYNCHRONIZE, false, (uint)p.Pid);
        if (h == IntPtr.Zero) return CloseResult.Refused;
        try
        {
            if (!TerminateProcess(h, 1)) return CloseResult.Refused;
            await Task.Run(() => WaitForSingleObject(h, 5000));
            return CloseResult.Closed;
        }
        finally { CloseHandle(h); }
    }

    /// <summary>The same program is still running: same process id, same start time, same file (a reused id is not it).</summary>
    public static bool StillSame(RunningProgram p)
    {
        if (StartTimeOf(p.Pid) is not { } st || st != p.StartTime) return false;
        string? image = ImageOf(p.Pid);
        return image != null && FileId(image) is { } a && FileId(p.ImagePath) is { } b && a.Equals(b);
    }

    // ------------------------------------------------------------------------------------------------ what may be closed

    private static RunningProgram? Describe(int pid, string image)
    {
        if (StartTimeOf(pid) is not { } start) return null;
        string name = Path.GetFileName(image);
        return new RunningProgram(pid, name, image, start, WhyNotClosable(pid, image));
    }

    /// <summary>Why this program must not be closed from Wander, or null when it may be.</summary>
    internal static string? WhyNotClosable(int pid, string image)
    {
        if (pid == Environment.ProcessId) return Tr("This is Wander itself.");
        if (pid <= 4) return Tr("It is part of Windows.");
        string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (windir.Length > 0 && image.StartsWith(windir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return Tr("It is part of Windows.");
        if (!ProcessIdToSessionId((uint)pid, out uint session) || session == 0) return Tr("It is a Windows service or a system program.");
        if (ProcessIdToSessionId((uint)Environment.ProcessId, out uint mine) && session != mine) return Tr("It runs in another Windows session.");
        var h = OpenProcess(PROCESS_QUERY_LIMITED, false, (uint)pid);
        if (h == IntPtr.Zero) return Tr("Windows does not let Wander look at it (protected or system program).");
        try
        {
            if (IsProcessCritical(h, out bool critical) && critical) return Tr("It is part of Windows.");
            if (!OpenProcessToken(h, 0x0008 /* TOKEN_QUERY */, out IntPtr tok)) return Tr("Windows does not let Wander look at it (protected or system program).");
            try
            {
                var sid = TokenUser(tok);
                if (sid == null) return Tr("Windows does not let Wander look at it (protected or system program).");
                if (sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || sid.IsWellKnown(WellKnownSidType.LocalServiceSid) || sid.IsWellKnown(WellKnownSidType.NetworkServiceSid))
                    return Tr("It is a Windows service or a system program.");
                if (sid != WindowsIdentity.GetCurrent().User) return Tr("It belongs to another account.");
                if (IsElevated(tok) && !FileProblem.IsElevated()) return Tr("It runs as administrator: close it from its own window.");
            }
            finally { CloseHandle(tok); }
        }
        finally { CloseHandle(h); }
        return null;
    }

    // ------------------------------------------------------------------------------------------------ Windows calls

    private static IEnumerable<int> Pids()
    {
        var buf = new uint[4096];
        if (!K32EnumProcesses(buf, (uint)(buf.Length * 4), out uint bytes)) yield break;
        for (int i = 0; i < bytes / 4; i++) if (buf[i] > 4) yield return (int)buf[i];
    }

    private static string? ImageOf(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED, false, (uint)pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024); uint n = (uint)sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    private static long? StartTimeOf(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED, false, (uint)pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            if (!GetProcessTimes(h, out long created, out long exited, out _, out _)) return null;
            if (GetExitCodeProcess(h, out uint code) && code != 259 /* STILL_ACTIVE */) return null;
            return created;
        }
        finally { CloseHandle(h); }
    }

    /// <summary>Volume serial number and file number: the identity of a file, whatever path, case or short name leads to it.</summary>
    internal static (uint Volume, uint High, uint Low)? FileId(string path)
    {
        var h = CreateFileW(PathUtil.ToLong(path), 0, 7, IntPtr.Zero, 3, 0x02000000 /* BACKUP_SEMANTICS */, IntPtr.Zero);
        if (h == new IntPtr(-1)) return null;
        try { return GetFileInformationByHandle(h, out var info) ? (info.VolumeSerialNumber, info.FileIndexHigh, info.FileIndexLow) : null; }
        finally { CloseHandle(h); }
    }

    /// <summary>The real path of a file or folder (links, short names and drive letters made by subst resolved), without the \\?\ prefix.</summary>
    internal static string? FinalPath(string path)
    {
        var h = CreateFileW(PathUtil.ToLong(path), 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        if (h == new IntPtr(-1)) return null;
        try
        {
            var sb = new StringBuilder(1024);
            uint n = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, 0);
            if (n == 0 || n >= sb.Capacity) return null;
            string s = sb.ToString();
            if (s.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) return @"\\" + s.Substring(8);
            if (s.StartsWith(@"\\?\", StringComparison.Ordinal)) return s.Substring(4);
            return s;
        }
        finally { CloseHandle(h); }
    }

    private static SecurityIdentifier? TokenUser(IntPtr tok)
    {
        GetTokenInformation(tok, 1 /* TokenUser */, IntPtr.Zero, 0, out int len);
        if (len <= 0) return null;
        var mem = Marshal.AllocHGlobal(len);
        try
        {
            if (!GetTokenInformation(tok, 1, mem, len, out _)) return null;
            return new SecurityIdentifier(Marshal.ReadIntPtr(mem));
        }
        finally { Marshal.FreeHGlobal(mem); }
    }

    private static bool IsElevated(IntPtr tok)
    {
        var mem = Marshal.AllocHGlobal(4);
        try { return GetTokenInformation(tok, 20 /* TokenElevation */, mem, 4, out _) && Marshal.ReadInt32(mem) != 0; }
        finally { Marshal.FreeHGlobal(mem); }
    }

    private const uint PROCESS_TERMINATE = 0x0001, PROCESS_QUERY_LIMITED = 0x1000, SYNCHRONIZE = 0x00100000;

    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint FileAttributes; public long CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    private delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern bool K32EnumProcesses([Out] uint[] ids, uint size, out uint needed);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref uint size);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll")] private static extern bool ProcessIdToSessionId(uint pid, out uint session);
    [DllImport("kernel32.dll")] private static extern bool IsProcessCritical(IntPtr h, out bool critical);
    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(IntPtr h, uint code);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [StructLayout(LayoutKind.Sequential)] private struct IO_STATUS_BLOCK { public IntPtr Status, Information; }
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationFile(IntPtr h, out IO_STATUS_BLOCK io, byte[] info, uint size, int cls);
    [DllImport("kernel32.dll")] private static extern bool GetFileInformationByHandle(IntPtr h, out BY_HANDLE_FILE_INFORMATION info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GetFinalPathNameByHandleW(IntPtr h, StringBuilder path, uint size, uint flags);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr tok, int cls, IntPtr info, int len, out int needed);
}
