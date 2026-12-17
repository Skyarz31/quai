using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using Quai.Core;

namespace Quai.Services;

/// <summary>Un type de fichier proposé par « Nouveau » (entrées ShellNew de Windows).</summary>
public sealed record NewEntry(string Label, string Ext, string? TemplateFile, byte[]? Data);

/// <summary>Petites fonctions que l'Explorateur Windows offre en plus : Nouveau (ShellNew), raccourcis, ZIP, terminal, nouvelle fenêtre.</summary>
public static class ShellExtras
{
    // ---------- Nouveau ▸ ----------
    private static List<NewEntry>? _entries;

    /// <summary>Types de fichiers enregistrés dans Windows (Word, Excel, BMP…), sauf ceux que Quai gère déjà (.txt, .lnk).</summary>
    public static List<NewEntry> NewEntries()
    {
        if (_entries != null) return _entries;
        var res = new List<NewEntry>();
        try
        {
            using var root = Registry.ClassesRoot;
            foreach (var name in root.GetSubKeyNames())
            {
                if (name.Length < 2 || name[0] != '.') continue;
                if (name is ".txt" or ".lnk" or ".library-ms" or ".zfsendtotarget" or ".contact" or ".group" or ".searchconnector-ms" or ".mydocs") continue;
                try
                {
                    using var ext = root.OpenSubKey(name);
                    if (ext == null) continue;
                    string? progId = ext.GetValue(null) as string;
                    RegistryKey? sn = ext.OpenSubKey("ShellNew");
                    if (sn == null && !string.IsNullOrEmpty(progId)) sn = root.OpenSubKey(progId + "\\ShellNew");
                    if (sn == null) continue;
                    using (sn)
                    {
                        bool nullFile = sn.GetValueNames().Contains("NullFile");
                        string? fileName = sn.GetValue("FileName") as string;
                        byte[]? data = sn.GetValue("Data") as byte[];
                        if (!nullFile && fileName == null && data == null) continue;
                        string label = name.Substring(1).ToUpperInvariant();
                        if (!string.IsNullOrEmpty(progId))
                        {
                            using var pk = root.OpenSubKey(progId);
                            if (pk?.GetValue(null) as string is { Length: > 0 } fr) label = fr;
                        }
                        if (label.StartsWith("@")) label = name.Substring(1).ToUpperInvariant();
                        string? tpl = fileName == null ? null : Environment.ExpandEnvironmentVariables(fileName);
                        if (tpl != null && !Path.IsPathRooted(tpl)) tpl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ShellNew", tpl);
                        if (tpl != null && !File.Exists(tpl)) continue;
                        res.Add(new NewEntry(label, name, tpl, data));
                    }
                }
                catch { }
            }
        }
        catch { }
        return _entries = res.OrderBy(e => e.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Crée un fichier vide ou modèle ; retourne le nom créé ou null en cas d'erreur (message dans err).</summary>
    public static string? CreateNew(string dir, NewEntry e, out string? err)
    {
        err = null;
        try
        {
            string name = PathUtil.UniqueName(dir, "Nouveau " + e.Label + e.Ext, false);
            string full = Path.Combine(dir, name);
            if (e.TemplateFile != null) File.Copy(e.TemplateFile, PathUtil.ToLong(full), false);
            else File.WriteAllBytes(PathUtil.ToLong(full), e.Data ?? Array.Empty<byte>());
            return name;
        }
        catch (Exception ex) { err = ex.Message; return null; }
    }

    // ---------- Raccourcis .lnk ----------
    public static string? CreateShortcut(string linkPath, string target, out string? err)
    {
        err = null;
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) { err = "WScript.Shell indisponible."; return null; }
            dynamic sh = Activator.CreateInstance(t)!;
            dynamic lnk = sh.CreateShortcut(linkPath);
            lnk.TargetPath = target;
            if (Directory.Exists(target)) lnk.WorkingDirectory = target;
            else if (File.Exists(target)) lnk.WorkingDirectory = Path.GetDirectoryName(target) ?? "";
            lnk.Save();
            return linkPath;
        }
        catch (Exception ex) { err = ex.Message; return null; }
    }

