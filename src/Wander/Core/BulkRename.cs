using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Wander.Core;

public sealed class BulkRenameOptions
{
    public string Find { get; set; } = "";
    public string Replace { get; set; } = "";
    public bool UseRegex { get; set; }
    public bool CaseSensitive { get; set; }
    /// <summary>Optional pattern: {name} original name, {n} counter (or {n:3} on 3 digits), {date} modification date, {parent} folder.</summary>
    public string Mask { get; set; } = "";
    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";
    public int Start { get; set; } = 1;
    public int Step { get; set; } = 1;
    public string CaseMode { get; set; } = "none";   // none | lower | upper | title | sentence
    public string ExtMode { get; set; } = "keep";    // keep | lower | upper
    public bool TrimSpaces { get; set; }
}

public sealed record RenameEntry(string Dir, string OldName, bool IsDir, DateTime Modified);
public sealed record RenamePlan(RenameEntry Entry, string NewName, string? Problem);

/// <summary>Pure computation of the bulk rename (does not touch the disk, except to detect collisions).</summary>
public static class BulkRename
{
    private static readonly Regex Token = new(@"\{(name|n|date|parent|ext)(?::(\d+))?\}", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static List<RenamePlan> Plan(IReadOnlyList<RenameEntry> items, BulkRenameOptions o, bool checkDisk = true)
    {
        Regex? rx = null;
        string? rxError = null;
        if (o.Find.Length > 0)
        {
            try { rx = new Regex(o.UseRegex ? o.Find : Regex.Escape(o.Find), o.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase); }
            catch (ArgumentException ex) { rxError = Tr("Invalid regular expression: {0}", ex.Message); }
        }
        var result = new List<RenamePlan>();
        int counter = o.Start;
        foreach (var e in items)
        {
            string stem = e.IsDir ? e.OldName : Path.GetFileNameWithoutExtension(e.OldName);
            string ext = e.IsDir ? "" : Path.GetExtension(e.OldName);
            if (e.OldName.StartsWith('.') && ext == e.OldName) { stem = e.OldName; ext = ""; } // ".gitignore": no extension

            if (rx != null)
            {
                try { stem = rx.Replace(stem, o.UseRegex ? o.Replace : o.Replace.Replace("$", "$$")); } catch (Exception) { }
            }
            stem = ApplyCase(stem, o.CaseMode);
            if (o.Mask.Length > 0)
            {
                string baseStem = stem;
                stem = Token.Replace(o.Mask, m =>
                {
                    switch (m.Groups[1].Value.ToLowerInvariant())
                    {
                        case "name": return baseStem;
                        case "ext": return ext.TrimStart('.');
                        case "date": return e.Modified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        case "parent": return Path.GetFileName(e.Dir.TrimEnd('\\'));
                        default:
                            int pad = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
                            return counter.ToString(CultureInfo.InvariantCulture).PadLeft(pad, '0');
                    }
                });
            }
            stem = o.Prefix + stem + o.Suffix;
            if (o.TrimSpaces) stem = Regex.Replace(stem.Trim(), @"\s{2,}", " ");
            ext = o.ExtMode switch { "lower" => ext.ToLowerInvariant(), "upper" => ext.ToUpperInvariant(), _ => ext };
            counter += o.Step;
            string name = stem + ext;
            string? problem = rxError ?? PathUtil.ValidateName(name);
            result.Add(new RenamePlan(e, name, problem));
        }

        // collisions: among themselves (case-insensitive) and with existing items that are not being renamed
        var moving = new HashSet<string>(items.Select(i => Path.Combine(i.Dir, i.OldName)), StringComparer.OrdinalIgnoreCase);
        var groups = result.Where(p => p.Problem == null && p.NewName != p.Entry.OldName)
                           .GroupBy(p => Path.Combine(p.Entry.Dir, p.NewName), StringComparer.OrdinalIgnoreCase);
        var dupes = groups.Where(g => g.Count() > 1).SelectMany(g => g).ToHashSet();
        for (int i = 0; i < result.Count; i++)
        {
            var p = result[i];
            if (p.Problem != null || p.NewName == p.Entry.OldName) continue;
            string full = Path.Combine(p.Entry.Dir, p.NewName);
            if (dupes.Contains(p)) result[i] = p with { Problem = Tr("Two items would get the same name") };
            else if (checkDisk && !moving.Contains(full) && PathUtil.Exists(full)) result[i] = p with { Problem = Tr("An item already has this name") };
        }
        return result;
    }

    public static string ApplyCase(string s, string mode) => mode switch
    {
        "lower" => s.ToLower(CultureInfo.CurrentCulture),
        "upper" => s.ToUpper(CultureInfo.CurrentCulture),
        "title" => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(s.ToLower(CultureInfo.CurrentCulture)),
        "sentence" => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s.Substring(1).ToLower(CultureInfo.CurrentCulture),
        _ => s,
    };

    /// <summary>
    /// Applies the plan in two steps (temporary name, then final name) so that swaps and chains (a→b, b→c) do not trip over each other.
    /// If anything fails along the way, everything done so far is undone. Returns the (old path, new path) pairs that succeeded.
    /// </summary>
    public static List<(string From, string To)> Apply(IEnumerable<RenamePlan> plan, out string? error)
    {
        error = null;
        var todo = plan.Where(p => p.Problem == null && p.NewName != p.Entry.OldName).ToList();
        var stage1 = new List<(string Orig, string Temp, string Final)>();
        try
        {
            foreach (var p in todo)
            {
                string orig = Path.Combine(p.Entry.Dir, p.Entry.OldName);
                string temp = Path.Combine(p.Entry.Dir, ".wander-" + Guid.NewGuid().ToString("N").Substring(0, 10));
                Move(orig, temp, p.Entry.IsDir);
                stage1.Add((orig, temp, Path.Combine(p.Entry.Dir, p.NewName)));
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            foreach (var s in stage1) { try { Move(s.Temp, s.Orig, Directory.Exists(PathUtil.ToLong(s.Temp))); } catch { } }
            return new();
        }
        var done = new List<(string, string)>();
        foreach (var s in stage1)
        {
            try { Move(s.Temp, s.Final, Directory.Exists(PathUtil.ToLong(s.Temp))); done.Add((s.Orig, s.Final)); }
            catch (Exception ex)
            {
                error = ex.Message;
                try { Move(s.Temp, s.Orig, Directory.Exists(PathUtil.ToLong(s.Temp))); } catch { }
            }
        }
        return done;
    }

    private static void Move(string from, string to, bool isDir)
    {
        if (isDir) Directory.Move(PathUtil.ToLong(from), PathUtil.ToLong(to));
        else File.Move(PathUtil.ToLong(from), PathUtil.ToLong(to));
    }
}
