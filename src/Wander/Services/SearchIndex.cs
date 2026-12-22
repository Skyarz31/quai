using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wander.Core;

namespace Wander.Services;

public readonly record struct SearchHit(string Dir, string Name, bool IsDir, long Size, DateTime Modified, string? Snippet = null);

/// <summary>
/// Index of the file names of a tree, built in memory without administrator rights (parallel disk enumeration),
/// searchable while it is being built. Released when the search is closed: no data is kept on disk.
/// (Reading the NTFS table / USN journal directly would require elevation: see docs/ARCHITECTURE.md.)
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

    private void AddRange(List<Entry> batch)
    {
        if (batch.Count == 0) return;
        lock (_gate)
        {
            foreach (var e in batch)
            {
                int b = _count / BlockSize;
                if (b >= _blocks.Length) Array.Resize(ref _blocks, _blocks.Length * 2);
                _blocks[b] ??= new Entry[BlockSize];
                _blocks[b][_count % BlockSize] = e;
                _count++;
            }
        }
        batch.Clear();
    }

    /// <summary>
    /// Walks the whole tree with a pool of workers sharing one queue of folders: a single huge folder no longer leaves the other
    /// threads idle, and the disk always has several requests in flight (what makes SSDs and network drives fast).
    /// </summary>
    public Task BuildAsync(CancellationToken ct, Action<int>? progress = null)
    {
        return Task.Run(() =>
        {
            var work = new System.Collections.Concurrent.ConcurrentQueue<(string Path, int Id)>();
            long pending = 0; int foldersDone = 0;
            int rootId = AddDir(Clean(Root));
            Interlocked.Increment(ref pending);
            work.Enqueue((Root, rootId));

            void Worker()
            {
                var batch = new List<Entry>(512);
                var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, RecurseSubdirectories = false, BufferSize = 64 * 1024 };
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!work.TryDequeue(out var item))
                    {
                        if (Interlocked.Read(ref pending) == 0) return;
                        Thread.Sleep(1);
                        continue;
                    }
                    try
                    {
                        foreach (var e in new FileSystemEnumerable<(string Name, bool Dir, bool Link, long Len, long Ticks)>(PathUtil.ToLong(item.Path),
                            (ref FileSystemEntry fe) => (fe.FileName.ToString(), fe.IsDirectory, (fe.Attributes & FileAttributes.ReparsePoint) != 0, fe.IsDirectory ? 0 : fe.Length, fe.LastWriteTimeUtc.UtcTicks), opt))
                        {
                            batch.Add(new Entry { Lower = e.Name.ToLowerInvariant(), Name = e.Name, Dir = item.Id, IsDir = e.Dir, Size = e.Len, Ticks = e.Ticks });
                            if (e.Dir && !e.Link)             // links are listed but never followed (no loops, no duplicates)
                            {
                                string full = Path.Combine(item.Path, e.Name);
                                Interlocked.Increment(ref pending);
                                work.Enqueue((full, AddDir(Clean(full))));
                            }
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch { /* unreadable folder: skipped */ }
                    finally
                    {
                        AddRange(batch);
                        Interlocked.Decrement(ref pending);
                        progress?.Invoke(Interlocked.Increment(ref foldersDone));
                    }
                }
            }

            int workers = Math.Clamp(Environment.ProcessorCount * 2, 4, 16);
            var tasks = Enumerable.Range(0, workers).Select(_ => Task.Factory.StartNew(Worker, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            Task.WaitAll(tasks);
            Built = DateTime.UtcNow;
            Complete = true;
        }, ct);
    }

    private static string Clean(string p) => p.StartsWith(@"\\?\") ? p.Substring(4) : p;

    /// <summary>Convenience overload: parses the text of the search box.</summary>
    public List<SearchHit> Search(string query, int max, CancellationToken ct) => Search(SearchQuery.Parse(query), max, ct);

    /// <summary>Names matching every word (case-insensitive, <c>*</c> and <c>?</c> are wildcards) and every filter of the query.</summary>
    public List<SearchHit> Search(SearchQuery query, int max, CancellationToken ct)
    {
        var result = new List<SearchHit>();
        if (query.Words.Count == 0 && !query.HasFilters) return result;
        var hits = new List<(int Score, Entry E)>();
        foreach (var e in Candidates(query, ct))
        {
            int score = query.Words.Count > 0 && e.Lower.StartsWith(query.Words[0], StringComparison.Ordinal) ? 0 : 1000;
            score += Math.Min(e.Lower.Length, 500);
            hits.Add((score, e));
            if (hits.Count > 200_000) break;
        }
        hits.Sort((a, b) => a.Score != b.Score ? a.Score.CompareTo(b.Score) : string.CompareOrdinal(a.E.Lower, b.E.Lower));
        string[] dirs; lock (_gate) dirs = _dirs.ToArray();
        foreach (var (_, e) in hits.Take(max)) result.Add(ToHit(e, dirs));
        return result;
    }

    private SearchHit ToHit(Entry e, string[] dirs, string? snippet = null) =>
        new(e.Dir < dirs.Length ? dirs[e.Dir] : Root, e.Name, e.IsDir, e.Size, e.Ticks == 0 ? default : new DateTime(e.Ticks, DateTimeKind.Utc).ToLocalTime(), snippet);

    private IEnumerable<Entry> Candidates(SearchQuery query, CancellationToken ct)
    {
        Entry[][] blocks; int count;
        lock (_gate) { blocks = _blocks; count = _count; }
        var matchers = query.Words.Select(t => t.IndexOfAny(new[] { '*', '?' }) >= 0 ? new Func<string, bool>(s => Glob(s, t)) : (s => s.Contains(t, StringComparison.Ordinal))).ToArray();
        for (int i = 0; i < count; i++)
        {
            if ((i & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
            var e = blocks[i / BlockSize][i % BlockSize];
            bool ok = true;
            foreach (var m in matchers) if (!m(e.Lower)) { ok = false; break; }
            if (!ok) continue;
            if (query.HasFilters && !query.Accepts(e.Lower, e.IsDir, e.Size, e.Ticks == 0 ? default : new DateTime(e.Ticks, DateTimeKind.Utc).ToLocalTime())) continue;
            yield return e;
        }
    }

    private static readonly HashSet<string> TextExt = new(StringComparer.OrdinalIgnoreCase)
    {
        "txt", "md", "log", "csv", "tsv", "json", "xml", "yml", "yaml", "toml", "ini", "cfg", "conf", "html", "htm", "css", "js", "ts", "tsx", "jsx",
        "cs", "csproj", "sln", "py", "java", "kt", "c", "h", "cpp", "hpp", "go", "rs", "php", "rb", "sh", "ps1", "bat", "cmd", "sql", "svg", "tex", "srt", "lua", "gradle", "properties", "env", "gitignore",
    };
    public const long MaxContentSize = 5 * 1024 * 1024;

    /// <summary>
    /// Looks for <see cref="SearchQuery.Content"/> inside the text files that pass the other criteria of the query (known text extensions, up to 5 MB).
    /// Results are reported as they are found, with the matching line.
    /// </summary>
    public void SearchContent(SearchQuery query, int max, CancellationToken ct, Action<SearchHit> report)
    {
        string needle = query.Content!;
        string[] dirs; lock (_gate) dirs = _dirs.ToArray();
        int found = 0;
        Parallel.ForEach(Candidates(query, ct).Where(e => !e.IsDir && e.Size <= MaxContentSize && TextExt.Contains(Path.GetExtension(e.Name).TrimStart('.'))),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2), CancellationToken = ct }, (e, state) =>
        {
            string path = Path.Combine(e.Dir < dirs.Length ? dirs[e.Dir] : Root, e.Name);
            string? line = FindInFile(path, needle, ct);
            if (line == null) return;
            report(ToHit(e, dirs, line));
            if (Interlocked.Increment(ref found) >= max) state.Stop();
        });
    }

    /// <summary>First line of the file containing the text (trimmed to 160 characters, prefixed by its line number), or null.</summary>
    public static string? FindInFile(string path, string needle, CancellationToken ct)
    {
        try
        {
            using var sr = new StreamReader(PathUtil.ToLong(path), System.Text.Encoding.UTF8, true, new FileStreamOptions { Access = FileAccess.Read, Share = FileShare.ReadWrite | FileShare.Delete, Options = FileOptions.SequentialScan });
            string? line; int n = 0;
            while ((line = sr.ReadLine()) != null)
            {
                if ((++n & 0xFFF) == 0) ct.ThrowIfCancellationRequested();
                if (line.Length > 0 && line.Contains('\0')) return null;       // binary file
                int at = line.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                string t = line.Trim();
                return $"{n}: " + (t.Length > 160 ? t.Substring(0, 160) + "…" : t);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        return null;
    }

    /// <summary>Wildcard match on the whole name with "*" and "?" (also used by the tests).</summary>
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
