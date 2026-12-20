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
///   HKCU\Software\Classes\Directory\shell\open\command    = "Quai.exe" "%1"   (and explore, and the same for Drive)
///     Programs that ask explicitly for the "open" or "explore" action of a folder (OneDrive's "Open folder", for example) get
///     Windows' generic Folder action otherwise, which is Explorer. Only Directory and Drive (real folders and drives) are covered:
///     virtual places (Control Panel, This PC…) keep Explorer. Keys we create are removed on disable, existing values restored.
///   HKCU\Software\Quai\DefaultHandlerBackup              <- backup, removed on disable
/// Quai never touches explorer.exe or the Windows shell (taskbar, desktop, Win+E: unchanged).
/// </summary>
public sealed class DefaultHandler
{
    public const string Verb = "Quai";
    private readonly string _classes, _backup;
    private static readonly string[] Targets = { "Directory", "Drive" };
    /// <summary>Explicit actions that programs ask for by name: they would otherwise go to Folder\shell\open|explore (Explorer).</summary>
    private static readonly string[] NamedVerbs = { "open", "explore" };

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
            return false;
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
                using (var cmd = Registry.CurrentUser.CreateSubKey($@"{_classes}\{t}\shell\{Verb}\command")) cmd.SetValue(null, CommandFor(exe));
                using (var verb = Registry.CurrentUser.CreateSubKey($@"{_classes}\{t}\shell\{Verb}")) verb.SetValue(null, Tr("Open with Quai"));
                shell.SetValue(null, Verb);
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
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Removes the "Open with Quai" verbs that 0.3.23 added to the OneDrive roots of the navigation pane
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
                        shell.DeleteSubKeyTree(Verb, false);
                        if (shell.GetValue(null) as string == Verb)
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
            bk?.Dispose();
            Registry.CurrentUser.DeleteSubKeyTree(_backup, false);
            return true;
        }
        catch { return false; }
    }
}
