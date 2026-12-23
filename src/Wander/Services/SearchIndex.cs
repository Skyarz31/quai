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
    private const int BlockSize = 1 << 13;
    private struct Entry { public string Name; public int Dir; public bool IsDir; public long Size; public long Ticks; }

    /// <summary>Entries with their lower-case names end to end in one buffer ('\0' between them): a whole block is scanned in one vectorised pass.</summary>
    private sealed class Block
    {
        public readonly Entry[] Items = new Entry[BlockSize];
        public readonly int[] Start = new int[BlockSize + 1];
        public char[] Text = new char[BlockSize * 16];
        public int N;
    }
    private readonly record struct View(Entry[] Items, int[] Start, char[] Text, int N)
    {
        public ReadOnlySpan<char> Lower(int i) => Text.AsSpan(Start[i], Start[i + 1] - Start[i] - 1);
    }

    private readonly object _gate = new();
    private readonly List<Block> _blocks = new();
    private int _count;
    private readonly List<string> _dirs = new();
    private readonly List<int> _depths = new();
    public string Root { get; }
    public DateTime Built { get; private set; }
    public bool Complete { get; private set; }
    public int Count { get { lock (_gate) return _count; } }

    /// <summary>Other folders read into the same index (the other drives, when the search starts from This PC).</summary>
    private readonly string[] _more;

    public SearchIndex(string root, params string[] more) { Root = root; _more = more; }

    private int AddDir(string dir)
    {
        int depth = dir.AsSpan().TrimEnd('\\').Count('\\');
        lock (_gate) { _dirs.Add(dir); _depths.Add(depth); return _dirs.Count - 1; }
    }

    private void AddRange(List<Entry> batch)
    {
        if (batch.Count == 0) return;
        lock (_gate)
        {
            foreach (var entry in batch)
            {
                var e = entry;
                string name = e.Name;
                foreach (char c in name) if (c is >= '\u0300' and <= '\u036F') { name = name.Normalize(System.Text.NormalizationForm.FormC); break; }        // from a Mac
                if (_blocks.Count == 0 || _blocks[^1].N == BlockSize) _blocks.Add(new Block());
                var b = _blocks[^1];
                int at = b.Start[b.N], end = at + name.Length + 1;
                if (end > b.Text.Length) Array.Resize(ref b.Text, Math.Max(end, b.Text.Length * 2));
                SearchQuery.Fold(name, b.Text.AsSpan(at));
                b.Text[end - 1] = '\0';
                b.Items[b.N] = e;
                b.Start[++b.N] = end;
                if (b.N == BlockSize) Array.Resize(ref b.Text, end);      // full: give the slack back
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
            using var work = new System.Collections.Concurrent.BlockingCollection<(string Path, int Id)>();
            long pending = 0; int foldersDone = 0;
            int rootId = AddDir(Clean(Root));
            Interlocked.Add(ref pending, 1 + _more.Length);
            work.Add((Root, rootId));
            foreach (var r in _more) work.Add((r, AddDir(Clean(r))));

            void Worker()
            {
                var batch = new List<Entry>(512);
                var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, RecurseSubdirectories = false, BufferSize = 64 * 1024 };
                foreach (var item in work.GetConsumingEnumerable(ct))
                {
                    try
                    {
                        foreach (var e in new FileSystemEnumerable<(string Name, bool Dir, bool Link, long Len, long Ticks)>(PathUtil.ToLong(item.Path),
                            (ref FileSystemEntry fe) => (fe.FileName.ToString(), fe.IsDirectory, (fe.Attributes & FileAttributes.ReparsePoint) != 0, fe.IsDirectory ? 0 : fe.Length, fe.LastWriteTimeUtc.UtcTicks), opt))
                        {
                            batch.Add(new Entry { Name = e.Name, Dir = item.Id, IsDir = e.Dir, Size = e.Len, Ticks = e.Ticks });
                            if (e.Dir && !e.Link)             // links are listed but never followed (no loops, no duplicates)
                            {
                                string full = Path.Combine(item.Path, e.Name);
                                Interlocked.Increment(ref pending);
                                work.Add((full, AddDir(Clean(full))));
                            }
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch { /* unreadable folder: skipped */ }
                    finally
                    {
                        AddRange(batch);
                        if (Interlocked.Decrement(ref pending) == 0) work.CompleteAdding();   // nothing left to read: every worker stops
                        progress?.Invoke(Interlocked.Increment(ref foldersDone));
                    }
                }
            }

            int workers = Math.Clamp(Environment.ProcessorCount * 2, 4, 16);
            var tasks = Enumerable.Range(0, workers).Select(_ => Task.Factory.StartNew(Worker, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            Task.WaitAll(tasks);
            lock (_gate) if (_blocks.Count > 0) Array.Resize(ref _blocks[^1].Text, _blocks[^1].Start[_blocks[^1].N]);
            Built = DateTime.UtcNow;
            Complete = true;
        }, ct);
    }

    private static string Clean(string p) => p.StartsWith(@"\\?\") ? p.Substring(4) : p;

    /// <summary>Convenience overload: parses the text of the search box.</summary>
    public List<SearchHit> Search(string query, int max, CancellationToken ct) => Search(SearchQuery.Parse(query), max, ct);

    /// <summary>
    /// Names matching every word (case-insensitive, <c>*</c> and <c>?</c> are wildcards) and every filter of the query. Best first: the whole
    /// name, then the start of the name, the start of a word, inside; then the shorter name, the less deep folder, the alphabet.
    /// </summary>
    public List<SearchHit> Search(SearchQuery query, int max, CancellationToken ct)
    {
        var result = new List<SearchHit>();
        if (max <= 0 || (query.Words.Count == 0 && !query.HasFilters)) return result;
        query = query.Folded();
        var (views, dirs, depths) = Snapshot();
        string first = query.Words.Count > 0 ? query.Words[0] : "";
        var best = new List<Hit>[views.Length];
        // Every match is ranked, but each block only keeps its best ones: nothing is left out and nothing big gets sorted.
        Parallel.For(0, views.Length, new ParallelOptions { CancellationToken = ct }, b =>
        {
            var v = views[b];
            var top = new List<Hit>();
            Hit worst = default; bool full = false;
            foreach (int i in Matches(v, query))
            {
                var name = v.Lower(i);
                long score = ((long)Class(name, first) << 40) | ((long)Math.Min(name.Length, 500) << 20) | (uint)Math.Min(depths[v.Items[i].Dir], 0xFFFFF);
                var hit = new Hit(score, b, i);
                if (full && Order(views, dirs, hit, worst) >= 0) continue;
                top.Add(hit);
                if (top.Count >= max * 2) { Trim(top); worst = top[^1]; full = true; }
            }
            Trim(top);
            best[b] = top;
        });
        var all = best.SelectMany(x => x).ToList();
        Trim(all);
        foreach (var h in all) result.Add(ToHit(views[h.Block].Items[h.Index], dirs));
        return result;

        void Trim(List<Hit> list)
        {
            list.Sort((x, y) => Order(views, dirs, x, y));
            if (list.Count > max) list.RemoveRange(max, list.Count - max);
        }
    }

    private readonly record struct Hit(long Score, int Block, int Index);

    private static int Order(View[] views, string[] dirs, Hit x, Hit y)
    {
        if (x.Score != y.Score) return x.Score.CompareTo(y.Score);
        int c = views[x.Block].Lower(x.Index).SequenceCompareTo(views[y.Block].Lower(y.Index));
        if (c == 0) c = string.CompareOrdinal(dirs[views[x.Block].Items[x.Index].Dir], dirs[views[y.Block].Items[y.Index].Dir]);
        return c != 0 ? c : string.CompareOrdinal(views[x.Block].Items[x.Index].Name, views[y.Block].Items[y.Index].Name);       // "ete" and "été" of the same folder
    }

    /// <summary>0: the name (with or without extension) is the word; 1: starts with it; 2: one of its words does; 3: anywhere.</summary>
    private static int Class(ReadOnlySpan<char> name, string word)
    {
        if (word.Length == 0) return 3;
        if (name.StartsWith(word, StringComparison.Ordinal))
            return name.Length == word.Length || name.LastIndexOf('.') == word.Length ? 0 : 1;
        for (int from = 1; ;)
        {
            int at = name.Slice(from).IndexOf(word, StringComparison.Ordinal);
            if (at < 0) return 3;
            from += at;
            if (!char.IsLetterOrDigit(name[from - 1])) return 2;
            from++;
        }
    }

    private (View[] Views, string[] Dirs, int[] Depths) Snapshot()
    {
        lock (_gate) return (_blocks.Select(b => new View(b.Items, b.Start, b.Text, b.N)).ToArray(), _dirs.ToArray(), _depths.ToArray());
    }

    private SearchHit ToHit(Entry e, string[] dirs, string? snippet = null) =>
        new(e.Dir < dirs.Length ? dirs[e.Dir] : Root, e.Name, e.IsDir, e.Size, e.Ticks == 0 ? default : new DateTime(e.Ticks, DateTimeKind.Utc).ToLocalTime(), snippet);

    /// <summary>Indexes, in one block, of the entries that pass the words and the filters.</summary>
    private static IEnumerable<int> Matches(View v, SearchQuery query)
    {
        // The longest plain word is looked for in the whole buffer at once: only the names holding it are examined.
        string? lead = null;
        foreach (var w in query.Words)
            if (w.IndexOfAny(Wildcards) < 0 && !w.Contains('\0') && w.Length > (lead?.Length ?? 0)) lead = w;
        bool dated = query.From != null || query.To != null;
        for (int i = 0; i < v.N; i++)
        {
            if (lead != null)
            {
                int found = ((ReadOnlySpan<char>)v.Text).Slice(v.Start[i], v.Start[v.N] - v.Start[i]).IndexOf(lead, StringComparison.Ordinal);
                if (found < 0) yield break;
                int at = Array.BinarySearch(v.Start, i, v.N - i, v.Start[i] + found);
                i = at >= 0 ? at : ~at - 1;
            }
            if (Passes(v, i, query, dated)) yield return i;
        }
    }

    private static readonly char[] Wildcards = { '*', '?' };

    private static bool Passes(View v, int i, SearchQuery query, bool dated)
    {
        var name = v.Lower(i);
        foreach (var w in query.Words)
            if (w.IndexOfAny(Wildcards) >= 0 ? !Glob(name, w) : name.IndexOf(w, StringComparison.Ordinal) < 0) return false;
        if (!query.HasFilters) return true;
        ref readonly var e = ref v.Items[i];
        return query.Accepts(name, e.IsDir, e.Size, !dated || e.Ticks == 0 ? default : new DateTime(e.Ticks, DateTimeKind.Utc).ToLocalTime());
    }

    private static IEnumerable<Entry> Candidates(View[] views, SearchQuery query, CancellationToken ct)
    {
        foreach (var v in views)
        {
            ct.ThrowIfCancellationRequested();
            foreach (int i in Matches(v, query)) yield return v.Items[i];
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
        query = query.Folded();
        var (views, dirs, _) = Snapshot();
        int found = 0;
        Parallel.ForEach(Candidates(views, query, ct).Where(e => !e.IsDir && e.Size <= MaxContentSize && TextExt.Contains(Path.GetExtension(e.Name).TrimStart('.'))),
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
    public static string? FindInFile(string path, string needle, CancellationToken ct) => CloudSync.IsOnlineOnly(path) ? null : FindInFile(path, needle, System.Text.Encoding.UTF8, ct);

    private static string? FindInFile(string path, string needle, System.Text.Encoding encoding, CancellationToken ct)
    {
        try
        {
            using var sr = new StreamReader(PathUtil.ToLong(path), encoding, true, new FileStreamOptions { Access = FileAccess.Read, Share = FileShare.ReadWrite | FileShare.Delete, Options = FileOptions.SequentialScan });
            string? line; int n = 0;
            while ((line = sr.ReadLine()) != null)
            {
                if ((++n & 0xFFF) == 0) ct.ThrowIfCancellationRequested();
                if (line.Length > 0 && line.Contains('\0')) return null;       // binary file
                // not UTF-8 after all: a file of an older Windows program, read again in the Windows encoding
                if (encoding is System.Text.UTF8Encoding && line.Contains('\uFFFD') && sr.CurrentEncoding is System.Text.UTF8Encoding) return FindInFile(path, needle, PreviewFiles.Ansi, ct);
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
    public static bool Glob(ReadOnlySpan<char> text, string pattern)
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
