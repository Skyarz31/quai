using System;
using Microsoft.Win32;

namespace Quai.Services;

/// <summary>
/// Lancement de Quai à l'ouverture de session Windows. Désactivé par défaut, activé seulement sur demande.
/// Réversible : une seule valeur « Quai » sous HKCU\Software\Microsoft\Windows\CurrentVersion\Run (aucune élévation de droits).
/// </summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Quai";

    public static bool IsEnabled()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) is string s && s.Length > 0;
        }
        catch { return false; }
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
