using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Wander.Services;

/// <summary>
/// Makes Wander the program that opens folders (double-click in an application, "Open" on a folder, ShellExecute), in a reversible way.
/// Everything is written under HKCU (no administrator rights):
///   HKCU\Software\Classes\Directory\shell\Wander\command   = "Wander.exe" "%1"
///   HKCU\Software\Classes\Drive\shell\Wander\command       = "Wander.exe" "%1"
///   HKCU\Software\Classes\Directory\shell  (default)  = Wander          <- the previous value is backed up
///   HKCU\Software\Classes\Directory\shell\open\command    = "Wander.exe" "%1"   (and explore, and the same for Drive)
///     Programs that ask explicitly for the "open" or "explore" action of a folder (OneDrive's "Open folder", for example) get
///     Windows' generic Folder action otherwise, which is Explorer. Only Directory and Drive (real folders and drives) are covered:
///     the Control Panel keeps Explorer. Keys we create are removed on disable, existing values restored.
///   HKCU\Software\Classes\CLSID\{52205fd8-…}\shell\opennewwindow\command = "Wander.exe"      (Win+E)
///   HKCU\Software\Classes\CLSID\{645FF040-…}\shell\open\command = "Wander.exe" shell:RecycleBinFolder   (Recycle Bin of the desktop)
///   HKCU\Software\Wander\DefaultHandlerBackup              <- backup, removed on disable
/// Wander never touches explorer.exe itself, which stays the Windows shell (taskbar, desktop).
/// </summary>
public sealed class DefaultHandler
{
    public const string Verb = "Wander";
    /// <summary>The key Windows runs for Win+E ("open a new explorer window"), overridden for the user only.</summary>
    private const string WinE = @"CLSID\{52205fd8-5dfb-447d-801a-d0b52f2e83e1}\shell\opennewwindow\command";
    /// <summary>"Open" on the Recycle Bin (double-click on the desktop). Its icon, its other actions and dropping files on it stay those of Windows.</summary>
    private const string Bin = @"CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\shell\open\command";
    private readonly string _classes, _backup, _verb;
    private static readonly string[] Targets = { "Directory", "Drive" };
    /// <summary>Explicit actions that programs ask for by name: they would otherwise go to Folder\shell\open|explore (Explorer).</summary>
    private static readonly string[] NamedVerbs = { "open", "explore" };

    public DefaultHandler(string classesSubKey = @"Software\Classes", string backupSubKey = @"Software\Wander\DefaultHandlerBackup", string verb = Verb)
    {
        _classes = classesSubKey; _backup = backupSubKey; _verb = verb;
    }

    public static string CommandFor(string exe) => "\"" + exe + "\" \"%1\"";
    internal static string BinCommandFor(string exe) => "\"" + exe + "\" shell:RecycleBinFolder";
    [DllImport("shell32.dll")] private static extern void SHChangeNotify(int ev, uint flags, IntPtr a, IntPtr b);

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

    public bool IsEnabled()
    {
        try
        {
            foreach (var t in Targets)
            {
                using var shell = Registry.CurrentUser.OpenSubKey($@"{_classes}\{t}\shell");
                if (shell?.GetValue(null) as string != _verb) return false;
                using var cmd = Registry.CurrentUser.OpenSubKey($@"{_classes}\{t}\shell\{_verb}\command");
                if (cmd?.GetValue(null) is not string) return false;
            }
            return true;
        }
        catch { return false; }
    }

    /// <summary>Path of the currently registered executable (to repair it if it was moved).</summary>
    public string? RegisteredCommand()
    {
        try { using var cmd = Registry.CurrentUser.OpenSubKey($@"{_classes}\Directory\shell\{_verb}\command"); return cmd?.GetValue(null) as string; }
        catch { return null; }
    }

    /// <summary>True when the "open" / "explore" actions are not (or no longer) sent to this exe (older versions did not set them).</summary>
    public bool NamedVerbsNeedRepair(string exe)
    {
        try
        {
            foreach (var t in Targets)
                foreach (var v in NamedVerbs)
                {
                    using var c = Registry.CurrentUser.OpenSubKey($@"{_classes}\{t}\shell\{v}\command");
                    if (c?.GetValue(null) as string != CommandFor(exe)) return true;
                }
            using var b = Registry.CurrentUser.OpenSubKey($@"{_classes}\{Bin}");
            if (b?.GetValue(null) as string != BinCommandFor(exe)) return true;
            using var e = Registry.CurrentUser.OpenSubKey($@"{_classes}\{WinE}");
            return e?.GetValue(null) as string != "\"" + exe + "\"";
        }
        catch { return true; }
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
                using (var cmd = Registry.CurrentUser.CreateSubKey($@"{_classes}\{t}\shell\{_verb}\command")) cmd.SetValue(null, CommandFor(exe));
                using (var verb = Registry.CurrentUser.CreateSubKey($@"{_classes}\{t}\shell\{_verb}")) verb.SetValue(null, Tr("Open with Wander"));
                shell.SetValue(null, _verb);
                foreach (var v in NamedVerbs)
                {
                    string key = $@"{_classes}\{t}\shell\{v}", tag = $"{t}.{v}";
                    if (bk.GetValue(tag + ".saved") == null)
                    {
                        using var existing = Registry.CurrentUser.OpenSubKey(key + @"\command");
                        using var existingVerb = Registry.CurrentUser.OpenSubKey(key);
                        // 1 = the verb key is ours (delete it on disable); 2 = it existed (restore its command)
                        bk.SetValue(tag + ".saved", existingVerb == null ? 1 : 2, RegistryValueKind.DWord);
                        if (existing?.GetValue(null) is string prevCmd) bk.SetValue(tag + ".previous", prevCmd, RegistryValueKind.String);
                    }
                    using var c = Registry.CurrentUser.CreateSubKey(key + @"\command");
                    c.SetValue(null, CommandFor(exe));
                }
            }
            SaveCommand(bk, "wine", WinE);
            SaveCommand(bk, "bin", Bin);
            using (var e = Registry.CurrentUser.CreateSubKey($@"{_classes}\{WinE}"))
            {
                e.SetValue(null, "\"" + exe + "\"");
                e.SetValue("DelegateExecute", "");   // empty: Windows runs the command above instead of its own component
            }
            using (var b = Registry.CurrentUser.CreateSubKey($@"{_classes}\{Bin}"))
            {
                bool same = b.GetValue(null) as string == BinCommandFor(exe);
                b.SetValue(null, BinCommandFor(exe));
                b.DeleteValue("DelegateExecute", false);
                if (!same) TellWindows();
            }
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Removes the "Open with Wander" verbs that 0.3.23 added to the OneDrive roots of the navigation pane
    /// (HKCU\Software\Classes\CLSID\{id}\shell): OneDrive does not use them, so they are taken back, exactly as recorded in the backup.
    /// </summary>
    public void RemoveOneDriveRootVerbs() { using var bk = Registry.CurrentUser.OpenSubKey(_backup, true); RemoveOneDriveRootVerbs(bk); }

