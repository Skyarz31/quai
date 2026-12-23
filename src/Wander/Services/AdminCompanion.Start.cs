using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace Wander.Services;

/// <summary>
/// How the administrator companion starts. A program started by Windows for a user receives the variables of that user, and any program of the
/// user can change those (HKCU\Environment). Several of them make .NET load a program of one's choice: DOTNET_ROOT, CORECLR_PROFILER_PATH,
/// DOTNET_DiagnosticPorts… They are read before Wander's first line, so Wander cannot protect itself from the inside. Therefore:
///   1. the task runs as Windows itself (SYSTEM), whose variables only an administrator can change. This step opens no window, listens to nobody,
///      reads one file of Program Files, starts step 2 and ends;
///   2. it starts the companion in the user's session, with the user's own administrator rights and with a list of variables written here,
///      none of which comes from the user.
/// </summary>
public static partial class AdminCompanion
{
    public const string StartFlag = "--start-companion";

    /// <summary>Two lines: the user (SID) and the Wander that will ask. In Program Files: only an administrator can change it.</summary>
    private static string ForWhom => Path.Combine(Folder, "companion.txt");

    /// <summary>Where the version that carries .NET unpacks its libraries: by default it is a folder any program of the user can write to.</summary>
    private static string Libraries => Path.Combine(Folder, "libraries");

