using System;
using Microsoft.Win32;

namespace Quai.Services;

/// <summary>
/// Makes Quai the program that opens folders (double-click in an application, "Open" on a folder, ShellExecute), in a reversible way.
/// Everything is written under HKCU (no administrator rights):
///   HKCU\Software\Classes\Directory\shell\Quai\command   = "Quai.exe" "%1"
///   HKCU\Software\Classes\Drive\shell\Quai\command       = "Quai.exe" "%1"
///   HKCU\Software\Classes\Directory\shell  (default)  = Quai          <- the previous value is backed up
///   HKCU\Software\Quai\DefaultHandlerBackup              <- backup, removed on disable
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
            bk?.Dispose();
            Registry.CurrentUser.DeleteSubKeyTree(_backup, false);
            return true;
        }
        catch { return false; }
    }
}
