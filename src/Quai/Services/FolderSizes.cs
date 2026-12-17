using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Enumeration;
using System.Threading;
using System.Threading.Tasks;
using Quai.Core;

namespace Quai.Services;

/// <summary>Taille d'un dossier (somme récursive, liens symboliques non suivis). Calcul en arrière-plan, annulable, mis en cache quelques minutes.</summary>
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
        long total = 0;
        var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint, ReturnSpecialDirectories = false, BufferSize = 64 * 1024 };
        var en = new FileSystemEnumerable<long>(PathUtil.ToLong(path), (ref FileSystemEntry e) => e.IsDirectory ? 0 : e.Length, opt)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory,
        };
        int n = 0;
        foreach (var len in en)
        {
            total += len;
            if ((++n & 0x3FF) == 0) ct.ThrowIfCancellationRequested();
        }
        ct.ThrowIfCancellationRequested();
        Cache[path] = (total, DateTime.UtcNow);
        return total;
    }

    public static Task<long> ComputeAsync(string path, CancellationToken ct) => Task.Run(() => Compute(path, ct), ct);
}
