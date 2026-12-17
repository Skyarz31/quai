using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Quai.Core;

namespace Quai.Services;

public readonly record struct SearchHit(string Dir, string Name, bool IsDir, long Size, DateTime Modified);

/// <summary>
/// Index des noms de fichiers d'une arborescence, construit en mémoire sans droits administrateur (énumération parallèle du disque),
/// consultable pendant sa construction. Libéré quand on ferme la recherche : aucune donnée n'est conservée sur le disque.
/// (La lecture directe de la table NTFS / du journal USN exigerait une élévation de droits : voir docs/ARCHITECTURE.md.)
/// </summary>
public sealed class SearchIndex
{
    private const int BlockSize = 1 << 16;
    private struct Entry { public string Lower; public string Name; public int Dir; public bool IsDir; public long Size; public long Ticks; }

    private readonly object _gate = new();
    private Entry[][] _blocks = new Entry[16][];
    private int _count;
    private readonly List<string> _dirs = new();
    public string Root { get; }
    public DateTime Built { get; private set; }
    public bool Complete { get; private set; }
    public int Count { get { lock (_gate) return _count; } }

    public SearchIndex(string root) { Root = root; }

    private void Add(Entry e)
    {
        lock (_gate)
        {
            int b = _count / BlockSize;
            if (b >= _blocks.Length) Array.Resize(ref _blocks, _blocks.Length * 2);
            _blocks[b] ??= new Entry[BlockSize];
            _blocks[b][_count % BlockSize] = e;
            _count++;
        }
    }

    private int AddDir(string dir)
    {
        lock (_gate) { _dirs.Add(dir); return _dirs.Count - 1; }
    }

    /// <summary>Parcourt toute l'arborescence. Les sous-dossiers de premier niveau sont traités en parallèle.</summary>
    public Task BuildAsync(CancellationToken ct, Action<int>? progress = null)
    {
        return Task.Run(() =>
        {
            var top = new List<string>();
            try
            {
                var rootDir = AddDir(Root);
                foreach (var d in Directory.EnumerateDirectories(PathUtil.ToLong(Root), "*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                    top.Add(Clean(d));
                IndexFolderFlat(Root, rootDir);
            }
            catch { }
            int done = 0;
            Parallel.ForEach(top, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2), CancellationToken = ct }, d =>
            {
                try
                {
                    int id = AddDir(d);
                    Add(new Entry { Lower = Path.GetFileName(d).ToLowerInvariant(), Name = Path.GetFileName(d), Dir = 0, IsDir = true });
                    IndexTree(d, ct);
                }
                catch (OperationCanceledException) { throw; }
                catch { }
                progress?.Invoke(Interlocked.Increment(ref done));
            });
            Built = DateTime.UtcNow;
            Complete = true;
        }, ct);
    }

    private static string Clean(string p) => p.StartsWith(@"\\?\") ? p.Substring(4) : p;

    private void IndexFolderFlat(string dir, int dirId)
    {
        var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, RecurseSubdirectories = false };
        foreach (var e in new FileSystemEnumerable<(string Name, bool Dir, long Len, long Ticks)>(PathUtil.ToLong(dir),
            (ref FileSystemEntry fe) => (fe.FileName.ToString(), fe.IsDirectory, fe.IsDirectory ? 0 : fe.Length, fe.LastWriteTimeUtc.UtcTicks), opt))
        {
            if (e.Dir) continue; // les dossiers de premier niveau sont ajoutés par BuildAsync
            Add(new Entry { Lower = e.Name.ToLowerInvariant(), Name = e.Name, Dir = dirId, IsDir = false, Size = e.Len, Ticks = e.Ticks });
        }
    }

    private void IndexTree(string root, CancellationToken ct)
    {
        var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint, RecurseSubdirectories = true, BufferSize = 64 * 1024 };
        string lastDir = "";
        int lastId = -1, n = 0;
        var en = new FileSystemEnumerable<(string Dir, string Name, bool IsDir, long Len, long Ticks)>(PathUtil.ToLong(root),
            (ref FileSystemEntry fe) => (fe.Directory.ToString(), fe.FileName.ToString(), fe.IsDirectory, fe.IsDirectory ? 0 : fe.Length, fe.LastWriteTimeUtc.UtcTicks), opt);
        foreach (var e in en)
        {
            if ((++n & 0x1FFF) == 0) ct.ThrowIfCancellationRequested();
            string dir = Clean(e.Dir);
            if (lastId < 0 || !string.Equals(dir, lastDir, StringComparison.Ordinal)) { lastId = AddDir(dir); lastDir = dir; }
            Add(new Entry { Lower = e.Name.ToLowerInvariant(), Name = e.Name, Dir = lastId, IsDir = e.IsDir, Size = e.Len, Ticks = e.Ticks });
        }
    }

    /// <summary>Tous les mots doivent figurer dans le nom (sans tenir compte de la casse). « * » et « ? » sont des jokers.</summary>
    public List<SearchHit> Search(string query, int max, CancellationToken ct)
    {
        var tokens = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<SearchHit>();
        if (tokens.Length == 0) return result;
        Entry[][] blocks; int count; string[] dirs;
        lock (_gate) { blocks = _blocks; count = _count; dirs = _dirs.ToArray(); }

        var matchers = tokens.Select(t => t.IndexOfAny(new[] { '*', '?' }) >= 0 ? new Func<string, bool>(s => Glob(s, t)) : (s => s.Contains(t, StringComparison.Ordinal))).ToArray();
        var hits = new List<(int Score, Entry E)>();
        for (int i = 0; i < count; i++)
        {
            if ((i & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
            ref var e = ref blocks[i / BlockSize][i % BlockSize];
            bool ok = true;
            foreach (var m in matchers) if (!m(e.Lower)) { ok = false; break; }
            if (!ok) continue;
            int score = e.Lower.StartsWith(tokens[0], StringComparison.Ordinal) ? 0 : 1000;
            score += Math.Min(e.Lower.Length, 500);
            hits.Add((score, e));
            if (hits.Count > 200_000) break;
        }
        hits.Sort((a, b) => a.Score != b.Score ? a.Score.CompareTo(b.Score) : string.CompareOrdinal(a.E.Lower, b.E.Lower));
        foreach (var (_, e) in hits.Take(max))
            result.Add(new SearchHit(e.Dir < dirs.Length ? dirs[e.Dir] : Root, e.Name, e.IsDir, e.Size, e.Ticks == 0 ? default : new DateTime(e.Ticks, DateTimeKind.Utc).ToLocalTime()));
        return result;
    }

    /// <summary>Correspondance joker sur le nom entier avec « * » et « ? » (utilisée aussi par les tests).</summary>
    public static bool Glob(string text, string pattern)
    {
        int t = 0, p = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || pattern[p] == text[t])) { t++; p++; }
            else if (p < pattern.Length && pattern[p] == '*') { star = p++; mark = t; }
            else if (star >= 0) { p = star + 1; t = ++mark; }
            else return false;
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }
}
