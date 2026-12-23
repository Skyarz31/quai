using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Wander.Services;

/// <summary>
/// A parsed search box. Plain words must all appear in the name; <c>*</c> and <c>?</c> are wildcards. Filters:
/// <c>type:image|video|audio|document|archive|code|folder</c>, <c>ext:pdf</c>, <c>size:&gt;10mb</c> / <c>size:&lt;1kb</c> / <c>size:1mb..5mb</c>,
/// <c>date:today|week|month|year|2024|&gt;2024-05-01|&lt;2024-05-01</c>, and <c>content:word</c> (or <c>content:"two words"</c>) to look inside text files.
/// </summary>
public sealed class SearchQuery
{
    public List<string> Words { get; private set; } = new();
    public HashSet<string> Extensions { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool FoldersOnly { get; set; }
    public bool FilesOnly { get; set; }
    public long MinSize { get; set; } = -1;
    public long MaxSize { get; set; } = -1;
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Content { get; set; }

    public bool HasFilters => Extensions.Count > 0 || FoldersOnly || FilesOnly || MinSize >= 0 || MaxSize >= 0 || From != null || To != null;
    public bool IsEmpty => Words.Count == 0 && !HasFilters && Content == null;

    /// <summary>The same query with words that are compared without their accents (see <see cref="Fold"/>).</summary>
    public SearchQuery Folded()
    {
        var q = (SearchQuery)MemberwiseClone();
        q.Words = Words.Select(Fold).ToList();
        return q;
    }

    private static readonly char[] Bases = MakeBases();
    private static char[] MakeBases()
    {
        var map = new char[0x250];
        for (int i = 0; i < map.Length; i++)
        {
            char c = char.ToLowerInvariant((char)i);
            string parts = c < 0xC0 ? "" : c.ToString().Normalize(System.Text.NormalizationForm.FormD);
            map[i] = parts.Length > 1 ? parts[0] : c;
        }
        return map;
    }

    /// <summary>Lower case without accents, one character for one: "École" and "ecole" are both "ecole". What people type to find a file rarely has every accent.</summary>
    public static void Fold(ReadOnlySpan<char> text, Span<char> to)
    {
        text.ToLowerInvariant(to);
        for (int i = 0; i < text.Length; i++) { char c = to[i]; if (c >= 0xC0 && c < Bases.Length) to[i] = Bases[c]; }
    }

    public static string Fold(string text)
    {
        // names written by a Mac keep the accent as a character of its own
        foreach (char c in text) if (c is >= '\u0300' and <= '\u036F') { text = text.Normalize(System.Text.NormalizationForm.FormC); break; }
        return string.Create(text.Length, text, (to, s) => Fold(s, to));
    }

    /// <summary>Does this item have every word in its name and pass the filters? For a short list; the search in subfolders has its own index.</summary>
    public bool Matches(string name, bool isDir, long size, DateTime modified)
    {
        string plain = Fold(name);
        foreach (var w in Words)
        {
            string word = Fold(w);
            if (word.IndexOfAny(Wildcards) >= 0 ? !SearchIndex.Glob(plain, word) : !plain.Contains(word, StringComparison.Ordinal)) return false;
        }
        return !HasFilters || Accepts(plain, isDir, size, modified);
    }
    private static readonly char[] Wildcards = { '*', '?' };

    /// <summary>The words of the filters in French; English ones always work.</summary>
    private static string Plain(string v) => Fold(v) switch
    {
        "dossier" or "dossiers" or "folders" => "folder", "fichier" or "fichiers" or "files" => "file",
        "images" or "photo" or "photos" or "picture" or "pictures" => "image", "videos" or "film" or "films" => "video",
        "musique" or "music" or "son" or "sons" => "audio", "documents" => "document", "archives" => "archive",
        "aujourd'hui" => "today", "hier" => "yesterday", "semaine" => "week", "mois" => "month", "an" or "annee" => "year",
        var s => s,
    };

    private static bool TryDate(string v, out DateTime day) =>
        DateTime.TryParseExact(v, new[] { "yyyy-MM-dd", "yyyy-M-d", "yyyy-MM" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out day)
        || DateTime.TryParse(v, CultureInfo.CurrentCulture, DateTimeStyles.None, out day)              // 31/12/2025 as the user writes it
        || DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out day);

    private static readonly Dictionary<string, string[]> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image"] = new[] { "png", "jpg", "jpeg", "gif", "bmp", "webp", "tif", "tiff", "svg", "ico", "heic", "raw", "jfif", "avif" },
        ["video"] = new[] { "mp4", "mkv", "avi", "mov", "wmv", "webm", "flv", "m4v", "mpg", "mpeg" },
        ["audio"] = new[] { "mp3", "wav", "flac", "ogg", "m4a", "aac", "wma", "opus" },
        ["document"] = new[] { "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "odt", "ods", "txt", "rtf", "md" },
        ["archive"] = new[] { "zip", "rar", "7z", "tar", "gz", "bz2", "xz", "iso" },
        ["code"] = new[] { "cs", "js", "ts", "tsx", "jsx", "py", "java", "c", "cpp", "h", "hpp", "go", "rs", "php", "rb", "swift", "kt", "html", "css", "json", "xml", "yml", "yaml", "sql", "sh", "ps1", "bat" },
    };

    public static SearchQuery Parse(string text, DateTime? now = null)
    {
        var q = new SearchQuery();
        foreach (var tok in Tokenize(text))
        {
            int colon = tok.IndexOf(':');
            string key = colon > 0 ? tok.Substring(0, colon).ToLowerInvariant() : "";
            string val = colon > 0 ? tok.Substring(colon + 1).Trim('"') : "";
            if (key is "type" or "date") val = Plain(val);
            switch (key)
            {
                case "type" when val.Length > 0:
                    if (val.Equals("folder", StringComparison.OrdinalIgnoreCase) || val.Equals("dir", StringComparison.OrdinalIgnoreCase)) q.FoldersOnly = true;
                    else if (val.Equals("file", StringComparison.OrdinalIgnoreCase)) q.FilesOnly = true;
                    else if (Types.TryGetValue(val, out var exts)) { q.FilesOnly = true; foreach (var e in exts) q.Extensions.Add(e); }
                    else q.Words.Add(tok.ToLowerInvariant());
                    break;
                case "ext" when val.Length > 0:
                    foreach (var e in val.Split(',', ';', StringSplitOptions.RemoveEmptyEntries)) q.Extensions.Add(e.TrimStart('.'));
                    q.FilesOnly = true;
                    break;
                case "size" when val.Length > 0:
                    if (!q.ParseSize(val)) q.Words.Add(tok.ToLowerInvariant());
                    break;
                case "date" when val.Length > 0:
                    if (!q.ParseDate(val, now ?? DateTime.Now)) q.Words.Add(tok.ToLowerInvariant());
                    break;
                case "content" when val.Length > 0:
                    q.Content = val;
                    break;
                default:
                    q.Words.Add(tok.Trim('"').ToLowerInvariant());
                    break;
            }
        }
        return q;
    }

    /// <summary>Splits on spaces, keeping <c>key:"two words"</c> and <c>"two words"</c> together.</summary>
    private static IEnumerable<string> Tokenize(string text)
    {
        var sb = new System.Text.StringBuilder();
        bool quoted = false;
        foreach (char c in text)
        {
            if (c == '"') { quoted = !quoted; sb.Append(c); continue; }
            if (c == ' ' && !quoted) { if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); } continue; }
            sb.Append(c);
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    public static bool TryParseSize(string s, out long bytes)
    {
        bytes = 0;
        s = s.Trim().ToLowerInvariant().Replace(" ", "");
        long mult = 1;
        foreach (var (suffix, m) in new[] { ("tb", 1L << 40), ("gb", 1L << 30), ("mb", 1L << 20), ("kb", 1L << 10), ("to", 1L << 40), ("go", 1L << 30), ("mo", 1L << 20), ("ko", 1L << 10), ("b", 1L), ("o", 1L), ("t", 1L << 40), ("g", 1L << 30), ("m", 1L << 20), ("k", 1L << 10) })
            if (s.EndsWith(suffix)) { mult = m; s = s.Substring(0, s.Length - suffix.Length); break; }
        if (!double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || v < 0) return false;
        bytes = (long)(v * mult);
        return true;
    }

    private bool ParseSize(string v)
    {
        int dots = v.IndexOf("..", StringComparison.Ordinal);
        if (dots > 0)
        {
            if (!TryParseSize(v.Substring(0, dots), out long a) || !TryParseSize(v.Substring(dots + 2), out long b)) return false;
            MinSize = a; MaxSize = b; return true;
        }
        if (v.StartsWith('>')) { if (!TryParseSize(v.TrimStart('>', '='), out long n)) return false; MinSize = n; return true; }
        if (v.StartsWith('<')) { if (!TryParseSize(v.TrimStart('<', '='), out long n)) return false; MaxSize = n; return true; }
        if (!TryParseSize(v, out long exact)) return false;
        MinSize = exact; MaxSize = exact; return true;
    }

    private bool ParseDate(string v, DateTime now)
    {
        var today = now.Date;
        switch (v.ToLowerInvariant())
        {
            case "today": From = today; return true;
            case "yesterday": From = today.AddDays(-1); To = today; return true;
            case "week": From = today.AddDays(-7); return true;
            case "month": From = today.AddMonths(-1); return true;
            case "year": From = today.AddYears(-1); return true;
        }
        if (v.StartsWith('>') && TryDate(v.TrimStart('>', '='), out var after)) { From = after; return true; }
        if (v.StartsWith('<') && TryDate(v.TrimStart('<', '='), out var before)) { To = before; return true; }
        if (v.Length == 4 && int.TryParse(v, out int year) && year is > 1900 and < 3000) { From = new DateTime(year, 1, 1); To = new DateTime(year + 1, 1, 1); return true; }
        if (TryDate(v, out var day)) { From = day.Date; To = day.Date.AddDays(1); return true; }
        return false;
    }

    /// <summary>Does an entry pass the filters (the words are matched separately, on the lower-case name)?</summary>
    public bool Accepts(ReadOnlySpan<char> lowerName, bool isDir, long size, DateTime modifiedLocal)
    {
        if (FoldersOnly && !isDir) return false;
        if (FilesOnly && isDir) return false;
        if (Extensions.Count > 0)
        {
            int dot = lowerName.LastIndexOf('.');
            if (dot < 0 || !HasExtension(lowerName.Slice(dot + 1))) return false;
        }
        if (MinSize >= 0 && (isDir || size < MinSize)) return false;
        if (MaxSize >= 0 && (isDir || size > MaxSize)) return false;
        if (From != null && modifiedLocal < From) return false;
        if (To != null && modifiedLocal >= To) return false;
        return true;
    }

    private bool HasExtension(ReadOnlySpan<char> ext)
    {
        foreach (var x in Extensions) if (ext.Equals(x, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
