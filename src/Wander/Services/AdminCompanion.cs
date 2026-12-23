using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Wander.Core;

namespace Wander.Services;

/// <summary>What Wander asks its administrator companion to do. Paths only: never a program, a command or a setting.</summary>
public sealed class AdminRequest
{
    public int Version { get; set; } = AdminCompanion.Protocol;
    public string Kind { get; set; } = "";              // recycle | delete | copy | move | rename | folder | file
    public List<string> Paths { get; set; } = new();
    public string Dest { get; set; } = "";              // copy, move: the folder; folder, file: where to create
    public string Name { get; set; } = "";              // rename, folder, file
    public bool Replace { get; set; }                   // copy, move: the user agreed to replace files of the same name
}

public sealed class AdminAnswer
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
}

[JsonSerializable(typeof(AdminRequest))]
[JsonSerializable(typeof(AdminAnswer))]
internal partial class AdminJson : JsonSerializerContext { }

/// <summary>
/// The administrator companion: a second Wander that Windows starts with administrator rights when the session opens, so that Wander itself
/// stays a normal program. It does two things only:
///   1. the file operations Windows refuses to a normal program (delete, move, copy, rename, create in Program Files, for example),
///      asked by Wander, each shown in a yellow message the companion displays itself;
///   2. Wander's Open and Save windows for programs that run as administrator.
/// Set up once, from Wander's own explanation window, with one Windows authorization (UAC). It creates exactly two things:
///   - %ProgramFiles%\Wander\Wander.exe, a copy a normal program cannot replace;
///   - the scheduled task "Wander administrator companion" (this user, at logon, highest rights).
/// Turning it off removes both. What it refuses, always: the Windows folder, drive roots, profile folders, common startup folder and its own
/// folder, checked on the real location (links are resolved, and the folders are held so that nobody swaps them meanwhile). Who it listens to:
/// the same user, from the exact Wander.exe that set it up, and only after a click in the companion's OWN window: Windows does not let a normal
/// program click or type in the window of an administrator one. The agreement holds for that running Wander and for ten minutes.
/// Honest limit: like every tool that avoids the repeated prompt, a malicious program already running under the user's account could try to act
/// through Wander during these minutes. That is why it is off until the user turns it on, and why every action is shown.
/// </summary>
public static class AdminCompanion
{
    public const string Flag = "--admin-companion", InstallFlag = "--install-companion", RemoveFlag = "--remove-companion";
    public const string TaskName = "Wander administrator companion";
    public const int Protocol = 1;
    private const int MaxMessage = 4 << 20;

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Wander");
    public static string Exe => Path.Combine(Folder, "Wander.exe");
    private static string PipeName => "Wander.Admin." + (WindowsIdentity.GetCurrent().User?.Value ?? "") + TestSuffix;

    /// <summary>Tests: another channel, a companion that is not elevated, and no check of where the programs are.</summary>
    internal static string TestSuffix = "";

    // ------------------------------------------------------------------------------------------------ set up (one UAC prompt)

    public static bool IsInstalled => File.Exists(Exe);

    /// <summary>The version of the copy in Program Files; null when there is none.</summary>
    public static Version? InstalledVersion => IsInstalled ? VersionOf(Exe) : null;

    /// <summary>The copy is older than this Wander: it does not follow the updates by itself, because replacing it takes the Windows prompt.</summary>
    public static bool Outdated => InstalledVersion is { } v && typeof(AdminCompanion).Assembly.GetName().Version is { } mine && v < new Version(mine.Major, mine.Minor, mine.Build);

    private static Version? VersionOf(string exe)
    {
        try { var i = FileVersionInfo.GetVersionInfo(exe); return new Version(i.FileMajorPart, i.FileMinorPart, i.FileBuildPart); }
        catch { return null; }
    }

