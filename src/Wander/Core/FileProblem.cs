using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace Wander.Core;

/// <summary>
/// What went wrong with one item, in plain words: the reason, why it happens, what to do about it, and the programs that hold the file.
/// <see cref="AdminMayHelp"/> is true only when the reason is a missing permission that an administrator can have (never for files owned by Windows itself).
/// </summary>
public sealed record Problem(string Path, string Reason, string Why, string Suggestion, IReadOnlyList<string> UsedBy, bool AdminMayHelp)
{
    public string Name => System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(Path)) is { Length: > 0 } n ? n : Path;
    /// <summary>The programs that run from this file or folder (the reason it is locked), when that is the cause.</summary>
    public IReadOnlyList<RunningProgram> Running { get; init; } = Array.Empty<RunningProgram>();
}

/// <summary>Explains why an item cannot be deleted, moved or copied. Read-only: it only looks (it never changes a permission or closes a program).</summary>
public static class FileProblem
{
    public static bool IsElevated()
    {
        try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; }
    }

    /// <summary>The Windows error behind an exception (its HRESULT when it wraps a Win32 error), or 0.</summary>
    public static int Win32Code(Exception ex)
    {
        if (ex is AggregateException ag && ag.InnerExceptions.Count > 0) return Win32Code(ag.InnerExceptions[0]);
        int hr = ex.HResult;
        if ((hr & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000)) return hr & 0xFFFF;
        return ex switch
        {
            UnauthorizedAccessException => 5,
            FileNotFoundException => 2,
            DirectoryNotFoundException => 3,
            PathTooLongException => 206,
            _ => 0,
        };
    }

    /// <summary>Asks Windows why the item could not be deleted, without deleting anything (opens it with the "delete" right only).</summary>
    public static int ProbeDelete(string path)
    {
        var h = CreateFileW(PathUtil.ToLong(path), 0x10000 /* DELETE */, 7, IntPtr.Zero, 3, 0x02000000 | 0x00200000, IntPtr.Zero);
        if (h == new IntPtr(-1)) return Marshal.GetLastWin32Error();
        CloseHandle(h);
        return 0;
    }

    public static Problem Diagnose(string path, Exception? ex)
    {
        int code = ex != null ? Win32Code(ex) : ProbeDelete(path);
        var usedBy = code is 32 or 33 || (ex is IOException && code == 0) ? ProcessesUsing(path) : new List<string>();
        bool elevated = IsElevated();

        // A running program locks its own file: Windows answers "access denied" (5) or "in use" (32), even to an administrator.
        if (code is 5 or 32 or 33 or 145 || Directory.Exists(path))
        {
            var running = RunningPrograms.From(path);
            if (running.Count > 0) return RunningProblem(path, running, usedBy);
            // a folder in use is refused with "access denied" too, although nothing is wrong with its permissions
            if (code is 5 or 32 or 33 && Directory.Exists(path) && ProbeDelete(path) != 5 && RunningPrograms.Holders(path, 1500) is { Count: > 0 } holders)
            {
                usedBy = holders.Select(h => h.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                code = 32;
            }
        }

        switch (code)
        {
            case 2:
            case 3:
                return new Problem(path, Tr("It no longer exists"), Tr("The item was moved, renamed or deleted by another program (or on another computer) while Wander was working."),
                    Tr("Refresh the folder (F5)."), usedBy, false);

            case 32:
            case 33:
                string who = usedBy.Count > 0 ? string.Join(", ", usedBy) : "";
                return new Problem(path, who.Length > 0 ? Tr("Open in {0}", who) : Tr("In use by another program"),
                    Tr("Windows does not allow an open file to be deleted or moved: the program that opened it asked for exclusive access."),
                    who.Length > 0 ? Tr("Close {0} (or the document in it), then try again.", who) : Tr("Close the programs that may be using it (Office, a video player, a backup or sync tool), then try again. If it keeps happening, restart the computer."),
                    usedBy, false);

            case 5:
                return AccessDenied(path, elevated, usedBy);

            case 145:
                return new Problem(path, Tr("The folder is not empty"), Tr("Something inside this folder could not be removed (see the other items listed), so the folder itself stays."),
                    Tr("Fix the items listed with it, then try again."), usedBy, false);

            case 19:
                return new Problem(path, Tr("Write-protected"), Tr("The disk, the memory card or the file is protected against changes (a switch on the card, a read-only mount, or a policy)."),
                    Tr("Remove the protection (unlock the card or the disk), or copy the file somewhere else."), usedBy, false);

            case 112:
                return new Problem(path, Tr("Not enough disk space"), Tr("The destination disk is full."),
                    Tr("Free some space (empty the Recycle Bin, delete large files) or choose another disk, then try again."), usedBy, false);

            case 206:
                return new Problem(path, Tr("The path is too long"), Tr("The full path of this item is longer than Windows allows for most programs."),
                    Tr("Move the item closer to the root of the disk, or shorten the names of its folders."), usedBy, false);

            case 21:
            case 53:
            case 64:
            case 67:
            case 1231:
                return new Problem(path, Tr("The disk or the network location is not reachable"), Tr("The drive is not ready or disconnected, or the network share does not answer."),
                    Tr("Check that the drive is plugged in or that you are connected to the network, then try again."), usedBy, false);

            case 23:
            case 1117:
            case 1392:
            case 1393:
                return new Problem(path, Tr("The disk reports a read or write error"), Tr("Windows could not read or write this item: the disk, the cable or the file system may be damaged."),
                    Tr("Copy what you can to another disk, then run a disk check (chkdsk) on this one."), usedBy, false);

            case >= 358 and <= 410:
                return new Problem(path, Tr("OneDrive cannot answer"), Tr("This item is a OneDrive file whose cloud copy cannot be reached right now (OneDrive is closed, paused, offline or signed out)."),
                    Tr("Open OneDrive, check that it is signed in and online, then try again."), usedBy, false);

            case 123:
            case 161:
                return new Problem(path, Tr("The name is not valid"), Tr("Windows does not accept this name (forbidden character, a reserved name such as CON, or a space or a dot at the end)."),
                    Tr("Rename the item with a simpler name, then try again."), usedBy, false);

            case 183:
                return new Problem(path, Tr("An item with this name already exists"), Tr("The destination already holds an item with the same name."),
                    Tr("Rename one of them, or choose Replace in the conflict window."), usedBy, false);
        }

        string detail = ex?.Message ?? "";
        return new Problem(path, detail.Length > 0 ? detail : Tr("Windows refused the operation"), code != 0 ? Tr("Windows error code {0}.", code) : Tr("No more detail is available from Windows."),
            Tr("Try again. If it keeps failing, restart the computer, or search the error code online."), usedBy, false);
    }

    internal static Problem RunningProblem(string path, List<RunningProgram> running, List<string> usedBy)
    {
        bool dir = Directory.Exists(path);
        string names = string.Join(", ", running.Select(r => r.Name).Distinct(StringComparer.OrdinalIgnoreCase));
        string reason = dir ? Tr("A program in this folder is running: {0}", names) : Tr("The program {0} is running", names);
        string why = Tr("Windows locks the file of a program while it runs: nobody can delete, move or replace it until the program stops, not even an administrator.");
        var blocked = running.FirstOrDefault(r => !r.CanClose);
        string what = blocked == null
            ? Tr("Choose “Close the program”: Wander asks it to close, then tries again.")
            : Tr("Wander will not close {0}: {1} Close it yourself if you can (or restart the computer), then try again.", blocked.Name, blocked.NotClosableWhy!);
        return new Problem(path, reason, why, what, usedBy, false) { Running = running };
    }

    private static Problem AccessDenied(string path, bool elevated, List<string> usedBy)
    {
        string? windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        bool inWindows = windir.Length > 0 && (path.Equals(windir, StringComparison.OrdinalIgnoreCase) || PathUtil.IsSubPath(windir, path));
        bool sysVol = path.IndexOf("System Volume Information", StringComparison.OrdinalIgnoreCase) >= 0;
        string? owner = OwnerOf(path);
        bool systemOwned = owner != null && (owner.EndsWith("TrustedInstaller", StringComparison.OrdinalIgnoreCase) || owner.EndsWith("SYSTEM", StringComparison.OrdinalIgnoreCase));

        if (inWindows || sysVol || owner != null && owner.EndsWith("TrustedInstaller", StringComparison.OrdinalIgnoreCase))
            return new Problem(path, Tr("Protected by Windows"), Tr("This item belongs to the operating system (owner: {0}). Windows keeps it locked, even for administrators, because removing it can break Windows.", owner ?? "Windows"),
                Tr("Leave it alone. If it is leftover from a program, uninstall the program instead, or use Disk Cleanup."), usedBy, false);

        // A read-only attribute alone does not stop Wander (it clears it) but explains why another tool refused.
        try
        {
            var a = File.GetAttributes(PathUtil.ToLong(path));
            if ((a & FileAttributes.ReadOnly) != 0 && !elevated && owner != null && IsMe(owner))
                return new Problem(path, Tr("Marked read-only"), Tr("The read-only attribute is set and Windows still refused the change."), Tr("Right-click, Properties, untick Read-only, then try again."), usedBy, false);
        }
        catch { }

        string reason = Tr("You do not have the permission");
        string why = owner != null
            ? Tr("This item belongs to {0}, and your account is not allowed to change it. Permissions can be restricted by its owner, by the folder it is in, or by a policy.", owner)
            : Tr("Your account is not allowed to change this item (its owner, its folder or a policy restricts it).");
        if (systemOwned) why = Tr("This item belongs to {0}, and your account is not allowed to change it.", owner!);

        if (!elevated)
            return new Problem(path, reason, why, Tr("An administrator may be able to remove it: choose “Try again as administrator”. Windows will ask you to confirm."), usedBy, true);
        return new Problem(path, reason, why,
            Tr("Wander already runs as administrator and was still refused. Right-click the item, Properties, Security, Advanced: take ownership, then try again."), usedBy, false);
    }

    private static bool IsMe(string owner)
    {
        try { return owner.Equals(WindowsIdentity.GetCurrent().Name, StringComparison.OrdinalIgnoreCase); } catch { return false; }
    }

    private static string? OwnerOf(string path)
    {
        try
        {
            string lp = PathUtil.ToLong(path);
            FileSystemSecurity sec = Directory.Exists(path) ? new DirectoryInfo(lp).GetAccessControl(AccessControlSections.Owner) : new FileInfo(lp).GetAccessControl(AccessControlSections.Owner);
            return sec.GetOwner(typeof(NTAccount))?.Value;
        }
        catch { return null; }
    }

    // ---------------------------------------------------------------------------------------- who holds a file (Restart Manager)

    /// <summary>Names of the programs that currently have this file or this very folder open. Empty when unknown.</summary>
    public static List<string> ProcessesUsing(string path)
    {
        var names = new List<string>();
        void Add(string n) { if (!string.IsNullOrWhiteSpace(n) && !names.Contains(n, StringComparer.OrdinalIgnoreCase)) names.Add(n); }
        if (!Directory.Exists(path)) { foreach (var (_, n) in Using(new[] { path })) Add(n); return names; }
        foreach (int pid in RunningPrograms.PidsOnFolder(path))
            try { using var p = System.Diagnostics.Process.GetProcessById(pid); Add(p.ProcessName); } catch { }
        return names;
    }

    /// <summary>The programs that have one of these files open (one question to Windows for all of them).</summary>
    internal static IEnumerable<int> PidsUsing(string[] files) => Using(files).Select(u => u.Pid);

    private static List<(int Pid, string Name)> Using(string[] files)
    {
        var res = new List<(int, string)>();
        try
        {
            if (RmStartSession(out uint session, 0, new StringBuilder(33)) != 0) return res;
            try
            {
                if (RmRegisterResources(session, (uint)files.Length, files, 0, IntPtr.Zero, 0, null) != 0) return res;
                uint needed = 0, count = 0, reasons = 0;
                int rc = RmGetList(session, out needed, ref count, null, out reasons);
                if (rc != 234 /* ERROR_MORE_DATA */ && rc != 0) return res;
                var info = new RM_PROCESS_INFO[Math.Max(needed, 1)];
                count = (uint)info.Length;
                if (RmGetList(session, out needed, ref count, info, out reasons) != 0) return res;
                for (int i = 0; i < count; i++) res.Add(((int)info[i].Process.dwProcessId, info[i].strAppName));
            }
            finally { RmEndSession(session); }
        }
        catch { }
        return res;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS { public uint dwProcessId; public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string strServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmStartSession(out uint session, int flags, StringBuilder key);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmRegisterResources(uint session, uint nFiles, string[]? files, uint nApps, IntPtr apps, uint nServices, string[]? services);
    [DllImport("rstrtmgr.dll")] private static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] RM_PROCESS_INFO[]? info, out uint reasons);
    [DllImport("rstrtmgr.dll")] private static extern int RmEndSession(uint session);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
}
