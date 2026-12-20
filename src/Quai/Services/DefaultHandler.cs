using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Quai.Services;

/// <summary>
/// Makes Quai the program that opens folders (double-click in an application, "Open" on a folder, ShellExecute), in a reversible way.
/// Everything is written under HKCU (no administrator rights):
///   HKCU\Software\Classes\Directory\shell\Quai\command   = "Quai.exe" "%1"
///   HKCU\Software\Classes\Drive\shell\Quai\command       = "Quai.exe" "%1"
///   HKCU\Software\Classes\Directory\shell  (default)  = Quai          <- the previous value is backed up
///   HKCU\Software\Quai\DefaultHandlerBackup              <- backup, removed on disable
///   HKCU\Software\Classes\CLSID\{OneDrive root}\shell\Quai\command = "Quai.exe" "<that OneDrive folder>"
///     for each OneDrive account root of the navigation pane (OneDrive opens them by that id, not by their folder path,
///     e.g. from its icon in the notification area); the "shell" key is ours only if we created it, and is removed on disable.
/// Quai never touches explorer.exe or the Windows shell (taskbar, desktop, Win+E: unchanged).
/// </summary>
public sealed class DefaultHandler
{
    public const string Verb = "Quai";
    private readonly string _classes, _backup;
    private static readonly string[] Targets = { "Directory", "Drive" };

    public DefaultHandler(string classesSubKey = @"Software\Classes", string backupSubKey = @"Software\Quai\DefaultHandlerBackup")
    {
        _classes = classesSubKey; _backup = backupSubKey;
    }

    public static string CommandFor(string exe) => "\"" + exe + "\" \"%1\"";

