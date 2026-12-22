using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Threading;
using System.Threading.Tasks;
using Wander.Core;

namespace Wander.Services;

/// <summary>Size of a folder (recursive sum, symbolic links not followed). Computed in the background, cancellable, cached for a few minutes.</summary>
public static class FolderSizes
{
    private static readonly ConcurrentDictionary<string, (long Size, DateTime At)> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);

    public static bool TryGetCached(string path, out long size)
    {
        if (Cache.TryGetValue(path, out var c) && DateTime.UtcNow - c.At < Ttl) { size = c.Size; return true; }
        size = -1; return false;
    }

    public static void Invalidate() => Cache.Clear();

    public static long Compute(string path, CancellationToken ct)
    {
        if (TryGetCached(path, out var cached)) return cached;
        // links are left out, the ones to files too
        long total = TreeWalk.Size(PathUtil.ToLong(path), new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint, BufferSize = 64 * 1024 }, ct);
        ct.ThrowIfCancellationRequested();
        Cache[path] = (total, DateTime.UtcNow);
        return total;
    }

    public static Task<long> ComputeAsync(string path, CancellationToken ct) => Task.Run(() => Compute(path, ct), ct);
}

/// <summary>
/// Visits a tree with several threads that share one list of folders to read, so a single huge subfolder is shared out too.
/// The caller works as well: a small folder is done before any other thread is needed.
/// </summary>
internal static class TreeWalk
{
    /// <summary>A hard disk gets fewer readers: past a few, its heads only move more.</summary>
    public static int WorkersFor(string path) => Math.Clamp(Environment.ProcessorCount, 2, FastCopy.IsSolidState(path) ? 16 : 8);

    /// <summary>The bytes of all the files of a tree. Links to folders are never followed.</summary>
    public static long Size(string root, EnumerationOptions options, CancellationToken ct)
    {
        long total = 0;
        Run((Dir: root, Root: true), (folder, add) =>
        {
            long own = 0; int n = 0;
            List<(string, bool)>? below = null;
            try
            {
                foreach (var (dir, length) in new FileSystemEnumerable<(string? Dir, long Length)>(folder.Dir, (ref FileSystemEntry e) =>
                    !e.IsDirectory ? (null, e.Length) : ((e.Attributes & FileAttributes.ReparsePoint) == 0 ? e.ToFullPath() : null, 0), options))
                {
                    if (dir != null) (below ??= new()).Add((dir, false)); else own += length;
                    if ((++n & 0x3FF) == 0) ct.ThrowIfCancellationRequested();
                }
            }
            catch (DirectoryNotFoundException) when (!folder.Root) { /* deleted meanwhile */ }
            Interlocked.Add(ref total, own);
            if (below != null) add(below);
        }, WorkersFor(root), ct);
        return total;
    }

    /// <param name="visit">Reads one folder and hands over the folders below it. Called by several threads at once.</param>
    /// <remarks>The first exception stops the visit and is thrown here, once no thread is reading any more.</remarks>
    public static void Run<T>(T root, Action<T, Action<List<T>>> visit, int workers, CancellationToken ct)
    {
        var todo = new Stack<T>();
        todo.Push(root);
        int pending = 1, active = 0, helpers = 0;       // pending: folders waiting or being read
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        object gate = new();

        void Add(List<T> more)
        {
            int start;
            lock (gate)
            {
                foreach (var t in more) todo.Push(t);
                pending += more.Count;
                Monitor.PulseAll(gate);
                start = Math.Min(workers - 1 - helpers, todo.Count - 1);      // the caller takes one itself
                if (start > 0) helpers += start;
            }
            for (int i = 0; i < start; i++) ThreadPool.UnsafeQueueUserWorkItem(_ => Work(), null);
        }

        void Work()
        {
            while (true)
            {
                T next;
                lock (gate)
                {
                    while (todo.Count == 0 && pending > 0 && failure == null) Monitor.Wait(gate);
                    if (pending == 0 || failure != null) return;
                    next = todo.Pop();
                    active++;
                }
                System.Runtime.ExceptionServices.ExceptionDispatchInfo? error = null;
                try { ct.ThrowIfCancellationRequested(); visit(next, Add); }
                catch (Exception ex) { error = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex); }
                lock (gate)
                {
                    failure ??= error;
                    active--;
                    if (--pending == 0 || failure != null) Monitor.PulseAll(gate);
                }
            }
        }

        Work();
        lock (gate) while (active > 0) Monitor.Wait(gate);
        failure?.Throw();
    }
}
