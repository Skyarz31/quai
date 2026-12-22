using System;
using System.IO;
using System.Linq;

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
            candidate = $"{stem}{suffix} ({i++}){ext}";
        return candidate;
    }

    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>\\?\ prefix so that Win32 APIs accept paths longer than 260 characters.</summary>
    public static string ToLong(string path)
    {
        if (path.Length < 240 || path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path.Substring(2);
        return @"\\?\" + path;
    }

    public static bool IsSubPath(string parent, string child)
    {
        string p = Path.TrimEndingDirectorySeparator(parent) + Path.DirectorySeparatorChar;
        string c = Path.TrimEndingDirectorySeparator(child) + Path.DirectorySeparatorChar;
        return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
    }

    public static bool SameVolume(string a, string b) =>
        string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase);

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
