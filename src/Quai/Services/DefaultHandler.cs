using System;
using Microsoft.Win32;

namespace Quai.Services;

/// <summary>
/// Faire de Quai le programme qui ouvre les dossiers (double-clic dans une application, « Ouvrir » sur un dossier, ShellExecute), de façon réversible.
/// Tout est écrit dans HKCU (aucun droit administrateur) :
///   HKCU\Software\Classes\Directory\shell\Quai\command   = "Quai.exe" "%1"
///   HKCU\Software\Classes\Drive\shell\Quai\command       = "Quai.exe" "%1"
///   HKCU\Software\Classes\Directory\shell  (par défaut)  = Quai          ← la valeur précédente est sauvegardée
///   HKCU\Software\Quai\DefaultHandlerBackup              ← sauvegarde, supprimée à la désactivation
/// Quai ne touche jamais à explorer.exe, ni au shell de Windows (barre des tâches, bureau, Win+E : inchangés).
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

    /// <summary>Chemin de l'exécutable actuellement enregistré (pour le réparer s'il a été déplacé).</summary>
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
                // sauvegarde de la valeur par défaut d'origine, une seule fois
                if (bk.GetValue(t + ".saved") == null)
                {
                    object? prev = shell.GetValue(null);
                    bk.SetValue(t + ".saved", 1, RegistryValueKind.DWord);
                    if (prev is string ps) bk.SetValue(t + ".previous", ps, RegistryValueKind.String);
                }
                using (var cmd = Registry.CurrentUser.CreateSubKey($@"{_classes}\{t}\shell\{Verb}\command")) cmd.SetValue(null, CommandFor(exe));
                using (var verb = Registry.CurrentUser.CreateSubKey($@"{_classes}\{t}\shell\{Verb}")) verb.SetValue(null, "Ouvrir avec Quai");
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
                        // on ne restaure la valeur que si elle est toujours la nôtre
                        if (shell.GetValue(null) as string == Verb)
                        {
                            if (bk?.GetValue(t + ".previous") is string prev) shell.SetValue(null, prev, RegistryValueKind.String);
                            else shell.DeleteValue("", false);
                        }
                        shell.DeleteSubKeyTree(Verb, false);
                    }
                }
                // si nous avions créé la clé « shell » entière, elle est vide : on la retire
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
