using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Quai.Core;

public sealed class BulkRenameOptions
{
    public string Find { get; set; } = "";
    public string Replace { get; set; } = "";
    public bool UseRegex { get; set; }
    public bool CaseSensitive { get; set; }
    /// <summary>Modèle optionnel : {name} nom d'origine, {n} compteur (ou {n:3} sur 3 chiffres), {date} date de modification, {parent} dossier.</summary>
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

/// <summary>Calcul pur (sans toucher au disque, sauf pour détecter les collisions) du renommage en masse.</summary>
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
            catch (ArgumentException ex) { rxError = "Expression régulière invalide : " + ex.Message; }
        }
        var result = new List<RenamePlan>();
        int counter = o.Start;
        foreach (var e in items)
        {
            string stem = e.IsDir ? e.OldName : Path.GetFileNameWithoutExtension(e.OldName);
            string ext = e.IsDir ? "" : Path.GetExtension(e.OldName);
            if (e.OldName.StartsWith('.') && ext == e.OldName) { stem = e.OldName; ext = ""; } // « .gitignore » : pas d'extension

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

        // collisions : entre elles (sans tenir compte de la casse) et avec les éléments existants qui ne sont pas renommés
        var moving = new HashSet<string>(items.Select(i => Path.Combine(i.Dir, i.OldName)), StringComparer.OrdinalIgnoreCase);
        var groups = result.Where(p => p.Problem == null && p.NewName != p.Entry.OldName)
                           .GroupBy(p => Path.Combine(p.Entry.Dir, p.NewName), StringComparer.OrdinalIgnoreCase);
        var dupes = groups.Where(g => g.Count() > 1).SelectMany(g => g).ToHashSet();
        for (int i = 0; i < result.Count; i++)
        {
            var p = result[i];
            if (p.Problem != null || p.NewName == p.Entry.OldName) continue;
            string full = Path.Combine(p.Entry.Dir, p.NewName);
            if (dupes.Contains(p)) result[i] = p with { Problem = "Deux éléments auraient le même nom" };
            else if (checkDisk && !moving.Contains(full) && PathUtil.Exists(full)) result[i] = p with { Problem = "Un élément porte déjà ce nom" };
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
    /// Applique le plan en deux temps (nom temporaire puis nom final) pour que les permutations et chaînes (a→b, b→c) ne se marchent pas dessus.
    /// En cas d'échec en cours de route, tout ce qui a été fait est annulé. Retourne les paires (ancien chemin, nouveau chemin) réussies.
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
                string temp = Path.Combine(p.Entry.Dir, ".quai-" + Guid.NewGuid().ToString("N").Substring(0, 10));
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