    /// <summary>
    /// The OneDrive roots of the navigation pane (HKCU\…\Explorer\Desktop\NameSpace, read only): their CLSID and the folder they show.
    /// Only for the real registry (the unit tests use a sandbox key and get none).
    /// </summary>
    public List<(string Clsid, string Path)> OneDriveRoots()
    {
        var list = new List<(string, string)>();
        if (_classes != @"Software\Classes") return list;
        try
        {
            using var ns = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Desktop\NameSpace");
            if (ns == null) return list;
            foreach (var id in ns.GetSubKeyNames())
            {
                using var cls = Registry.CurrentUser.OpenSubKey($@"{_classes}\CLSID\{id}");
                using var icon = cls?.OpenSubKey("DefaultIcon");
                if (icon?.GetValue(null) is not string ic || !ic.Contains("OneDrive", StringComparison.OrdinalIgnoreCase)) continue;
                using var bag = cls!.OpenSubKey(@"Instance\InitPropertyBag");
                string? path = bag?.GetValue("TargetFolderPath") as string;
                if (path == null && bag?.GetValue("TargetKnownFolder") is string kf && Guid.TryParse(kf, out var g)) path = KnownFolder(g);
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) list.Add((id, path));
            }
        }
        catch { }
        return list;
    }

    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    private static string? KnownFolder(Guid id)
    {
        if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var p) != 0) return null;
        try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
    }

    private static string RootCommand(string exe, string path) => "\"" + exe + "\" \"" + path + "\"";

    /// <summary>True when an OneDrive root of the navigation pane is not (or no longer) sent to this exe: OneDrive may rewrite its keys.</summary>
    public bool OneDriveRootsNeedRepair(string exe)
    {
        foreach (var (id, path) in OneDriveRoots())
        {
            try
            {
                using var cmd = Registry.CurrentUser.OpenSubKey($@"{_classes}\CLSID\{id}\shell\{Verb}\command");
                using var shell = Registry.CurrentUser.OpenSubKey($@"{_classes}\CLSID\{id}\shell");
                if (cmd?.GetValue(null) as string != RootCommand(exe, path) || shell?.GetValue(null) as string != Verb) return true;
            }
            catch { return true; }
        }
        return false;
    }

    public bool IsEnabled()
    {
        try
        {
            foreach (var t in Targets)
            {
                using var shell = Registry.CurrentUser.OpenSubKey($@"{_classes}\{t}\shell");
                if (shell?.GetValue(null) as string != Verb) return false;
                using var cmd = Registry.CurrentUser.OpenSubKey($@"{_classes}\{t}\shell\{Verb}\command");
                if (cmd?.GetValue(null) is not string) return false;
            }
            return true;
        }
        catch { return false; }
    }

    /// <summary>Path of the currently registered executable (to repair it if it was moved).</summary>
    public string? RegisteredCommand()
    {
        try { using var cmd = Registry.CurrentUser.OpenSubKey($@"{_classes}\Directory\shell\{Verb}\command"); return cmd?.GetValue(null) as string; }
        catch { return null; }
    }

    public bool Enable(string exe)
    {
        try
        {
            using var bk = Registry.CurrentUser.CreateSubKey(_backup);
            foreach (var t in Targets)
            {
                using var shell = Registry.CurrentUser.CreateSubKey($@"{_classes}\{t}\shell");
                // back up the original default value, once only
                if (bk.GetValue(t + ".saved") == null)
                {
                    object? prev = shell.GetValue(null);
                    bk.SetValue(t + ".saved", 1, RegistryValueKind.DWord);
                    if (prev is string ps) bk.SetValue(t + ".previous", ps, RegistryValueKind.String);
                }
                using (var cmd = Registry.CurrentUser.CreateSubKey($@"{_classes}\{t}\shell\{Verb}\command")) cmd.SetValue(null, CommandFor(exe));
                using (var verb = Registry.CurrentUser.CreateSubKey($@"{_classes}\{t}\shell\{Verb}")) verb.SetValue(null, Tr("Open with Quai"));
                shell.SetValue(null, Verb);
            }
            foreach (var (id, path) in OneDriveRoots())
            {
                string key = $@"{_classes}\CLSID\{id}\shell";
                if (bk.GetValue("clsid." + id) == null)
                {
                    using var existing = Registry.CurrentUser.OpenSubKey(key);
                    // 1 = the "shell" key is ours (remove it on disable); 2 = it existed (restore its default value)
                    bk.SetValue("clsid." + id, existing == null ? 1 : 2, RegistryValueKind.DWord);
                    if (existing?.GetValue(null) is string prev) bk.SetValue("clsid." + id + ".previous", prev, RegistryValueKind.String);
                }
                using (var cmd = Registry.CurrentUser.CreateSubKey($@"{key}\{Verb}\command")) cmd.SetValue(null, RootCommand(exe, path));
                using (var verb = Registry.CurrentUser.CreateSubKey($@"{key}\{Verb}")) verb.SetValue(null, Tr("Open with Quai"));
                using (var shell = Registry.CurrentUser.CreateSubKey(key)) shell.SetValue(null, Verb);
            }
            return true;
        }
        catch { return false; }
    }

    public bool Disable()
    {
        try
        {
            using var bk = Registry.CurrentUser.OpenSubKey(_backup);
            foreach (var t in Targets)
            {
                using (var shell = Registry.CurrentUser.OpenSubKey($@"{_classes}\{t}\shell", true))
                {
                    if (shell != null)
                    {
                        // only restore the value if it is still ours
                        if (shell.GetValue(null) as string == Verb)
                        {
                            if (bk?.GetValue(t + ".previous") is string prev) shell.SetValue(null, prev, RegistryValueKind.String);
                            else shell.DeleteValue("", false);
                        }
                        shell.DeleteSubKeyTree(Verb, false);
                    }
                }
                // if we created the whole "shell" key, it is empty: remove it
                using var d = Registry.CurrentUser.OpenSubKey($@"{_classes}\{t}", true);
                if (d != null)
                {
                    using var s = d.OpenSubKey("shell");
                    if (s != null && s.SubKeyCount == 0 && s.ValueCount == 0 && bk?.GetValue(t + ".previous") == null) d.DeleteSubKey("shell", false);
                }
            }
            if (bk != null)
                foreach (var name in bk.GetValueNames())
                {
                    if (!name.StartsWith("clsid.", StringComparison.Ordinal) || name.EndsWith(".previous", StringComparison.Ordinal)) continue;
                    string id = name.Substring(6), key = $@"{_classes}\CLSID\{id}\shell";
                    if (bk.GetValue(name) is int mode && mode == 1) { Registry.CurrentUser.DeleteSubKeyTree(key, false); continue; }
                    using var shell = Registry.CurrentUser.OpenSubKey(key, true);
                    if (shell == null) continue;
                    shell.DeleteSubKeyTree(Verb, false);
                    if (shell.GetValue(null) as string == Verb)
                    {
                        if (bk.GetValue(name + ".previous") is string prev) shell.SetValue(null, prev, RegistryValueKind.String);
                        else shell.DeleteValue("", false);
                    }
                }
            bk?.Dispose();
            Registry.CurrentUser.DeleteSubKeyTree(_backup, false);
            return true;
        }
        catch { return false; }
    }
}
