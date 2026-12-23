using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Wander.Core;

public static class PathUtil
{
    private static readonly string[] Reserved =
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static readonly char[] Invalid = Path.GetInvalidFileNameChars();

    /// <summary>Validates a Windows file or folder name. Returns the error message, or null if the name is valid.</summary>
    public static string? ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return Tr("The name cannot be empty.");
        if (name.Length > 255) return Tr("This name is too long (255 characters at most).");
        if (name.IndexOfAny(Invalid) >= 0) return Tr("A name cannot contain: \\ / : * ? \" < > |");
        if (name.EndsWith('.') || name.EndsWith(' ')) return Tr("A name cannot end with a dot or a space.");
        if (name is "." or "..") return Tr("This name is not valid.");
        string stem = name;
        int dot = name.IndexOf('.');
        if (dot >= 0) stem = name.Substring(0, dot);
        if (Reserved.Contains(stem.TrimEnd(' '), StringComparer.OrdinalIgnoreCase)) return Tr("“{0}” is a name reserved by Windows.", stem);
        return null;
    }

    /// <summary>First free name in <paramref name="dir"/>: "base", "base (2)", "base (3)"…</summary>
    /// <param name="taken">Full paths that are not free although nothing exists there yet.</param>
    public static string UniqueName(string dir, string name, bool isDir, string suffix = "", Func<string, bool>? taken = null)
    {
        string stem = isDir ? name : Path.GetFileNameWithoutExtension(name);
        string ext = isDir ? "" : Path.GetExtension(name);
        string candidate = stem + suffix + ext;
        int i = 2;
        while (taken != null && taken(Path.Combine(dir, candidate)) || Exists(Path.Combine(dir, candidate)))      // "taken" first: a file that is no longer taken exists
        {
            string end = $"{suffix} ({i++}){ext}";
            candidate = (stem.Length + end.Length > 255 && end.Length < 255 ? stem[..(255 - end.Length)] : stem) + end;      // the longest name Windows takes
        }
        return candidate;
    }

    public static bool Exists(string path) { path = ToLong(path); return File.Exists(path) || Directory.Exists(path); }

    /// <summary>
    /// \\?\ prefix so that Win32 APIs accept paths longer than 260 characters, and names that Windows would read as another one:
    /// without it, "notes." and "notes " both mean "notes", and deleting one deletes the other.
    /// </summary>
    public static string ToLong(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal) || path.Length < 240 && !IsOdd(path)) return path;
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path.Substring(2);
        return @"\\?\" + path;
    }

    /// <summary>
    /// A full path with a name that ends with a dot or a space, or that Windows keeps for a device ("nul", "con.txt"): made by another system or program.
    /// Only the exact form (<see cref="ToLong"/>) reaches it; never pass it through Path.GetFullPath, which changes it into the path of another file.
    /// </summary>
    public static bool IsOdd(string path)
    {
        if (path.Length < 4 || path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal) || path.Contains('/')) return false;
        if (!(path[1] == ':' && path[2] == '\\') && !path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        bool odd = false;
        for (int start = path[1] == ':' ? 3 : 2; start < path.Length;)
        {
            int end = path.IndexOf('\\', start);
            if (end < 0) end = path.Length;
            var name = path.AsSpan(start, end - start);
            start = end + 1;
            if (name.Length == 0) continue;
            if (name.SequenceEqual(".") || name.SequenceEqual("..")) return false;      // to be resolved first
            odd |= name[^1] is '.' or ' ' || IsDevice(name);
        }
        return odd;
    }

    /// <summary>Renames a folder. .NET compares the two roots as text: both get the \\?\ prefix, or none ("identical roots" otherwise).</summary>
    public static void MoveDir(string from, string to)
    {
        string a = ToLong(from), b = ToLong(to);
        if (a.StartsWith(@"\\?\", StringComparison.Ordinal) != b.StartsWith(@"\\?\", StringComparison.Ordinal)) { a = Exact(a); b = Exact(b); }
        Directory.Move(a, b);
    }

    private static string Exact(string p) => p.StartsWith(@"\\?\", StringComparison.Ordinal) ? p : p.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + p.Substring(2) : @"\\?\" + p;

    private static bool IsDevice(ReadOnlySpan<char> name)
    {
        if (name.Length < 3 || (name[0] | 0x20) is not ('c' or 'p' or 'a' or 'n' or 'l')) return false;
        int dot = name.IndexOf('.');
        var stem = (dot < 0 ? name : name[..dot]).TrimEnd(' ');
        if (stem.Length is not (3 or 4)) return false;
        foreach (var r in Reserved) if (stem.Equals(r, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>
    /// One spelling per folder: "c:/users/", "C:\USERS" and "C:\x\..\Users" are "C:\Users". Two spellings would be two places in the history, two
    /// remembered sorts and no row lit in the sidebar. The case is the one on the disk (local drives only: a computer of the network may be off).
    /// </summary>
    public static string Tidy(string path)
    {
        if (path.Length < 2) return path;
        if (Wander.Services.ZipFolder.Is(path)) return path.TrimEnd('\\');
        if (FolderReader.IsVirtual(path)) return path;
        try
        {
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path.Substring(8);
            else if (path.StartsWith(@"\\?\", StringComparison.Ordinal) && path.Length > 6 && path[5] == ':') path = path.Substring(4);
            // not for every path: Windows drops the dot or the space that a name may end with
            if (path.Contains('/') || path.Contains(@"\.") || path.LastIndexOf(@"\\", StringComparison.Ordinal) > 0) path = Path.GetFullPath(path);
            path = Path.TrimEndingDirectorySeparator(path);
            if (path.Length < 2 || path[1] != ':') return path;
            if (path.Length == 2) path += "\\";
            if (Reach.IsRemote(path)) return path;
            string done = char.ToUpperInvariant(path[0]) + @":\";
            foreach (var part in path.Substring(3).Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                string name = part;
                var found = FindFirstFileW(ToLong(Path.Combine(done, part)), out var data);
                if (found != new IntPtr(-1)) { FindClose(found); if (string.Equals(data.cFileName, part, StringComparison.OrdinalIgnoreCase)) name = data.cFileName; }
                done = Path.Combine(done, name);
            }
            return done;
        }
        catch { return path; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    private struct WIN32_FIND_DATA
    {
        public uint dwFileAttributes; public long a, b, c; public uint sizeHigh, sizeLow, r0, r1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindFirstFileW(string name, out WIN32_FIND_DATA data);
    [DllImport("kernel32.dll")] private static extern bool FindClose(IntPtr h);

    public static bool IsSubPath(string parent, string child)
    {
        string p = Path.TrimEndingDirectorySeparator(parent) + Path.DirectorySeparatorChar;
        string c = Path.TrimEndingDirectorySeparator(child) + Path.DirectorySeparatorChar;
        return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
    }

    public static bool SameVolume(string a, string b) =>
        string.Equals(Path.GetPathRoot(Plain(a)), Path.GetPathRoot(Plain(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>The path without the \\?\ prefix, to compare it or to show it.</summary>
    public static string Plain(string p) =>
        p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + p.Substring(8) : p.StartsWith(@"\\?\", StringComparison.Ordinal) && p.Length > 5 && p[5] == ':' ? p.Substring(4) : p;

    /// <summary>Localized name of a standard user folder (the folder on disk is always "Desktop", "Pictures"...: Explorer shows "Bureau", "Images").</summary>
    private static string? KnownTitle(string path)
    {
        string p = Path.TrimEndingDirectorySeparator(path);
        bool Is(string k) => k.Length > 0 && string.Equals(Path.TrimEndingDirectorySeparator(k), p, StringComparison.OrdinalIgnoreCase);
        if (Is(Known.Desktop)) return Tr("Desktop");
        if (Is(Known.Downloads)) return Tr("Downloads");
        if (Is(Known.Pictures)) return Tr("Pictures");
        if (Is(Known.Music)) return Tr("Music");
        if (Is(Known.Videos)) return Tr("Videos");
        return null;
    }

    public static string DisplayTitle(string path)
    {
        if (path == FolderReader.ThisPc) return Tr("This PC");
        if (path == FolderReader.RecycleBin) return Tr("Recycle Bin");
        if (path == FolderReader.Network) return Tr("Network");
        if (FolderReader.IsServer(path)) return path.TrimEnd('\\');
        if (KnownTitle(path) is { } known) return known;
        string t = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return t.Length > 0 ? t : path;
    }
}
