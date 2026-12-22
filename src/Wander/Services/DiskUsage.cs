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
        var largest = new List<BigFile>();
        var candidates = new List<(long, string)>();
        long files = 0;
        object gate = new();

        void Visit(DuNode n)
        {
            ct.ThrowIfCancellationRequested();
            var subdirs = new List<string>();
            var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, RecurseSubdirectories = false, BufferSize = 64 * 1024 };
            var en = new FileSystemEnumerable<(string Name, bool Dir, bool Reparse, long Len, long Ticks)>(PathUtil.ToLong(n.Path),
                (ref FileSystemEntry e) => (e.FileName.ToString(), e.IsDirectory, (e.Attributes & FileAttributes.ReparsePoint) != 0, e.IsDirectory ? 0 : e.Length, e.LastWriteTimeUtc.UtcTicks), opt);
            var local = new List<BigFile>();
            foreach (var e in en)
            {
                if (e.Dir) { if (!e.Reparse) subdirs.Add(e.Name); continue; }
                n.OwnSize += e.Len; n.OwnFiles++;
                string full = Path.Combine(n.Path, e.Name);
                if (e.Len >= MinDuplicateSize) lock (gate) candidates.Add((e.Len, full));
                if (local.Count < TopFiles || e.Len > local[^1].Size)
                {
                    local.Add(new BigFile(full, e.Len, new DateTime(e.Ticks, DateTimeKind.Utc).ToLocalTime()));
                    if (local.Count > TopFiles * 2) { local.Sort((a, b) => b.Size.CompareTo(a.Size)); local.RemoveRange(TopFiles, local.Count - TopFiles); }
                }
            }
            lock (gate)
            {
                largest.AddRange(local);
                if (largest.Count > TopFiles * 4) { largest.Sort((a, b) => b.Size.CompareTo(a.Size)); largest.RemoveRange(TopFiles, largest.Count - TopFiles); }
            }
            long f = Interlocked.Add(ref files, n.OwnFiles);
            progress?.Invoke(f);
            n.Size = n.OwnSize; n.Files = n.OwnFiles;
            var kids = subdirs.Select(s => new DuNode { Name = s, Path = Path.Combine(n.Path, s), Parent = n }).ToList();
            if (n.Parent == null)
                Parallel.ForEach(kids, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2), CancellationToken = ct }, k => Safe(k));
            else foreach (var k in kids) Safe(k);
            foreach (var k in kids) { n.Children.Add(k); n.Size += k.Size; n.Files += k.Files; }
            n.Children.Sort((a, b) => b.Size.CompareTo(a.Size));
        }

        void Safe(DuNode k)
        {
            try { Visit(k); }
            catch (OperationCanceledException) { throw; }
            catch { /* unreadable folder: counted as empty */ }
        }

        Visit(node);
        largest.Sort((a, b) => b.Size.CompareTo(a.Size));
        if (largest.Count > TopFiles) largest.RemoveRange(TopFiles, largest.Count - TopFiles);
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
        foreach (var sizeGroup in bySize)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke(++done, bySize.Count);
            var heads = new Dictionary<string, List<string>>();
            foreach (var (_, path) in sizeGroup)
            {
                string? h = Hash(path, 64 * 1024, ct);
                if (h == null) continue;
                if (!heads.TryGetValue(h, out var l)) heads[h] = l = new();
                l.Add(path);
            }
            foreach (var headGroup in heads.Values.Where(l => l.Count > 1))
            {
                var full = new Dictionary<string, List<string>>();
                foreach (var path in headGroup)
                {
                    string? h = Hash(path, long.MaxValue, ct);
                    if (h == null) continue;
                    if (!full.TryGetValue(h, out var l)) full[h] = l = new();
                    l.Add(path);
                }
                foreach (var g in full.Values.Where(l => l.Count > 1)) result.Add(new DuplicateGroup(sizeGroup.Key, g));
            }
        }
        result.Sort((a, b) => b.Wasted.CompareTo(a.Wasted));
        return result;
    }

    private static string? Hash(string path, long limit, CancellationToken ct)
    {
        try { return FileHash.Sha256(path, limit, ct); }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }
}