    /// <summary>False when the account is not an administrator of this PC: the companion would have no more rights than Wander.</summary>
    public static bool AccountCanElevate()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return Elevation.SelfElevated || GetTokenInformation(id.Token, 18 /* TokenElevationType */, out int type, 4, out _) && type == 3 /* limited half of an administrator */;
        }
        catch { return false; }
    }

    /// <summary>Shows the Windows prompt and sets the companion up. False when declined or failed.</summary>
    public static Task<bool> InstallAsync() => Task.Run(() =>
        RunElevated($"{InstallFlag} \"{WindowsIdentity.GetCurrent().Name}\" \"{Environment.ProcessPath}\"") == 0 && IsInstalled && !Outdated);

    /// <summary>Shows the Windows prompt and removes the task and the copy.</summary>
    public static Task<bool> RemoveAsync() => Task.Run(() => !IsInstalled || RunElevated(RemoveFlag) == 0);

    private static int RunElevated(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            if (p == null) return -1;
            p.WaitForExit();
            return p.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception) { return -1; }
    }

    /// <summary>Entry point of the elevated set-up: <c>Wander.exe --install-companion "PC\user" "path of the Wander that will ask"</c>.</summary>
    internal static int InstallElevated(string user, string client)
    {
        try
        {
            if (!Elevation.SelfElevated || !File.Exists(client)) return 1;
            StopTask();
            Directory.CreateDirectory(Folder);
            if ((File.GetAttributes(Folder) & FileAttributes.ReparsePoint) != 0) return 1;
            Retry(() => CopyRunningProgram(Exe));
            // the task file stays in Program Files: in a temporary folder another program could change it before Windows reads it
            string xml = Path.Combine(Folder, "task.xml");
            File.WriteAllText(xml, TaskXml(user, client), Encoding.Unicode);
            int r = Schtasks("/Create", "/TN", TaskName, "/XML", xml, "/F");
            File.Delete(xml);
            if (r != 0) { RemoveElevated(); return 1; }
            Schtasks("/Run", "/TN", TaskName);
            return 0;
        }
        catch { return 1; }
    }

    internal static int RemoveElevated()
    {
        try
        {
            if (!Elevation.SelfElevated) return 1;
            StopTask();
            Schtasks("/Delete", "/TN", TaskName, "/F");
            if (File.Exists(Exe)) Retry(() => File.Delete(Exe));
            if (Directory.Exists(Folder) && !Directory.EnumerateFileSystemEntries(Folder).Any()) Directory.Delete(Folder);
            return 0;
        }
        catch { return 1; }
    }

    /// <summary>
    /// Copies the program Windows showed in its prompt: the file this process really runs from, found through its memory. Its path is not enough:
    /// another program may have renamed it after the prompt and put its own in its place.
    /// </summary>
    internal static void CopyRunningProgram(string target)
    {
        string image = ImageOfThisProcess();
        using var src = new FileStream(image, FileMode.Open, FileAccess.Read, FileShare.Read);     // from here on it cannot be renamed or changed
        if (ImageOfThisProcess() != image) throw new IOException();
        using var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
        src.CopyTo(dst);
        dst.Flush(true);
    }

    private static string ImageOfThisProcess()
    {
        var sb = new StringBuilder(32768);
        uint n = K32GetMappedFileNameW(new IntPtr(-1), GetModuleHandleW(null), sb, (uint)sb.Capacity);
        if (n == 0) throw new IOException();
        return @"\\?\GLOBALROOT" + sb;
    }

    private static void StopTask() => Schtasks("/End", "/TN", TaskName);

    private static void Retry(Action a)
    {
        for (int i = 0; ; i++)
        {
            try { a(); return; }
            catch (Exception) when (i < 20) { Thread.Sleep(250); }   // the companion is still closing
        }
    }

    private static int Schtasks(params string[] args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        _ = p.StandardOutput.ReadToEndAsync(); _ = p.StandardError.ReadToEndAsync();
        return p.WaitForExit(30000) ? p.ExitCode : -1;
    }

    internal static string TaskXml(string user, string client)
    {
        static string Esc(string s) => System.Security.SecurityElement.Escape(s) ?? s;
        return $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo><Description>Wander: protected file operations and Open / Save windows of administrator programs. Turn it off in Wander's settings.</Description></RegistrationInfo>
  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{Esc(user)}</UserId></LogonTrigger></Triggers>
  <Principals><Principal id="Author"><UserId>{Esc(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>5</Priority>
  </Settings>
  <Actions Context="Author"><Exec><Command>{Esc(Exe)}</Command><Arguments>{Flag} "{Esc(client)}"</Arguments></Exec></Actions>
</Task>
""";
    }

    // ------------------------------------------------------------------------------------------------ Wander's side

    /// <summary>Asks the companion. Null when it is not there or does not answer: the caller then uses the Windows prompt.</summary>
    public static async Task<AdminAnswer?> AskAsync(AdminRequest request)
    {
        if (TestSuffix.Length == 0 && !IsInstalled) return null;
        try
        {
            await using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(1500);
            // only the copy in Program Files is believed: another program may have opened a channel of the same name
            if (TestSuffix.Length == 0 && (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint server) || !SamePath(PathOf(server), Exe))) return null;
            AllowSetForegroundWindow(-1);
            await WriteAsync(pipe, JsonSerializer.SerializeToUtf8Bytes(request, AdminJson.Default.AdminRequest));
            return JsonSerializer.Deserialize(await ReadAsync(pipe), AdminJson.Default.AdminAnswer);
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------------------------------------ the companion's side

    /// <summary>Raised on a worker thread around each action: the request, then its answer (null before it runs), and the asking window.</summary>
    internal static event Action<AdminRequest, AdminAnswer?, uint>? Acting;

    /// <summary>Asks the user, in the companion's own window. Without it an elevated companion does nothing.</summary>
    internal static Func<AdminRequest, uint, bool>? Confirm;
    internal const int AgreedMinutes = 10;
    private static (uint Pid, long Started, long Until) _agreed;

    /// <summary>The user agrees once per running Wander, for ten minutes.</summary>
    internal static bool Agreed(AdminRequest request, uint pid)
    {
        if (Confirm == null) return TestSuffix.Length > 0;
        long started = StartOf(pid);
        if (started == 0) return false;
        if (_agreed.Pid == pid && _agreed.Started == started && Environment.TickCount64 < _agreed.Until) return true;
        _agreed = default;
        if (!Confirm(request, pid)) return false;
        _agreed = (pid, started, Environment.TickCount64 + AgreedMinutes * 60_000L);
        return true;
    }

    private static long StartOf(uint pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return 0;
        try { return GetProcessTimes(h, out long start, out _, out _, out _) ? start : 0; }
        finally { CloseHandle(h); }
    }

    internal static void Serve(string client, CancellationToken ct)
    {
        new Thread(() =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var rules = new PipeSecurity();
                    rules.SetAccessRuleProtection(true, false);
                    rules.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
                    using var pipe = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, rules);
                    pipe.WaitForConnectionAsync(ct).GetAwaiter().GetResult();
                    if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint pid)) continue;
                    if (TestSuffix.Length == 0 && !SamePath(PathOf(pid), client)) continue;
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    limit.CancelAfter(5000);
                    var request = JsonSerializer.Deserialize(ReadAsync(pipe, limit.Token).GetAwaiter().GetResult(), AdminJson.Default.AdminRequest);
                    if (request == null) continue;
                    AdminAnswer answer;
                    using var held = new HeldFolders();
                    if ((Refusal(request) ?? held.Hold(request) ?? Refusal(request)) is { } no) answer = new AdminAnswer { Error = no };
                    else if (!Agreed(request, pid))
                    {
                        // the user has just said no: nothing more to show
                        WriteAsync(pipe, JsonSerializer.SerializeToUtf8Bytes(new AdminAnswer { Error = Tr("Refused: nothing was changed.") }, AdminJson.Default.AdminAnswer)).GetAwaiter().GetResult();
                        pipe.WaitForPipeDrain();
                        continue;
                    }
                    else
                    {
                        Acting?.Invoke(request, null, pid);
                        answer = Do(request);
                    }
                    Acting?.Invoke(request, answer, pid);
                    WriteAsync(pipe, JsonSerializer.SerializeToUtf8Bytes(answer, AdminJson.Default.AdminAnswer)).GetAwaiter().GetResult();
                    pipe.WaitForPipeDrain();
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch { Thread.Sleep(100); }
            }
        }) { IsBackground = true, Name = "admin-companion" }.Start();
    }

    /// <summary>Why a request is refused, or null. Checked on the real location of each path, links resolved.</summary>
    internal static string? Refusal(AdminRequest r)
    {
        string no = Tr("Wander refused: this is a protected system location.");
        if (r.Version != Protocol) return Tr("The administrator companion is from another version of Wander. Turn it off and on in the settings.");
        bool sources = r.Kind is "recycle" or "delete" or "copy" or "move" or "rename", dest = r.Kind is "copy" or "move" or "folder" or "file";
        if (!sources && !dest || sources && r.Paths.Count == 0 || r.Kind == "rename" && r.Paths.Count != 1) return no;
        if (r.Kind is "rename" or "folder" or "file" && PathUtil.ValidateName(r.Name) is { } bad) return bad;
        if (sources && r.Paths.Any(p => !Allowed(p))) return no;      // a copy too: it would hand out files only an administrator may read
        if (dest && !Allowed(Path.Combine(r.Dest, "x"))) return no;   // creating INSIDE Program Files is allowed, touching the folder itself is not
        return null;
    }

    /// <summary>
    /// Keeps the folders of a request where they are until it is done, and makes the request name their real place: otherwise a program could
    /// put a link in the way between the check and the action.
    /// </summary>
    internal sealed class HeldFolders : IDisposable
    {
        private readonly Dictionary<string, (SafeFileHandle Handle, string Real)> _held = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Null when all is held, otherwise the refusal.</summary>
        public string? Hold(AdminRequest r)
        {
            for (int i = 0; i < r.Paths.Count; i++)
            {
                string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(r.Paths[i]));
                if (Path.GetDirectoryName(full) is not { } parent || Real(parent) is not { } real) return Tr("“{0}” no longer exists.", Path.GetFileName(full));
                r.Paths[i] = Path.Combine(real, Path.GetFileName(full));
            }
            if (r.Dest.Length > 0)
            {
                if (Real(Path.GetFullPath(r.Dest)) is not { } real) return Tr("“{0}” no longer exists.", Path.GetFileName(r.Dest));
                r.Dest = real;
            }
            return null;
        }

        private string? Real(string folder)
        {
            if (_held.TryGetValue(folder, out var h)) return h.Real;
            // opened without sharing "delete": while it is open, neither this folder nor those above can be renamed or removed
            var handle = CreateFileW(PathUtil.ToLong(folder), 0x1 /* LIST_DIRECTORY */, 0x3 /* READ | WRITE */, IntPtr.Zero, 3, 0x02000000 /* BACKUP_SEMANTICS */, IntPtr.Zero);
            if (handle.IsInvalid || RealPath(handle) is not { } real) { handle.Dispose(); return null; }
            _held[folder] = (handle, real);
            return real;
        }

        public void Dispose() { foreach (var h in _held.Values) h.Handle.Dispose(); _held.Clear(); }
    }

    private static bool Allowed(string path)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || PathUtil.IsOdd(path)) return false;   // local drives only, and names that mean what they say
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (full.IndexOf(':', 2) >= 0) return false;                                                             // no alternate streams
            string? parent = Path.GetDirectoryName(full);
            if (parent == null) return false;
            string? real = RealFolder(parent);
            if (real == null) return false;
            foreach (var p in new[] { full, Path.Combine(real, Path.GetFileName(full)) })
            {
                if (AdminOps.IsProtected(p) || Inside(Folder, p) || Inside(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), p)) return false;
            }
            return true;
        }
        catch { return false; }
    }

    private static bool Inside(string folder, string p) => folder.Length > 0 && (p.Equals(folder, StringComparison.OrdinalIgnoreCase) || PathUtil.IsSubPath(folder, p));

    /// <summary>Where a folder really is, every link and junction of the way resolved.</summary>
    internal static string? RealFolder(string folder)
    {
        using var h = CreateFileW(PathUtil.ToLong(folder), 0, 7, IntPtr.Zero, 3, 0x02000000 /* BACKUP_SEMANTICS */, IntPtr.Zero);
        return h.IsInvalid ? null : RealPath(h);
    }

    private static string? RealPath(SafeFileHandle h)
    {
        var sb = new StringBuilder(32768);
        uint n = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, 0);
        if (n == 0 || n >= sb.Capacity) return null;
        string s = sb.ToString();
        return s.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? null : s.StartsWith(@"\\?\", StringComparison.Ordinal) ? s.Substring(4) : s;
    }

    internal static AdminAnswer Do(AdminRequest r)
    {
        try
        {
            if (r.Kind == "rename") return Result(FileOperations.Rename(r.Paths[0], r.Name));
            if (r.Kind == "folder")
            {
                string d = Path.Combine(r.Dest, r.Name);
                if (PathUtil.Exists(d)) return Result(Tr("An item named “{0}” already exists here.", r.Name));
                Directory.CreateDirectory(d);
                return Result(null);
            }
            if (r.Kind == "file") { using (File.Open(Path.Combine(r.Dest, r.Name), FileMode.CreateNew)) { } return Result(null); }
            var job = new OperationJob(r.Kind switch { "recycle" => OpKind.Recycle, "delete" => OpKind.Delete, "copy" => OpKind.Copy, _ => OpKind.Move }, r.Paths, r.Dest)
            {
                NoLinks = true,
                // without an agreement from the user, a file that already exists is never replaced
                ResolveConflict = c => Task.FromResult(new ConflictAnswer(r.Replace ? ConflictChoice.Replace : ConflictChoice.KeepBoth, true)),
            };
            FileOperations.Run(job);
            if (job.State == JobState.Done) return Result(null);
            return Result(job.Errors.FirstOrDefault() ?? (job.RecycleFailures.Count > 0 ? FileProblem.Diagnose(job.RecycleFailures[0], null).Reason : Tr("Windows refused the operation")));
        }
        catch (Exception ex) { return Result(ex.Message); }
        static AdminAnswer Result(string? error) => new() { Ok = error == null, Error = error };
    }

    // ------------------------------------------------------------------------------------------------ channel

    private static async Task WriteAsync(Stream s, byte[] data)
    {
        await s.WriteAsync(BitConverter.GetBytes(data.Length));
        await s.WriteAsync(data);
        await s.FlushAsync();
    }

    private static async Task<byte[]> ReadAsync(Stream s, CancellationToken ct = default)
    {
        var head = new byte[4];
        await s.ReadExactlyAsync(head, ct);
        int n = BitConverter.ToInt32(head);
        if (n is <= 0 or > MaxMessage) throw new InvalidDataException();
        var data = new byte[n];
        await s.ReadExactlyAsync(data, ct);
        return data;
    }

    private static bool SamePath(string? a, string b) => a != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string? PathOf(uint pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return null;
        try { var sb = new StringBuilder(32768); uint n = (uint)sb.Capacity; return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : null; }
        finally { CloseHandle(h); }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetNamedPipeServerProcessId(SafePipeHandle h, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetNamedPipeClientProcessId(SafePipeHandle h, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder path, uint size, uint flags);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int ret);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint K32GetMappedFileNameW(IntPtr process, IntPtr address, StringBuilder name, uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int pid);
}

/// <summary>Whether a process runs with administrator rights.</summary>
public static class Elevation
{
    public static bool SelfElevated => IsElevated((uint)Environment.ProcessId);

    public static bool IsElevated(uint pid)
    {
        IntPtr proc = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (proc == IntPtr.Zero) return true;   // cannot even look at it: a protected or elevated process
        try
        {
            if (!OpenProcessToken(proc, 0x8 /* TOKEN_QUERY */, out var tok)) return true;
            try { return GetTokenInformation(tok, 20 /* TokenElevation */, out int e, 4, out _) && e != 0; }
            finally { CloseHandle(tok); }
        }
        finally { CloseHandle(proc); }
    }

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(IntPtr proc, uint access, out IntPtr token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int ret);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
}