    // ---------- ZIP ----------
    /// <summary>Compresse les éléments dans un .zip du dossier de destination (jamais d'écrasement). Retourne le chemin du zip.</summary>
    public static Task<string> ZipAsync(IReadOnlyList<string> paths, string destDir)
    {
        return Task.Run(() =>
        {
            string baseName = paths.Count == 1 ? Path.GetFileNameWithoutExtension(paths[0].TrimEnd('\\')) : "Archive";
            if (paths.Count == 1 && Directory.Exists(paths[0])) baseName = Path.GetFileName(paths[0].TrimEnd('\\'));
            string zip = Path.Combine(destDir, PathUtil.UniqueName(destDir, baseName + ".zip", false));
            using (var fs = new FileStream(PathUtil.ToLong(zip), FileMode.CreateNew))
            using (var za = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var p in paths)
                {
                    string trimmed = p.TrimEnd('\\');
                    string root = Path.GetDirectoryName(trimmed) ?? "";
                    if (Directory.Exists(p)) AddDir(za, trimmed, root, zip);
                    else AddFile(za, trimmed, root, zip);
                }
            }
            return zip;
        });
    }

    private static void AddFile(ZipArchive za, string file, string root, string zipPath)
    {
        if (string.Equals(file, zipPath, StringComparison.OrdinalIgnoreCase)) return;
        string entry = Path.GetRelativePath(root, file).Replace('\\', '/');
        try { za.CreateEntryFromFile(PathUtil.ToLong(file), entry, CompressionLevel.Optimal); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void AddDir(ZipArchive za, string dir, string root, string zipPath)
    {
        string rel = Path.GetRelativePath(root, dir).Replace('\\', '/') + "/";
        za.CreateEntry(rel);
        var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        foreach (var e in new DirectoryInfo(PathUtil.ToLong(dir)).EnumerateFileSystemInfos("*", opt))
        {
            string full = e.FullName.StartsWith(@"\\?\") ? e.FullName.Substring(4) : e.FullName;
            if (e is DirectoryInfo) za.CreateEntry(Path.GetRelativePath(root, full).Replace('\\', '/') + "/");
            else AddFile(za, full, root, zipPath);
        }
    }

    /// <summary>Extrait un .zip dans un nouveau dossier voisin portant son nom. Retourne le dossier créé.</summary>
    public static Task<string> UnzipAsync(string zip)
    {
        return Task.Run(() =>
        {
            string dir = Path.GetDirectoryName(zip)!;
            string target = Path.Combine(dir, PathUtil.UniqueName(dir, Path.GetFileNameWithoutExtension(zip), true));
            try { ZipFile.ExtractToDirectory(PathUtil.ToLong(zip), PathUtil.ToLong(target)); }
            catch { try { FileOperations.DeleteTree(target); } catch { } throw; }
            return target;
        });
    }

    // ---------- Terminal et nouvelle fenêtre ----------
    public static void OpenTerminal(string dir)
    {
        if (string.IsNullOrEmpty(dir) || dir == FolderReader.ThisPc || !Directory.Exists(dir)) return;
        try
        {
            Process.Start(new ProcessStartInfo("wt.exe") { UseShellExecute = true, ArgumentList = { "-d", dir } });
        }
        catch
        {
            try { Process.Start(new ProcessStartInfo("powershell.exe") { UseShellExecute = true, WorkingDirectory = dir, ArgumentList = { "-NoExit" } }); } catch { }
        }
    }

    public static void NewWindow(string path)
    {
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            psi.ArgumentList.Add("--new-instance");
            if (!string.IsNullOrEmpty(path)) psi.ArgumentList.Add(path);
            Process.Start(psi);
        }
        catch { }
    }
}
