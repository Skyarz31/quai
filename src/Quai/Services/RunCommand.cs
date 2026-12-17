using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Quai.Core;

namespace Quai.Services;

public enum RunKind { None, Folder, File, Url, Shell, Program }

/// <summary>Ce que Quai va faire d'une ligne tapée dans « Exécuter » (équivalent de Win+R).</summary>
public sealed record RunTarget(RunKind Kind, string Target, string Args = "");

public static class RunCommand
{
    private static readonly Regex UrlRx = new(@"^[a-z][a-z0-9+.\-]+://", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // « ms-settings:display », « shell:startup », « mailto:x@y » : un schéma d'au moins 2 lettres suivi de « : » (pas « C: »)
    private static readonly Regex SchemeRx = new(@"^[a-z][a-z0-9+.\-]{1,}:(?!\\|/)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Analyse la saisie. Ne lance rien ; ne touche pas au système (sauf lecture du disque pour savoir si le chemin existe).</summary>
    public static RunTarget Resolve(string input, string cwd)
    {
        string text = (input ?? "").Trim();
        if (text.Length == 0) return new(RunKind.None, "");
        text = Environment.ExpandEnvironmentVariables(text);

        if (text == "~" || text.StartsWith("~\\") || text.StartsWith("~/"))
            text = Path.Combine(Known.Home, text.Length > 2 ? text.Substring(2) : "");

        if (UrlRx.IsMatch(text)) return new(RunKind.Url, text);
        if (text.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && !text.Contains(' ')) return new(RunKind.Url, "https://" + text);
        if (SchemeRx.IsMatch(text) && !text.Contains(' ') || text.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            return new(RunKind.Shell, text);

        string whole = text.Trim('"');
        if (TryExisting(whole, cwd, out var kind, out var full)) return new(kind, full);

        // programme + arguments : "C:\x y\a.exe" -v   ou   cmd /k dir
        string program, args = "";
        if (text.StartsWith('"'))
        {
            int end = text.IndexOf('"', 1);
            if (end < 0) { program = text.Substring(1); }
            else { program = text.Substring(1, end - 1); args = text.Substring(end + 1).Trim(); }
        }
        else
        {
            int sp = text.IndexOf(' ');
            if (sp < 0) program = text;
            else { program = text.Substring(0, sp); args = text.Substring(sp + 1).Trim(); }
        }
        if (TryExisting(program, cwd, out var k2, out var f2))
            return k2 == RunKind.Folder && args.Length == 0 ? new(RunKind.Folder, f2) : new(RunKind.Program, f2, args);
        return new(RunKind.Program, program, args);
    }

    private static bool TryExisting(string s, string cwd, out RunKind kind, out string full)
    {
        kind = RunKind.None; full = s;
        if (s.Length == 0 || s.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
        try
        {
            string cand = Path.IsPathRooted(s) ? s : (Directory.Exists(cwd) ? Path.Combine(cwd, s) : s);
            if (s.Length == 2 && s[1] == ':') cand = s + "\\";
            if (Directory.Exists(cand)) { kind = RunKind.Folder; full = Path.GetFullPath(cand); return true; }
            if (File.Exists(cand)) { kind = Path.GetExtension(cand).Equals(".exe", StringComparison.OrdinalIgnoreCase) ? RunKind.Program : RunKind.File; full = Path.GetFullPath(cand); return true; }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Lance la cible avec le Shell de Windows (donc PATH, « App Paths », associations de fichiers, schémas ms-settings:, shell:…).
    /// Les dossiers ne sont pas lancés ici : l'appelant les ouvre dans Quai. Retourne un message d'erreur ou null.
    /// L'élévation (admin) n'a lieu que si <paramref name="admin"/> est vrai, c'est-à-dire sur demande explicite de l'utilisateur ; Windows affiche alors son invite UAC.
    /// </summary>
    public static string? Start(RunTarget t, string cwd, bool admin)
    {
        if (t.Kind is RunKind.None or RunKind.Folder) return null;
        try
        {
            var psi = new ProcessStartInfo(t.Target) { UseShellExecute = true };
            if (t.Args.Length > 0) psi.Arguments = t.Args;
            if (t.Kind is RunKind.Program or RunKind.File)
            {
                string? wd = t.Kind == RunKind.File || t.Args.Length == 0 ? Path.GetDirectoryName(t.Target) : null;
                psi.WorkingDirectory = Directory.Exists(cwd) && cwd != FolderReader.ThisPc ? cwd : (!string.IsNullOrEmpty(wd) && Directory.Exists(wd) ? wd : Known.Home);
            }
            if (admin) psi.Verb = "runas";
            Process.Start(psi)?.Dispose();
            return null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return null; } // UAC refusé par l'utilisateur
        catch (Win32Exception ex) when (ex.NativeErrorCode is 2 or 3 or 193)
        {
            return $"Windows ne trouve pas « {t.Target} ». Vérifiez le nom et réessayez.";
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Ajoute en tête de l'historique (sans doublon, 25 max).</summary>
    public static void Remember(string input)
    {
        var h = AppSettings.Current.RunHistory;
        h.RemoveAll(x => string.Equals(x, input, StringComparison.OrdinalIgnoreCase));
        h.Insert(0, input);
        if (h.Count > 25) h.RemoveRange(25, h.Count - 25);
        AppSettings.Notify(raise: false);
    }
}
