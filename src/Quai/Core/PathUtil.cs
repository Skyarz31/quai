using System;
using System.IO;
using System.Linq;

namespace Quai.Core;

public static class PathUtil
{
    private static readonly string[] Reserved =
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static readonly char[] Invalid = Path.GetInvalidFileNameChars();

    /// <summary>Vérifie un nom de fichier ou de dossier (Windows). Retourne le message d'erreur, ou null si le nom est valide.</summary>
    public static string? ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Le nom ne peut pas être vide.";
        if (name.IndexOfAny(Invalid) >= 0) return "Un nom ne peut pas contenir : \\ / : * ? \" < > |";
        if (name.EndsWith('.') || name.EndsWith(' ')) return "Un nom ne peut pas se terminer par un point ou un espace.";
        if (name is "." or "..") return "Ce nom n'est pas valide.";
        string stem = name;
        int dot = name.IndexOf('.');
        if (dot >= 0) stem = name.Substring(0, dot);
        if (Reserved.Contains(stem.TrimEnd(' '), StringComparer.OrdinalIgnoreCase)) return $"« {stem} » est un nom réservé par Windows.";
        return null;
    }

    /// <summary>Premier nom libre dans <paramref name="dir"/> : « base », « base (2) », « base (3) »…</summary>
    public static string UniqueName(string dir, string name, bool isDir, string suffix = "")
    {
        string stem = isDir ? name : Path.GetFileNameWithoutExtension(name);
        string ext = isDir ? "" : Path.GetExtension(name);
        string candidate = stem + suffix + ext;
        int i = 2;
        while (Exists(Path.Combine(dir, candidate)))
            candidate = $"{stem}{suffix} ({i++}){ext}";
        return candidate;
    }

    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>Préfixe \\?\ pour que les API Win32 acceptent les chemins de plus de 260 caractères.</summary>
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

    public static string DisplayTitle(string path)
    {
        if (path == FolderReader.ThisPc) return "Ce PC";
        string t = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return t.Length > 0 ? t : path;
    }
}
