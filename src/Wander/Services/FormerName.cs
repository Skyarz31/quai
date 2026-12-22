using System;
using System.IO;
using Microsoft.Win32;

namespace Wander.Services;

/// <summary>
/// Wander was called Quai up to 0.3.36. The first start of Wander takes over what Quai had set up, once:
///   - settings, labels and the operation journal: %APPDATA%\Quai is COPIED to %APPDATA%\Wander (the old folder stays, untouched);
///   - "Start with Windows": the value "Quai" of HKCU\…\Run is replaced by "Wander";
///   - "Open folders with Quai": its keys are removed and what was there before Quai restored, then Wander's are set in the same way.
/// Nothing is written when Quai was never installed.
/// </summary>
public static class FormerName
{
    public const string Name = "Quai";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Copies the old data folder when the new one does not exist yet. Call before the settings are read.</summary>
    public static bool CopyData(string oldDir, string newDir)
    {
        try
        {
            if (Directory.Exists(newDir) || !File.Exists(Path.Combine(oldDir, "settings.json"))) return false;
            string temp = newDir + ".new";
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            Directory.CreateDirectory(temp);
            foreach (var d in Directory.GetDirectories(oldDir, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(temp, Path.GetRelativePath(oldDir, d)));
            foreach (var f in Directory.GetFiles(oldDir, "*", SearchOption.AllDirectories)) File.Copy(f, Path.Combine(temp, Path.GetRelativePath(oldDir, f)), true);
            string settings = Path.Combine(temp, "settings.json");
            File.WriteAllText(settings, File.ReadAllText(settings).Replace("\"QuaiFileDialogs\"", "\"WanderFileDialogs\""));
            Directory.Move(temp, newDir);   // all or nothing
            return true;
        }
        catch { return false; }
    }

    public static void CopyData() => CopyData(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Name),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Wander"));

    /// <summary>Hands the registry entries of Quai over to this exe (HKCU only).</summary>
    public static void TakeOverRegistry(string exe)
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (run?.GetValue(Name) is string)
            {
                StartupRegistration.Set(true);
                run.DeleteValue(Name, false);
            }
        }
        catch { }
        TakeOverFolders(new DefaultHandler(@"Software\Classes", @"Software\Quai\DefaultHandlerBackup", Name), new DefaultHandler(), exe);
        try
        {
            using var q = Registry.CurrentUser.OpenSubKey(@"Software\Quai");
            if (q != null && q.SubKeyCount == 0 && q.ValueCount == 0) Registry.CurrentUser.DeleteSubKey(@"Software\Quai", false);
        }
        catch { }
    }

    internal static bool TakeOverFolders(DefaultHandler old, DefaultHandler current, string exe)
    {
        if (!old.IsEnabled()) return false;
        return old.Disable() && current.Enable(exe);
    }
}
