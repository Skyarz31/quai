using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Wander.Core;

namespace Wander.Services;

/// <summary>A folder in the usage tree. Sizes include everything below it; symbolic links and junctions are not followed.</summary>
public sealed class DuNode
{
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public DuNode? Parent { get; init; }
    public long Size;          // whole subtree
    public long OwnSize;       // files directly inside this folder
    public int OwnFiles;
    public long Files;         // files in the whole subtree
    public List<DuNode> Children { get; } = new();
}

public sealed record BigFile(string Path, long Size, DateTime Modified);
public sealed record DuplicateGroup(long Size, List<string> Paths)
{
    public long Wasted => Size * (Paths.Count - 1);
}

public sealed class DiskUsageResult
{
    public DuNode Root { get; init; } = null!;
    public List<BigFile> Largest { get; init; } = new();
    /// <summary>Files of at least <see cref="DiskUsage.MinDuplicateSize"/>, kept to look for duplicates afterwards.</summary>
    internal List<(long Size, string Path)> Candidates { get; init; } = new();
    public long Files { get; set; }
}

/// <summary>Scans a folder tree once and answers: which folders are big, which files are the largest, which files are duplicated.</summary>
public static class DiskUsage
{
    public const long MinDuplicateSize = 64 * 1024;
    public const int TopFiles = 200;

    public static Task<DiskUsageResult> ScanAsync(string root, CancellationToken ct, Action<long>? progress = null)
        => Task.Run(() => Scan(root, ct, progress), ct);

    public static DiskUsageResult Scan(string root, CancellationToken ct, Action<long>? progress = null)
    {
        root = Path.TrimEndingDirectorySeparator(root) + (root.EndsWith(':') ? "\\" : "");
        var node = new DuNode { Name = PathUtil.DisplayTitle(root), Path = root };
        var candidates = new List<(long, string)>();
        var top = new PriorityQueue<(string Path, long Size, long Ticks), long>();      // the smallest of the largest files comes out first
        var nodes = new List<DuNode>();                                                 // a folder always comes before those below it
        long files = 0, floor = -1, lastReport = 0;
        object gate = new();
        var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, RecurseSubdirectories = false, BufferSize = 64 * 1024 };

        void Read(DuNode n, Action<List<DuNode>> add)
        {
            lock (gate) nodes.Add(n);
            long size = 0, limit = Volatile.Read(ref floor); int count = 0;
            List<DuNode>? kids = null;
            List<(string Path, long Size, long Ticks)>? kept = null;
            try
            {
                // only the files that may matter get a name: the others are just counted
                foreach (var e in new FileSystemEnumerable<(string? Name, bool Dir, long Len, long Ticks)>(PathUtil.ToLong(n.Path), (ref FileSystemEntry e) =>
                {
                    if (e.IsDirectory) return ((e.Attributes & FileAttributes.ReparsePoint) != 0 ? null : e.FileName.ToString(), true, 0, 0);
                    long len = e.Length;
                    return len >= MinDuplicateSize || len > limit ? (e.FileName.ToString(), false, len, e.LastWriteTimeUtc.UtcTicks) : (null, false, len, 0);
                }, opt))
                {
                    if (e.Dir) { if (e.Name != null) (kids ??= new()).Add(new DuNode { Name = e.Name, Path = Path.Combine(n.Path, e.Name), Parent = n }); continue; }
                    size += e.Len; count++;
                    if (e.Name != null) (kept ??= new()).Add((Path.Combine(n.Path, e.Name), e.Len, e.Ticks));
                }
            }
            catch (Exception ex) when (n.Parent != null && ex is not OperationCanceledException) { return; /* unreadable folder: counted as empty */ }
            n.OwnSize = size; n.OwnFiles = count;
            if (kids != null) n.Children.AddRange(kids);
            if (kept != null)
                lock (gate)
                    foreach (var f in kept)
                    {
                        if (f.Size >= MinDuplicateSize) candidates.Add((f.Size, f.Path));
                        if (top.Count < TopFiles) top.Enqueue(f, f.Size);
                        else if (f.Size > top.Peek().Size) top.EnqueueDequeue(f, f.Size);
                        if (top.Count == TopFiles) Volatile.Write(ref floor, top.Peek().Size);
                    }
            long total = Interlocked.Add(ref files, count), now = Environment.TickCount64, last = Volatile.Read(ref lastReport);
            if (progress != null && now - last >= 30 && Interlocked.CompareExchange(ref lastReport, now, last) == last) progress(total);
            if (kids != null) add(kids);
        }

        TreeWalk.Run<DuNode>(node, Read, TreeWalk.WorkersFor(root), ct);
        progress?.Invoke(files);

        for (int i = nodes.Count - 1; i >= 0; i--)      // from the deepest up
        {
            var n = nodes[i];
            n.Size += n.OwnSize; n.Files += n.OwnFiles;
            if (n.Children.Count > 1) n.Children.Sort((a, b) => b.Size.CompareTo(a.Size));
            if (n.Parent != null) { n.Parent.Size += n.Size; n.Parent.Files += n.Files; }
        }
        var largest = top.UnorderedItems.Select(x => new BigFile(x.Element.Path, x.Element.Size, new DateTime(x.Element.Ticks, DateTimeKind.Utc).ToLocalTime()))
            .OrderByDescending(f => f.Size).ToList();
        return new DiskUsageResult { Root = node, Largest = largest, Candidates = candidates, Files = files };
    }

    /// <summary>
    /// Files with the same size are compared on their first 64 KB, then entirely (SHA-256). Only files that are
    /// byte-identical end up in a group, so "wasted space" is exact.
    /// </summary>
    public static List<DuplicateGroup> FindDuplicates(DiskUsageResult scan, CancellationToken ct, Action<int, int>? progress = null)
    {
        var bySize = scan.Candidates.GroupBy(c => c.Size).Where(g => g.Count() > 1).ToList();
        var result = new List<DuplicateGroup>();
        int done = 0;
        // Several files at once: the work is mostly the hashing. A hard disk reads one file at a time.
        var several = new ParallelOptions { MaxDegreeOfParallelism = FastCopy.IsSolidState(scan.Root.Path) ? Math.Clamp(Environment.ProcessorCount, 2, 16) : 1, CancellationToken = ct };

        IEnumerable<List<string>> SameHash(List<string> paths, long limit)
        {
            var hashes = new string?[paths.Count];
            Parallel.For(0, paths.Count, several, i => hashes[i] = Hash(paths[i], limit, ct));
            return paths.Zip(hashes).Where(x => x.Second != null).GroupBy(x => x.Second, x => x.First).Select(g => g.ToList()).Where(l => l.Count > 1);
        }

        Parallel.ForEach(bySize, several, sizeGroup =>
        {
            lock (result) progress?.Invoke(++done, bySize.Count);
            foreach (var headGroup in SameHash(sizeGroup.Select(c => c.Path).ToList(), 64 * 1024))
                foreach (var g in SameHash(headGroup, long.MaxValue))
                    lock (result) result.Add(new DuplicateGroup(sizeGroup.Key, g));
        });
        result.Sort((a, b) => b.Wasted.CompareTo(a.Wasted));
        return result;
    }

    private static string? Hash(string path, long limit, CancellationToken ct)
    {
        try { return CloudSync.IsOnlineOnly(path) ? null : FileHash.Sha256(path, limit, ct); }      // only online: takes no room here, and is not downloaded
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }
}
