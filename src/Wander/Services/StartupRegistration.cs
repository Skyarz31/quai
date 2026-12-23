using System;
using Microsoft.Win32;

namespace Wander.Services;

/// <summary>
/// Launches Wander when the Windows session opens. Off by default, on only on request.
/// Reversible: a single "Wander" value under HKCU\Software\Microsoft\Windows\CurrentVersion\Run (no elevation).
/// </summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Wander";

    public static bool IsEnabled()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) is string s && s.Length > 0;
        }
        catch { return false; }
    }

    /// <summary>What Windows runs at the start of the session, or null.</summary>
    internal static string? Command()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(ValueName) as string; }
        catch { return null; }
    }

    public static bool Set(bool enabled)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                string exe = Environment.ProcessPath ?? "";
                if (exe.Length == 0) return false;
                k.SetValue(ValueName, $"\"{exe}\" --startup");
            }
            else k.DeleteValue(ValueName, false);
            return true;
        }
        catch { return false; }
    }
}
