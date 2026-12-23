using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Wander.Core;

namespace Wander.Services;

public enum RunKind { None, Folder, File, Url, Shell, Program, Unsupported }

/// <summary>What Wander will do with a line typed into "Run" (the equivalent of Win+R).</summary>
public sealed record RunTarget(RunKind Kind, string Target, string Args = "");

public static class RunCommand
{
    private static readonly Regex UrlRx = new(@"^[a-z][a-z0-9+.\-]+://", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // "ms-settings:display", "shell:startup", "mailto:x@y": a scheme of at least 2 letters followed by ":" (not "C:")
    private static readonly Regex SchemeRx = new(@"^[a-z][a-z0-9+.\-]{1,}:(?!\\|/)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Parses the input. Launches nothing; does not touch the system (except reading the disk to know whether the path exists).</summary>
    public static RunTarget Resolve(string input, string cwd)
    {
        string text = (input ?? "").Trim();
        if (text.Length == 0) return new(RunKind.None, "");
        text = Environment.ExpandEnvironmentVariables(text);

        if (text == "~" || text.StartsWith("~\\") || text.StartsWith("~/"))
            text = Path.Combine(Known.Home, text.Length > 2 ? text.Substring(2) : "");

        if (UrlRx.IsMatch(text)) return new(RunKind.Url, text);
        if (text.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && !text.Contains(' ')) return new(RunKind.Url, "https://" + text);
        if (text.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            // Windows places (startup, AppData, Recycle Bin…) open inside Wander, never in the Windows Explorer.
            string? place = ShellFolders.Resolve(text);
            if (place != null) return new(RunKind.Folder, place);
            return text.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase) ? new(RunKind.Shell, text) : new(RunKind.Unsupported, text);
        }
        if (SchemeRx.IsMatch(text) && !text.Contains(' '))
            return new(RunKind.Shell, text);

        string whole = text.Trim('"');
        if (TryExisting(whole, cwd, out var kind, out var full)) return new(kind, full);

        // program + arguments: "C:\x y\a.exe" -v   or   cmd /k dir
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
    /// Launches the target with the Windows Shell (so PATH, "App Paths", file associations, ms-settings: and shell: schemes…).
    /// Folders are not launched here: the caller opens them in Wander. Returns an error message or null.
    /// Elevation (admin) only happens if <paramref name="admin"/> is true, that is on the user's explicit request; Windows then shows its UAC prompt.
    /// </summary>
    public static string? Start(RunTarget t, string cwd, bool admin)
    {
        if (t.Kind is RunKind.None or RunKind.Folder) return null;
        if (t.Kind == RunKind.Unsupported) return Tr("Wander cannot show this Windows place: {0}", t.Target);
        try
        {
            var psi = new ProcessStartInfo(t.Target) { UseShellExecute = true };
            if (t.Args.Length > 0) psi.Arguments = t.Args;
            if (t.Kind == RunKind.Program && FromPath(t.Target, cwd) is { } known) psi.FileName = known;
            if (t.Kind is RunKind.Program or RunKind.File)
            {
                string? wd = t.Kind == RunKind.File || t.Args.Length == 0 ? Path.GetDirectoryName(t.Target) : null;
                psi.WorkingDirectory = Directory.Exists(cwd) && !FolderReader.IsVirtual(cwd) ? cwd : (!string.IsNullOrEmpty(wd) && Directory.Exists(wd) ? wd : Known.Home);
            }
            if (admin) psi.Verb = "runas";
            Process.Start(psi)?.Dispose();
            return null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return null; } // UAC declined by the user
        catch (Win32Exception ex) when (ex.NativeErrorCode is 2 or 3 or 193)
        {
            return Tr("Windows cannot find “{0}”. Check the name and try again.", t.Target);
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>
    /// "cmd" typed while the open folder holds a cmd.exe (Downloads, for example): Windows would start that one. The program of the PATH, or null
    /// when the folder has no such file or the PATH no such program. The file itself still starts when its whole name is typed.
    /// </summary>
    internal static string? FromPath(string program, string cwd)
    {
        if (program.IndexOfAny(new[] { '\\', '/', ':', '.' }) >= 0 || !Directory.Exists(cwd)) return null;
        var there = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").Split(';', StringSplitOptions.RemoveEmptyEntries);
        return there.Any(ext => File.Exists(Path.Combine(cwd, program + ext))) ? ShellExtras.FindOnPath(program) : null;
    }

    /// <summary>Adds to the top of the history (no duplicates, 25 max).</summary>
    public static void Remember(string input)
    {
        var h = AppSettings.Current.RunHistory;
        h.RemoveAll(x => string.Equals(x, input, StringComparison.OrdinalIgnoreCase));
        h.Insert(0, input);
        if (h.Count > 25) h.RemoveRange(25, h.Count - 25);
        AppSettings.Notify(raise: false);
    }
}