    internal static string TaskXml(string user)
    {
        static string Esc(string s) => System.Security.SecurityElement.Escape(s) ?? s;
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        return $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo><Description>Wander: protected file operations and Open / Save windows of administrator programs. Turn it off in Wander's settings.</Description></RegistrationInfo>
  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{Esc(user)}</UserId></LogonTrigger></Triggers>
  <Principals><Principal id="Author"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT5M</ExecutionTimeLimit>
    <Priority>5</Priority>
  </Settings>
  <Actions Context="Author"><Exec><Command>{Esc(cmd)}</Command><Arguments>{Esc($"/d /c set \"DOTNET_BUNDLE_EXTRACT_BASE_DIR={Libraries}\"&\"{Exe}\" {StartFlag}")}</Arguments></Exec></Actions>
</Task>
""";
    }

    /// <summary>Entry point of step 1: <c>Wander.exe --start-companion</c>, run by the task as SYSTEM.</summary>
    internal static int StartForUser()
    {
        try
        {
            using (var me = WindowsIdentity.GetCurrent()) if (!me.IsSystem) return 1;
            var lines = File.ReadAllLines(ForWhom);
            if (lines.Length < 2 || !File.Exists(lines[1])) return 1;
            foreach (var p in new[] { "SeTcbPrivilege", "SeAssignPrimaryTokenPrivilege", "SeIncreaseQuotaPrivilege" }) Enable(p);
            for (int i = 0; i < 60; i++)       // the session may still be opening
            {
                IntPtr token = AdminTokenOf(lines[0]);
                if (token != IntPtr.Zero)
                {
                    try { return StartWith(token, Exe, $"{Flag} \"{lines[1]}\"", CleanVariables(token)) != 0 ? 0 : 1; }
                    finally { CloseHandle(token); }
                }
                Thread.Sleep(1000);
            }
            return 1;
        }
        catch { return 1; }
    }

    /// <summary>The administrator half of a user who has a session open; zero when there is none.</summary>
    private static IntPtr AdminTokenOf(string sid)
    {
        if (!WTSEnumerateSessionsW(IntPtr.Zero, 0, 1, out IntPtr list, out int count)) return IntPtr.Zero;
        try
        {
            int size = Marshal.SizeOf<SessionInfo>();
            for (int i = 0; i < count; i++)
            {
                var s = Marshal.PtrToStructure<SessionInfo>(list + i * size);
                if (!WTSQueryUserToken(s.Id, out IntPtr user)) continue;
                IntPtr linked = IntPtr.Zero;
                try
                {
                    using (var id = new WindowsIdentity(user)) if (id.User?.Value != sid) continue;
                    IntPtr from = user;
                    if (GetTokenInformation(user, 18 /* TokenElevationType */, out int type, 4, out _) && type == 3 /* limited half */)
                    {
                        if (!GetTokenHandle(user, 19 /* TokenLinkedToken */, out linked, IntPtr.Size, out _)) continue;
                        from = linked;
                    }
                    if (DuplicateTokenEx(from, 0x02000000 /* MAXIMUM_ALLOWED */, IntPtr.Zero, 2 /* SecurityImpersonation */, 1 /* primary */, out IntPtr copy)) return copy;
                }
                finally { CloseHandle(user); if (linked != IntPtr.Zero) CloseHandle(linked); }
            }
            return IntPtr.Zero;
        }
        finally { WTSFreeMemory(list); }
    }

    /// <summary>
    /// The variables of the companion. Written one by one, from Windows and never from the user's own list: a list of names to remove would
    /// always miss one.
    /// </summary>
    internal static SortedDictionary<string, string> CleanVariables(IntPtr token)
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows), system = Environment.SystemDirectory, drive = Path.GetPathRoot(windows)!.TrimEnd('\\');
        var v = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["SystemRoot"] = windows, ["windir"] = windows, ["SystemDrive"] = drive,
            ["ComSpec"] = Path.Combine(system, "cmd.exe"),
            ["PATH"] = system + ";" + windows,
            ["PATHEXT"] = ".COM;.EXE;.BAT;.CMD",
            ["ProgramData"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            ["ProgramFiles"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            ["ProgramFiles(x86)"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            ["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = Libraries,
            ["DOTNET_EnableDiagnostics"] = "0",
        };
        void Known(string name, string id) { if (KnownFolder(id, token) is { } f) v[name] = f; }
        Known("USERPROFILE", "5E6C858F-0E22-4760-9AFE-EA3317B67173");
        Known("APPDATA", "3EB685DB-65F9-4CF6-A03A-E3EF65729F3D");
        Known("LOCALAPPDATA", "F1B32785-6FBA-4FCF-9D55-7B8E7F157091");
        Known("PUBLIC", "DFDF76A2-C82A-4D63-906A-5644AC457385");
        if (v.TryGetValue("LOCALAPPDATA", out var local)) v["TEMP"] = v["TMP"] = Path.Combine(local, "Temp");
        try
        {
            using var id = new WindowsIdentity(token);
            var name = id.Name.Split('\\', 2);
            if (name.Length == 2) { v["USERDOMAIN"] = name[0]; v["USERNAME"] = name[1]; }
        }
        catch { }
        return v;
    }

    private static string? KnownFolder(string id, IntPtr token)
    {
        IntPtr p = IntPtr.Zero;
        try { return SHGetKnownFolderPath(new Guid(id), 0x4000 /* DONT_VERIFY */, token, out p) == 0 ? Marshal.PtrToStringUni(p) : null; }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    /// <summary>Starts a program with a user's rights and exactly these variables. Its process id, or 0.</summary>
    internal static uint StartWith(IntPtr token, string exe, string args, SortedDictionary<string, string> variables)
    {
        var block = new StringBuilder();
        foreach (var (k, x) in variables) block.Append(k).Append('=').Append(x).Append('\0');
        block.Append('\0');
        IntPtr env = Marshal.StringToHGlobalUni(block.ToString());
        try
        {
            var si = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>(), lpDesktop = @"winsta0\default" };
            var line = new StringBuilder($"\"{exe}\" {args}");
            if (!CreateProcessAsUserW(token, exe, line, IntPtr.Zero, IntPtr.Zero, false, 0x400 /* UNICODE_ENVIRONMENT */ | 0x08000000 /* NO_WINDOW */, env, Environment.SystemDirectory, ref si, out var pi)) return 0;
            CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
            return pi.dwProcessId;
        }
        finally { Marshal.FreeHGlobal(env); }
    }

    private static void Enable(string privilege)
    {
        if (!OpenProcessToken(new IntPtr(-1), 0x28 /* ADJUST | QUERY */, out IntPtr t)) return;
        try
        {
            var p = new Privilege { Count = 1, Attributes = 2 };
            if (LookupPrivilegeValueW(null, privilege, out p.Luid)) AdjustTokenPrivileges(t, false, ref p, 0, IntPtr.Zero, IntPtr.Zero);
        }
        finally { CloseHandle(t); }
    }

    /// <summary>Ends the task and the companion itself: only the program of Program Files\Wander, never another Wander.</summary>
    private static void StopCompanion()
    {
        Schtasks("/End", "/TN", TaskName);
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)))
        {
            using (p)
            {
                if (p.Id == Environment.ProcessId || !SamePath(PathOf((uint)p.Id), Exe)) continue;
                try { p.Kill(); p.WaitForExit(5000); } catch { }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct SessionInfo { public uint Id; public IntPtr Name; public int State; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct Privilege { public int Count; public long Luid; public int Attributes; }
    [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo { public IntPtr hProcess, hThread; public uint dwProcessId, dwThreadId; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb; public string? lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [DllImport("wtsapi32.dll", SetLastError = true)] private static extern bool WTSEnumerateSessionsW(IntPtr server, int reserved, int version, out IntPtr list, out int count);
    [DllImport("wtsapi32.dll", SetLastError = true)] private static extern bool WTSQueryUserToken(uint session, out IntPtr token);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(IntPtr p);
    [DllImport("advapi32.dll", EntryPoint = "GetTokenInformation", SetLastError = true)] private static extern bool GetTokenHandle(IntPtr token, int cls, out IntPtr linked, int len, out int ret);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int level, int type, out IntPtr copy);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcessAsUserW(IntPtr token, string app, StringBuilder line, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref StartupInfo si, out ProcessInfo pi);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern bool LookupPrivilegeValueW(string? system, string name, out long luid);
    [DllImport("advapi32.dll")] private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref Privilege state, int len, IntPtr old, IntPtr ret);
    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}