    private void RemoveOneDriveRootVerbs(RegistryKey? bk)
    {
        if (bk == null) return;
        foreach (var name in bk.GetValueNames())
        {
            if (!name.StartsWith("clsid.", StringComparison.Ordinal) || name.EndsWith(".previous", StringComparison.Ordinal)) continue;
            string id = name.Substring(6), key = $@"{_classes}\CLSID\{id}\shell";
            try
            {
                if (bk.GetValue(name) is int mode && mode == 1) Registry.CurrentUser.DeleteSubKeyTree(key, false);
                else
                {
                    using var shell = Registry.CurrentUser.OpenSubKey(key, true);
                    if (shell != null)
                    {
                        shell.DeleteSubKeyTree(_verb, false);
                        if (shell.GetValue(null) as string == _verb)
                        {
                            if (bk.GetValue(name + ".previous") is string prev) shell.SetValue(null, prev, RegistryValueKind.String);
                            else shell.DeleteValue("", false);
                        }
                    }
                }
                try { bk.DeleteValue(name, false); bk.DeleteValue(name + ".previous", false); } catch { }
            }
            catch { }
        }
    }

    /// <summary>The desktop keeps the actions of the Recycle Bin in memory: without this the change waits for the next session.</summary>
    private void TellWindows() { if (_classes == @"Software\Classes") SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero); }

    /// <summary>Keeps what a command key held before Wander, once only (1 = it did not exist, 2 = it did).</summary>
    private void SaveCommand(RegistryKey bk, string tag, string key)
    {
        if (bk.GetValue(tag + ".saved") != null) return;
        using var had = Registry.CurrentUser.OpenSubKey($@"{_classes}\{key}");
        bk.SetValue(tag + ".saved", had == null ? 1 : 2, RegistryValueKind.DWord);
        if (had?.GetValue(null) is string c0) bk.SetValue(tag + ".previous", c0, RegistryValueKind.String);
        if (had?.GetValue("DelegateExecute") is string d0) bk.SetValue(tag + ".delegate", d0, RegistryValueKind.String);
    }

    private void RestoreCommand(RegistryKey? bk, string tag, string key)
    {
        if (bk?.GetValue(tag + ".saved") is not int mode) return;
        string path = $@"{_classes}\{key}";
        if (mode == 1)
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, false);
            // the parents we created, only while they are empty
            for (string? p = Path.GetDirectoryName(path); p != null && p.Contains('{'); p = Path.GetDirectoryName(p))
            {
                using (var k = Registry.CurrentUser.OpenSubKey(p)) if (k == null || k.SubKeyCount > 0 || k.ValueCount > 0) break;
                Registry.CurrentUser.DeleteSubKey(p, false);
            }
            return;
        }
        using var e = Registry.CurrentUser.OpenSubKey(path, true);
        if (e == null) return;
        if (bk.GetValue(tag + ".previous") is string c) e.SetValue(null, c); else e.DeleteValue("", false);
        if (bk.GetValue(tag + ".delegate") is string d) e.SetValue("DelegateExecute", d); else e.DeleteValue("DelegateExecute", false);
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
                        if (shell.GetValue(null) as string == _verb)
                        {
                            if (bk?.GetValue(t + ".previous") is string prev) shell.SetValue(null, prev, RegistryValueKind.String);
                            else shell.DeleteValue("", false);
                        }
                        shell.DeleteSubKeyTree(_verb, false);
                        foreach (var v in NamedVerbs)
                        {
                            string tag = $"{t}.{v}";
                            object? mode = bk?.GetValue(tag + ".saved");
                            if (mode is int m && m == 1) shell.DeleteSubKeyTree(v, false);
                            else if (mode is int)
                            {
                                using var c = shell.OpenSubKey(v + @"\command", true);
                                if (c != null)
                                {
                                    if (bk!.GetValue(tag + ".previous") is string prev) c.SetValue(null, prev, RegistryValueKind.String);
                                    else c.DeleteValue("", false);
                                }
                            }
                        }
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
            RemoveOneDriveRootVerbs(bk);
            RestoreCommand(bk, "wine", WinE);
            RestoreCommand(bk, "bin", Bin);
            TellWindows();
            bk?.Dispose();
            Registry.CurrentUser.DeleteSubKeyTree(_backup, false);
            return true;
        }
        catch { return false; }
    }
}
