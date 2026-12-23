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
    /// <summary>A name already taken gets a number, "name (2)", instead of blocking the whole renaming.</summary>
    public bool NumberTaken { get; set; }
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

        if (o.NumberTaken) Number(result, items, checkDisk);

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

    /// <summary>The first item that asks for a name has it, unless something outside the selection holds it; the others get "name (2)", "name (3)"…</summary>
    private static void Number(List<RenamePlan> plan, IReadOnlyList<RenameEntry> items, bool checkDisk)
    {
        var leaving = new HashSet<string>(items.Select(i => Path.Combine(i.Dir, i.OldName)), StringComparer.OrdinalIgnoreCase);
        // those that keep their name first: nobody may take it
        var used = new HashSet<string>(plan.Where(p => p.Problem != null || p.NewName == p.Entry.OldName).Select(p => Path.Combine(p.Entry.Dir, p.Entry.OldName)), StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < plan.Count; i++)
        {
            var p = plan[i];
            if (p.Problem != null || p.NewName == p.Entry.OldName) continue;
            string stem = p.Entry.IsDir ? p.NewName : Path.GetFileNameWithoutExtension(p.NewName), ext = p.Entry.IsDir ? "" : Path.GetExtension(p.NewName), name = p.NewName;
            for (int n = 2; ; n++)
            {
                string full = Path.Combine(p.Entry.Dir, name);
                if (!used.Contains(full) && (leaving.Contains(full) || !checkDisk || !PathUtil.Exists(full))) { used.Add(full); break; }
                name = $"{stem} ({n}){ext}";
            }
            if (name != p.NewName) plan[i] = p with { NewName = name, Problem = PathUtil.ValidateName(name) };
        }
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
    /// Applies the plan. Each item goes straight to its new name, in an order that frees every name before it is needed (b→c, then a→b), so that a
    /// program or a PC that stops in the middle leaves only old names and new names. Only a swap (a→b and b→a) needs a temporary name, for one item,
    /// and that name still contains the old one. If anything fails, what was done is undone. Returns the (old path, new path) pairs in effect.
    /// </summary>
    public static List<(string From, string To)> Apply(IEnumerable<RenamePlan> plan, out string? error)
    {
        error = null;
        var todo = plan.Where(p => p.Problem == null && p.NewName != p.Entry.OldName)
            .Select(p => new Item(Path.Combine(p.Entry.Dir, p.Entry.OldName), Path.Combine(p.Entry.Dir, p.NewName), p.Entry.IsDir)).ToList();
        var byOld = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in todo) byOld[i.From] = i;
        var steps = new List<(string From, string To, bool IsDir)>();         // everything done to the disk, to undo it in reverse
        var parked = new Stack<Item>();
        try
        {
            foreach (var first in todo)
            {
                // follow who holds the wanted name, then rename from the end of that chain back to the start
                var chain = new Stack<Item>();
                for (var i = first; !i.Done;)
                {
                    chain.Push(i); i.Done = true;
                    if (!byOld.TryGetValue(i.To, out var holder) || ReferenceEquals(holder, i)) break;
                    if (holder.Done)
                    {
                        if (chain.Contains(holder))       // a circle: this one waits under another name
                        {
                            string temp = TempName(holder.From);
                            Step(holder.From, temp, holder.IsDir);
                            holder.Now = temp; parked.Push(holder);
                        }
                        break;
                    }
                    i = holder;
                }
                while (chain.Count > 0) { var i = chain.Pop(); if (i.Now == i.From) Step(i.From, i.To, i.IsDir); }
                while (parked.Count > 0) { var i = parked.Pop(); Step(i.Now, i.To, i.IsDir); }
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            for (int n = steps.Count - 1; n >= 0; n--)
            {
                try { Move(steps[n].To, steps[n].From, steps[n].IsDir); steps.RemoveAt(n); }
                catch { /* stays under its new name: still in the list, so it can be undone later */ }
            }
            return steps.Where(s => byOld.ContainsKey(s.From)).Select(s => (s.From, s.To)).ToList();
        }
        return todo.Select(i => (i.From, i.To)).ToList();

        void Step(string from, string to, bool isDir) { Move(from, to, isDir); steps.Add((from, to, isDir)); }
    }

    private sealed class Item
    {
        public Item(string from, string to, bool isDir) { From = Now = from; To = to; IsDir = isDir; }
        public readonly string From, To;
        public readonly bool IsDir;
        public string Now;
        public bool Done;
    }

    private static string TempName(string path)
    {
        string name = Path.GetFileName(path);
        return Path.Combine(Path.GetDirectoryName(path)!, (name.Length > 235 ? name.Substring(0, 235) : name) + ".wander-" + Guid.NewGuid().ToString("N").Substring(0, 8));
    }

    private static void Move(string from, string to, bool isDir)
    {
        if (isDir) PathUtil.MoveDir(PathUtil.ToLong(from), PathUtil.ToLong(to));
        else File.Move(PathUtil.ToLong(from), PathUtil.ToLong(to));
    }
}
