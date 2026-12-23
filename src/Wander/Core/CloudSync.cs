using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Wander.Core;

/// <summary>Where an item of a OneDrive folder stands.</summary>
public enum CloudState : byte
{
    /// <summary>Not in a synced folder (or an item OneDrive ignores).</summary>
    None,
    /// <summary>In the cloud only: opening it downloads it.</summary>
    OnlineOnly,
    /// <summary>Up to date on this device and in the cloud.</summary>
    Synced,
    /// <summary>"Always keep on this device", up to date.</summary>
    Pinned,
    /// <summary>New or changed here, not yet confirmed in the cloud.</summary>
    Pending,
}

/// <summary>
/// OneDrive status, read the way Windows itself keeps it: every synced file is a "cloud placeholder" whose reparse data says whether
/// it is in sync, and whose attributes say whether it is online-only or pinned. Read-only; OneDrive is never contacted or modified.
/// </summary>
public static class CloudSync
{
    private static string[]? _roots;

    /// <summary>The folders synced by OneDrive (personal and work or school accounts).</summary>
    public static IReadOnlyList<string> Roots => _roots ??= FindRoots();
    internal static void RootsForTest(string[]? roots) => _roots = roots;

    /// <summary>
    /// Every OneDrive account signed in on this PC (personal first, then work / school), read from
    /// HKCU\Software\Microsoft\OneDrive\Accounts (read only), with the environment variables as a fallback.
    /// Id: "onedrive" for the folder of %OneDrive% (the id older settings know), "onedrive:&lt;account&gt;" for the others.
    /// </summary>
    public static List<(string Id, string Label, string Path)> Accounts()
    {
        var found = new List<(string Key, bool Business, string Path)>();
        void Add(string key, bool business, string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            try
            {
                p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
                if (Directory.Exists(p) && !found.Any(f => string.Equals(f.Path, p, StringComparison.OrdinalIgnoreCase))) found.Add((key, business, p));
            }
            catch { }
        }
        try
        {
            using var accounts = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts", false);
            if (accounts != null)
                foreach (var name in accounts.GetSubKeyNames())
                {
                    using var k = accounts.OpenSubKey(name, false);
                    Add(name, name.StartsWith("Business", StringComparison.OrdinalIgnoreCase), k?.GetValue("UserFolder") as string);
                }
        }
        catch { }
        Add("Personal", false, Environment.GetEnvironmentVariable("OneDriveConsumer"));
        Add("Business", true, Environment.GetEnvironmentVariable("OneDriveCommercial"));
        Add("Default", false, Environment.GetEnvironmentVariable("OneDrive"));
        string main = Environment.GetEnvironmentVariable("OneDrive") ?? "";
        try { main = Path.TrimEndingDirectorySeparator(Path.GetFullPath(main)); } catch { }
        bool several = found.Count > 1;
        return found.OrderBy(f => f.Business).ThenBy(f => f.Key, StringComparer.OrdinalIgnoreCase).Select(f =>
        {
            string id = string.Equals(f.Path, main, StringComparison.OrdinalIgnoreCase) ? "onedrive" : "onedrive:" + f.Key.ToLowerInvariant();
            string folder = Path.GetFileName(f.Path);
            // the work / school folder is named "OneDrive - <organization>"; the personal one is just "OneDrive"
            string label = !several ? "OneDrive" : f.Business ? folder : Tr("OneDrive - Personal");
            return (id, label, f.Path);
        }).ToList();
    }

