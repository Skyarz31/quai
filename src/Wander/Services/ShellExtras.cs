using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using Wander.Core;

namespace Wander.Services;

/// <summary>A file type offered by "New" (Windows ShellNew entries).</summary>
public sealed record NewEntry(string Label, string Ext, string? TemplateFile, byte[]? Data);

/// <summary>Small features Windows Explorer offers on top: New (ShellNew), shortcuts, ZIP, terminal, new window.</summary>
public static class ShellExtras
{
    /// <summary>Full path of a program found on PATH (e.g. "code" → code.cmd), or null.</summary>
    public static string? FindOnPath(string program)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            foreach (var ext in new[] { ".exe", ".cmd", ".bat" })
            {
                try { string p = System.IO.Path.Combine(dir.Trim('"'), program + ext); if (System.IO.File.Exists(p)) return p; } catch { }
            }
        return null;
    }

    /// <summary>NTFS junction (directory link) through <c>mklink /J</c>; needs no special privilege.</summary>
    public static void CreateJunction(string link, string target)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /v:on /c mklink /J \"!WANDER_LINK!\" \"!WANDER_TARGET!\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        // through variables, which cmd does not read again: with the names in the command, "100%OS%" became "100Windows_NT"
        psi.Environment["WANDER_LINK"] = link; psi.Environment["WANDER_TARGET"] = target;
        using var p = System.Diagnostics.Process.Start(psi)!;
        string err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new System.IO.IOException(err.Trim().Length > 0 ? err.Trim() : "mklink failed");
    }

    // ---------- Nouveau ▸ ----------
    private static List<NewEntry>? _entries;

    /// <summary>File types registered in Windows (Word, Excel, BMP…), except those Wander already handles (.txt, .lnk).</summary>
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

    /// <summary>Creates an empty or template file; returns the created name or null on error (message in err).</summary>
    public static string? CreateNew(string dir, NewEntry e, out string? err)
    {
        err = null;
        try
        {
            string name = PathUtil.UniqueName(dir, Tr("New {0}", e.Label) + e.Ext, false);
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
            if (t == null) { err = Tr("WScript.Shell is unavailable."); return null; }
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
    /// <summary>Compresses the items into a .zip in the destination folder (never overwrites). Returns the zip path.</summary>
    /// <param name="missed">Receives what could not be read, and is therefore not in the archive.</param>
    public static Task<string> ZipAsync(IReadOnlyList<string> paths, string destDir, List<string>? missed = null) => Task.Run(() => Zip(paths, destDir, missed ?? new(), null));

    /// <param name="job">Shows the progress, can be paused and canceled. Null: none of these.</param>
    internal static string Zip(IReadOnlyList<string> paths, string destDir, List<string> missed, OperationJob? job)
    {
        {
            string baseName = paths.Count == 1 ? Path.GetFileNameWithoutExtension(paths[0].TrimEnd('\\')) : "Archive";
            if (paths.Count == 1 && Directory.Exists(paths[0])) baseName = Path.GetFileName(paths[0].TrimEnd('\\'));
            string zip = Path.Combine(destDir, PathUtil.UniqueName(destDir, baseName + ".zip", false));
            string temp = QueueJournal.TempFor(zip);      // stopped in the middle, half an archive must not look like a whole one
            job?.Writing?.Invoke(temp, true);
            try
            {
                using (var fs = new FileStream(PathUtil.ToLong(temp), FileMode.CreateNew))
                using (var za = new ZipArchive(fs, ZipArchiveMode.Create))
                    AddItems(za, paths, "", new HashSet<string>(StringComparer.OrdinalIgnoreCase), temp, missed, job);
                if (PathUtil.Exists(zip)) zip = Path.Combine(destDir, PathUtil.UniqueName(destDir, baseName + ".zip", false));      // taken meanwhile
                File.Move(PathUtil.ToLong(temp), PathUtil.ToLong(zip));
            }
            catch { try { File.Delete(PathUtil.ToLong(temp)); } catch { } throw; }      // disk full…: no half archive left behind
            finally { job?.Writing?.Invoke(temp, false); }
            return zip;
        }
    }

    /// <param name="prefix">The folder of the archive ("photos/").</param>
    /// <param name="names">The names already taken in it.</param>
    internal static void AddItems(ZipArchive za, IReadOnlyList<string> paths, string prefix, HashSet<string> names, string zipPath, List<string> missed, OperationJob? job)
    {
        foreach (var p in paths)
        {
            string item = p.TrimEnd('\\'), name = Path.GetFileName(item);
            bool dir = Directory.Exists(p);
            // two items of the same name (from a search): two names in the archive, or it could not be extracted
            string stem = dir ? name : Path.GetFileNameWithoutExtension(name), ext = dir ? "" : Path.GetExtension(name), entry = name;
            for (int n = 2; !names.Add(entry); n++) entry = $"{stem} ({n}){ext}";
            if (dir) AddDir(za, item, prefix + entry, zipPath, missed, new List<string>(), job);
            else AddFile(za, item, prefix + entry, zipPath, missed, job);
        }
    }

    private static void AddFile(ZipArchive za, string file, string entry, string zipPath, List<string> missed, OperationJob? job)
    {
        if (job != null) { job.Current = Path.GetFileName(file); job.Step(0); }
        if (string.Equals(file, zipPath, StringComparison.OrdinalIgnoreCase)) return;
        FileStream from;
        // a document open in another program can be read, unless that program forbids it
        try { from = new FileStream(PathUtil.ToLong(file), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { missed.Add(file); return; }
        using (from)
        {
            var e = za.CreateEntry(entry, CompressionLevel.Optimal);
            try { var d = File.GetLastWriteTime(PathUtil.ToLong(file)); if (d.Year is >= 1980 and <= 2107) e.LastWriteTime = d; } catch { }
            using var to = e.Open();
            var buffer = new byte[1 << 20];
            while (true)
            {
                int n;
                try { n = from.Read(buffer, 0, buffer.Length); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { missed.Add(file); return; }      // damaged disk, network gone, locked part
                if (n == 0) return;
                to.Write(buffer, 0, n);
                job?.Step(n);
            }
        }
    }

    /// <param name="links">The real folders reached through links on the way: a link that leads back to one of them would never end.</param>
    private static void AddDir(ZipArchive za, string dir, string entry, string zipPath, List<string> missed, List<string> links, OperationJob? job)
    {
        za.CreateEntry(entry + "/");
        FileSystemInfo[] items;
        for (int i = 0; ; i++)
        {
            try { items = new DirectoryInfo(PathUtil.ToLong(dir)).GetFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 }); break; }
            catch (IOException) when (i < 3) { System.Threading.Thread.Sleep(50); }        // held for an instant by another program
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { missed.Add(dir); return; }
        }
        foreach (var e in items)
        {
            string full = Path.Combine(dir, e.Name), name = entry + "/" + e.Name;
            if (e is not DirectoryInfo) { AddFile(za, full, name, zipPath, missed, job); continue; }
            var below = links;
            if ((e.Attributes & FileAttributes.ReparsePoint) != 0 && e.LinkTarget != null)
            {
                string? real = SameItem.RealPath(full);
                if (real == null) { missed.Add(full); continue; }
                if (links.Contains(real, StringComparer.OrdinalIgnoreCase) || SameItem.IsInside(full, dir)) continue;       // its content is already in the archive
                below = new List<string>(links) { real };
            }
            AddDir(za, full, name, zipPath, missed, below, job);
        }
    }

    /// <summary>
    /// Extracts a .zip into a new neighboring folder named after it. Returns the created folder. Each file is checked against the checksum of the
    /// archive: those that do not match go to <paramref name="damaged"/> and are not kept. The files of an archive that comes from the Internet are
    /// marked as such, like the Windows explorer does, so that Windows and Office keep their warnings.
    /// </summary>
    public static Task<string> UnzipAsync(string zip, List<string>? damaged = null)
    {
        return Task.Run(() =>
        {
            string dir = Path.GetDirectoryName(zip)!;
            string target = Path.Combine(dir, PathUtil.UniqueName(dir, Path.GetFileNameWithoutExtension(zip), true));
            damaged ??= new List<string>();
            try
            {
                Extract(zip, target, damaged, out int kept);
                if (kept == 0 && damaged.Count > 0) throw new InvalidDataException(Tr("the archive is damaged or protected by a password"));
            }
            catch { try { FileOperations.DeleteTree(target); } catch { } throw; }
            return target;
        });
    }

    private static void Extract(string zip, string target, List<string> damaged, out int kept) => kept = ExtractSome(zip, "", null, target, damaged);

    /// <summary>Extracts some items (null: all of them) of a folder of the archive ("": the top) to <paramref name="target"/>; returns how many were written.</summary>
    internal static int ExtractSome(string zip, string inner, IReadOnlyCollection<string>? names, string target, List<string> damaged, OperationJob? job = null)
    {
        int kept;
        var under = inner.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var only = names?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        kept = 0;
        string? origin = null;
        try { origin = File.ReadAllText(zip + ":Zone.Identifier"); } catch { /* not from the Internet, or a disk without marks */ }
        using var za = ZipFolder.Open(zip);
        // an archive of a few kilobytes can announce terabytes: known before anything is written
        long total = za.Entries.Where(e => Chosen(e, out _)).Sum(e => e.Length);
        if (job != null) job.TotalBytes = total;
        try
        {
            long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(PathUtil.Plain(target)))!).AvailableFreeSpace;
            if (total > free) throw new InvalidDataException(Tr("Not enough room on {0}: {1} needed, {2} free.", Path.GetPathRoot(PathUtil.Plain(target))!.TrimEnd('\\'), Format.Size(total), Format.Size(free)));
        }
        catch (Exception ex) when (ex is not InvalidDataException) { /* a network folder does not always say */ }
        Directory.CreateDirectory(PathUtil.ToLong(target));
        var buffer = new byte[128 * 1024];
        foreach (var e in za.Entries)
        {
            if (!Chosen(e, out var safe)) continue;
            if (job != null) { job.Current = e.Name; job.Step(0); }
            var parts = e.FullName.Split('/', '\\').Where(p => p.Length > 0 && p != ".").ToList();
            if (parts.Contains("..")) throw new InvalidDataException(Tr("the archive wants to write outside its folder"));
            bool folder = e.FullName.EndsWith('/') || e.FullName.EndsWith('\\');
            if (parts.Count == 0) continue;
            string where = Path.Combine(target, Path.Combine(safe.ToArray()));
            if (folder) { Directory.CreateDirectory(PathUtil.ToLong(where)); kept++; continue; }
            string parent = Path.GetDirectoryName(where)!;
            Directory.CreateDirectory(PathUtil.ToLong(parent));
            if (PathUtil.Exists(where)) where = Path.Combine(parent, PathUtil.UniqueName(parent, Path.GetFileName(where), false));   // two names that differ only by their capitals
            bool good = false;
            try
            {
                if (!e.IsEncrypted)
                {
                    using var from = e.Open();
                    using var to = new FileStream(PathUtil.ToLong(where), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1);
                    uint crc = 0; long size = 0;
                    for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0; size += n)
                    {
                        if (size + n > e.Length) throw new InvalidDataException();      // more than it announced
                        crc = Crc32.Add(crc, buffer.AsSpan(0, n)); to.Write(buffer, 0, n);
                        job?.Step(n);
                    }
                    good = crc == e.Crc32 && size == e.Length;
                }
            }
            catch (InvalidDataException) { }
            catch (OperationCanceledException) { try { File.Delete(PathUtil.ToLong(where)); } catch { } throw; }
            if (!good)
            {
                try { File.Delete(PathUtil.ToLong(where)); } catch { }
                damaged.Add(e.FullName);
                continue;
            }
            kept++;
            if (origin != null) try { File.WriteAllText(where + ":Zone.Identifier", origin); } catch { }
            try { File.SetLastWriteTime(PathUtil.ToLong(where), e.LastWriteTime.DateTime); } catch { }
        }
        return kept;

        bool Chosen(ZipArchiveEntry e, out List<string> safe)
        {
            safe = e.FullName.Split('/', '\\').Where(p => p.Length > 0 && p != ".").Select(SafeName).ToList();
            if (under.Length == 0 && only == null) return true;
            if (safe.Count <= under.Length || !under.SequenceEqual(safe.Take(under.Length), StringComparer.OrdinalIgnoreCase)) return false;
            if (only != null && !only.Contains(safe[under.Length])) return false;
            safe.RemoveRange(0, under.Length);
            return true;
        }
    }

    /// <summary>A name of an archive made on another system, as Windows can hold it.</summary>
    internal static string SafeName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        name = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).TrimEnd(' ', '.');
        return name.Length == 0 ? "_" : PathUtil.ValidateName(name) == null ? name : "_" + name;
    }

    // ---------- Terminal and new window ----------
    public static void OpenTerminal(string dir)
    {
        if (string.IsNullOrEmpty(dir) || FolderReader.IsVirtual(dir) || !Directory.Exists(dir)) return;
        try
        {
            Process.Start(new ProcessStartInfo("wt.exe") { UseShellExecute = true, ArgumentList = { "-d", dir.Replace(";", "\\;") } });      // ";" separates two commands for Windows Terminal
        }
        catch
        {
            try { Process.Start(new ProcessStartInfo("powershell.exe") { UseShellExecute = true, WorkingDirectory = dir, ArgumentList = { "-NoExit" } }); } catch { }
        }
    }

    public static void OpenPowerShell(string dir)
    {
        if (string.IsNullOrEmpty(dir) || FolderReader.IsVirtual(dir) || !Directory.Exists(dir)) return;
        try { Process.Start(new ProcessStartInfo("powershell.exe") { UseShellExecute = true, WorkingDirectory = dir, ArgumentList = { "-NoExit" } }); } catch { }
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
