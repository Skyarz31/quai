using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// What is needed so that two folders hold the same files: each file missing on one side, or older there, is copied from the other. Nothing is
/// ever deleted: a file that exists on one side only may be new here or deleted there, and only the user knows. Read only: the copies are made by the queue.
/// </summary>
public sealed class FolderSync
{
    public sealed record Item(string Name, long Size, bool Replaces);

    /// <summary>From the first folder to the second, and back. Names are relative to the folder.</summary>
    public List<Item> There { get; } = new();
    public List<Item> Back { get; } = new();
    /// <summary>Same date but another size, or a file on one side and a folder on the other: left alone.</summary>
    public List<string> Unclear { get; } = new();
    public int Same { get; private set; }
    /// <summary>Folders that could not be read.</summary>
    public List<string> Unread { get; } = new();

    public static FolderSync Compare(string a, string b, CancellationToken ct = default, Action<int>? seen = null)
    {
        var r = new FolderSync();
        var todo = new Stack<(string Rel, bool InA, bool InB)>();
        todo.Push(("", true, true));
        int n = 0;
        while (todo.TryPop(out var d))
        {
            ct.ThrowIfCancellationRequested();
            var x = d.InA ? Read(a, d.Rel) : new(); var y = d.InB ? Read(b, d.Rel) : new();
            if (x == null || y == null) { r.Unread.Add(d.Rel.Length == 0 ? (x == null ? a : b) : d.Rel); continue; }      // one side unknown: nothing can be said of the other
            foreach (string name in x.Keys.Union(y.Keys, StringComparer.OrdinalIgnoreCase))
            {
                if (++n % 500 == 0) { seen?.Invoke(n); ct.ThrowIfCancellationRequested(); }
                x.TryGetValue(name, out var i); y.TryGetValue(name, out var j);
                string rel = d.Rel.Length == 0 ? name : d.Rel + "\\" + name;
                if ((i ?? j) is DirectoryInfo && (i == null || j == null || i is DirectoryInfo && j is DirectoryInfo)) { todo.Push((rel, i != null, j != null)); continue; }
                var f = i as FileInfo; var g = j as FileInfo;
                if (i != null && f == null || j != null && g == null) { r.Unclear.Add(rel); continue; }
                if (g == null) { r.There.Add(new Item(rel, f!.Length, false)); continue; }
                if (f == null) { r.Back.Add(new Item(rel, g.Length, false)); continue; }
                double later = (f.LastWriteTimeUtc - g.LastWriteTimeUtc).TotalSeconds;
                if (Math.Abs(later) <= 2) { if (f.Length == g.Length) r.Same++; else r.Unclear.Add(rel); }      // some disks keep the time to two seconds
                else if (later > 0) r.There.Add(new Item(rel, f.Length, true));
                else r.Back.Add(new Item(rel, g.Length, true));
            }
        }
        return r;
    }

    /// <summary>Links are not followed: what they lead to belongs elsewhere.</summary>
    private static Dictionary<string, FileSystemInfo>? Read(string root, string rel)
    {
        try
        {
            return new DirectoryInfo(PathUtil.ToLong(Path.Combine(root, rel))).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 })
                .Where(i => (i.Attributes & FileAttributes.ReparsePoint) == 0 || i.LinkTarget == null).ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    public static IEnumerable<OperationJob> Jobs(string a, string b, IReadOnlyCollection<Item> there, IReadOnlyCollection<Item> back)
    {
        if (there.Count > 0) yield return OperationJob.CopySome(a, there.Select(i => Path.Combine(a, i.Name)), b);
        if (back.Count > 0) yield return OperationJob.CopySome(b, back.Select(i => Path.Combine(b, i.Name)), a);
    }
}