    private static string[] FindRoots()
    {
        var list = new List<string>();
        void Add(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            try { p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)); if (Directory.Exists(p) && !list.Contains(p, StringComparer.OrdinalIgnoreCase)) list.Add(p); } catch { }
        }
        foreach (var v in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }) Add(Environment.GetEnvironmentVariable(v));
        try
        {
            using var accounts = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts", false);
            if (accounts != null)
                foreach (var name in accounts.GetSubKeyNames())
                {
                    using var k = accounts.OpenSubKey(name, false);
                    Add(k?.GetValue("UserFolder") as string);
                }
        }
        catch { }
        return list.ToArray();
    }

    /// <summary>The OneDrive folder that contains this path (or is it), or null.</summary>
    public static string? RootOf(string path)
    {
        if (path.Length == 0 || (FolderReader.IsVirtual(path) && !Wander.Services.ZipFolder.Is(path))) return null;       // a ZIP file of OneDrive has a state too
        string? best = null;
        foreach (var r in Roots)
            if (string.Equals(Path.TrimEndingDirectorySeparator(path), r, StringComparison.OrdinalIgnoreCase) || PathUtil.IsSubPath(r, path))
                if (best == null || r.Length > best.Length) best = r;
        return best;
    }

    // ---------------------------------------------------------------------------------------------

    private const uint Hidden = 0x2, System_ = 0x4, Directory_ = 0x10;
    private const uint RecallOnOpen = 0x40000, Pinned = 0x80000, RecallOnDataAccess = 0x400000;

    /// <summary>
    /// True for a file whose content is not on this PC: reading it would download it. Whatever Wander reads without being asked to
    /// (previews, comparisons, searches) leaves such a file alone. Only its attributes are read here.
    /// </summary>
    public static bool IsOnlineOnly(string path)
    {
        uint a = GetFileAttributesW(PathUtil.ToLong(path));
        return a != 0xFFFFFFFF && (a & Directory_) == 0 && (a & (RecallOnDataAccess | RecallOnOpen | 0x1000 /* offline */)) != 0;
    }

    /// <summary>State of one item (a path inside a OneDrive folder).</summary>
    /// <remarks>
    /// Windows hides the reparse data of cloud placeholders from this process (it does not declare itself "placeholder aware",
    /// on purpose: folder sizes and deletions must not treat OneDrive folders as links), so the sync state is read with
    /// CfGetPlaceholderInfo on a handle opened for attributes only. Nothing is downloaded, nothing is written.
    /// </remarks>
    public static CloudState Read(string path)
    {
        string p = PathUtil.ToLong(path);
        uint attrs = GetFileAttributesW(p);
        if (attrs == 0xFFFFFFFF) return CloudState.None;
        var h = CreateFileW(p, 0x80 /* FILE_READ_ATTRIBUTES */, 7, IntPtr.Zero, 3, 0x02000000 | 0x00200000, IntPtr.Zero);
        if (h == new IntPtr(-1)) return CloudState.None;
        try
        {
            var buf = new byte[1024];
            bool placeholder = CfGetPlaceholderInfo(h, 0 /* basic */, buf, (uint)buf.Length, out _) == 0;
            return Classify(attrs, placeholder, placeholder && BitConverter.ToInt32(buf, 4) == 1, placeholder ? BitConverter.ToInt32(buf, 0) : 0, Path.GetFileName(path));
        }
        finally { CloseHandle(h); }
    }

    /// <summary>pin: 0 unspecified, 1 always keep on this device, 2 free up space, 3 excluded (Personal Vault).</summary>
    public static CloudState Classify(uint attrs, bool placeholder, bool inSync, int pin, string name)
    {
        bool dir = (attrs & Directory_) != 0;
        if (name.StartsWith("~$", StringComparison.Ordinal) || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return CloudState.None;
        if (!placeholder)
            return (attrs & (Hidden | System_)) != 0 ? CloudState.None : CloudState.Pending;   // plain item in a synced folder: not uploaded yet
        if (pin == 3) return CloudState.None;
        if (!inSync) return CloudState.Pending;
        if (!dir && (attrs & (RecallOnDataAccess | RecallOnOpen)) != 0) return CloudState.OnlineOnly;
        if (pin == 1 || (attrs & Pinned) != 0) return CloudState.Pinned;
        return CloudState.Synced;
    }

    /// <summary>
    /// Reads the state of every item, off the UI thread, and reports them in batches. Returns the number of items still pending.
    /// </summary>
    public static int Scan(IReadOnlyList<FileItem> items, CancellationToken ct, Action<List<(FileItem Item, CloudState State)>> report)
    {
        var batch = new List<(FileItem, CloudState)>(200);
        int pending = 0;
        foreach (var it in items)
        {
            if (ct.IsCancellationRequested) return pending;
            if (it.IsDrive) continue;
            var s = Read(it.FullPath);
            if (s == CloudState.Pending) pending++;
            batch.Add((it, s));
            if (batch.Count >= 200) { report(batch); batch = new List<(FileItem, CloudState)>(200); }
        }
        if (batch.Count > 0) report(batch);
        return pending;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GetFileAttributesW(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("cldapi.dll")] private static extern int CfGetPlaceholderInfo(IntPtr h, int infoClass, byte[] buffer, uint length, out uint returned);
}
