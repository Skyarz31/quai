using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// "Try again as administrator": Wander starts a second copy of itself through the normal Windows prompt (UAC), which permanently deletes
/// the paths it was given and exits. It only ever happens when you click the button, Windows shows its own confirmation, nothing stays
/// elevated, and the helper refuses system folders (Windows, the drive roots, the profile folders, System Volume Information).
/// </summary>
public static class AdminOps
{
    public const string Flag = "--admin-delete";

    /// <summary>Entry point of the elevated copy: <c>Wander.exe --admin-delete "path" "path"…</c>. 0 = all gone, 1 = something remains, 2 = a path was refused.</summary>
    public static int Delete(IEnumerable<string> paths)
    {
        int rc = 0;
        foreach (var raw in paths)
        {
            string p;
            if (PathUtil.IsOdd(raw)) { rc = Math.Max(rc, 2); continue; }      // would become the path of another file
            try { p = Path.GetFullPath(raw); } catch { rc = Math.Max(rc, 2); continue; }
            // where it really is: a link on the way must not lead to a system folder, nor be put there meanwhile
            using var held = new AdminCompanion.HeldFolders();
            var real = new AdminRequest { Paths = { p } };
            if (IsProtected(p)) { rc = Math.Max(rc, 2); continue; }
            if (held.Hold(real) != null) { if (PathUtil.Exists(p)) rc = Math.Max(rc, 1); continue; }
            p = real.Paths[0];
            if (IsProtected(p)) { rc = Math.Max(rc, 2); continue; }
            try { FileOperations.DeleteTree(p, default, null, null, (_, _) => { }); } catch { }
            if (PathUtil.Exists(p)) rc = Math.Max(rc, 1);
        }
        return rc;
    }

    /// <summary>Places an elevated delete must never touch.</summary>
    public static bool IsProtected(string full)
    {
        string t = Path.TrimEndingDirectorySeparator(full);
        if (Path.GetPathRoot(full) is { } root && string.Equals(Path.TrimEndingDirectorySeparator(root), t, StringComparison.OrdinalIgnoreCase)) return true;
        if (t.IndexOf("System Volume Information", StringComparison.OrdinalIgnoreCase) >= 0) return true;
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (win.Length > 0 && (t.Equals(win, StringComparison.OrdinalIgnoreCase) || PathUtil.IsSubPath(win, t))) return true;
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var exact = new List<string?>
        {
            profile, Path.GetDirectoryName(profile),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        foreach (var e in exact)
            if (!string.IsNullOrEmpty(e) && t.Equals(Path.TrimEndingDirectorySeparator(e), StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>
    /// Runs the elevated delete and waits. Returns the helper's exit code, or -1 when you declined the Windows prompt (or it could not start).
    /// </summary>
    public static Task<int> RunElevatedDelete(IReadOnlyList<string> paths) => Task.Run(() =>
    {
        var sb = new StringBuilder(Flag);
        foreach (var p in paths) sb.Append(' ').Append('"').Append(Path.TrimEndingDirectorySeparator(p)).Append('"');
        if (sb.Length > 30000) return -1;
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!, sb.ToString()) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            using var proc = Process.Start(psi);
            if (proc == null) return -1;
            proc.WaitForExit();
            return proc.ExitCode;
        }
        catch (Win32Exception) { return -1; }   // the Windows prompt was declined
    });
}
