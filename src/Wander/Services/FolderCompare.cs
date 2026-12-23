using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Wander.Core;

namespace Wander.Services;

/// <summary>What merging a folder into another one would do, counted before anything is touched. Only names, sizes and dates are read.</summary>
public sealed class FolderCompare
{
    public sealed record Pair(string Name, long SourceSize, long DestSize, DateTime SourceDate, DateTime DestDate)
    {
        /// <summary>Above 0: the file to copy is the newer one.</summary>
        public int Newer => Math.Abs((SourceDate - DestDate).TotalSeconds) <= 2 ? 0 : SourceDate > DestDate ? 1 : -1;
    }

    public int New, Same, Different, OnlyThere;
    public long NewBytes;
    /// <summary>The first differing files, with their path inside the folder.</summary>
    public List<Pair> Pairs { get; } = new();
    public const int Listed = 500;
    public bool Complete;

    public static FolderCompare Run(string source, string dest, CancellationToken ct = default, Action<FolderCompare>? progress = null)
    {
        var r = new FolderCompare();
        long last = Environment.TickCount64;
        var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 };
        var todo = new Stack<string>();
        todo.Push("");
        while (todo.TryPop(out var rel))
        {
            var there = new Dictionary<string, FileSystemInfo>(StringComparer.OrdinalIgnoreCase);
            var d = new DirectoryInfo(PathUtil.ToLong(Path.Combine(dest, rel)));
            if (d.Exists) foreach (var i in d.EnumerateFileSystemInfos("*", opt)) there[i.Name] = i;
            foreach (var i in new DirectoryInfo(PathUtil.ToLong(Path.Combine(source, rel))).EnumerateFileSystemInfos("*", opt))
            {
                ct.ThrowIfCancellationRequested();
                there.Remove(i.Name, out var o);
                string name = rel.Length == 0 ? i.Name : rel + "\\" + i.Name;
                if (i is FileInfo f)
                {
                    if (o is not FileInfo g) { r.New++; r.NewBytes += f.Length; }
                    else if (f.Length == g.Length && Math.Abs((f.LastWriteTimeUtc - g.LastWriteTimeUtc).TotalSeconds) <= 2) r.Same++;
                    else
                    {
                        r.Different++;
                        if (r.Pairs.Count < Listed) r.Pairs.Add(new Pair(name, f.Length, g.Length, f.LastWriteTime, g.LastWriteTime));
                    }
                }
                else if ((i.Attributes & FileAttributes.ReparsePoint) == 0 || i.LinkTarget == null) todo.Push(name);
                if (progress != null && Environment.TickCount64 - last > 150) { last = Environment.TickCount64; progress(r); }
            }
            foreach (var i in there.Values)
            {
                if (i is FileInfo) { r.OnlyThere++; continue; }
                if ((i.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                foreach (var _ in Directory.EnumerateFiles(i.FullName, "*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint, RecurseSubdirectories = true }))
                {
                    ct.ThrowIfCancellationRequested();
                    r.OnlyThere++;
                }
            }
        }
        r.Complete = true;
        return r;
    }
}
