using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Wander.Core;

public static class Sorting
{
    /// <summary>Case-insensitive "natural" sort: file2 before file10.</summary>
    public static int NaturalCompare(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            char ca = a[i], cb = b[j];
            if (ca is >= '0' and <= '9' && cb is >= '0' and <= '9')
            {
                int si = i, sj = j;
                while (si < a.Length && a[si] == '0') si++;
                while (sj < b.Length && b[sj] == '0') sj++;
                int ei = si, ej = sj;
                while (ei < a.Length && a[ei] is >= '0' and <= '9') ei++;
                while (ej < b.Length && b[ej] is >= '0' and <= '9') ej++;
                int la = ei - si, lb = ej - sj;
                if (la != lb) return la < lb ? -1 : 1;
                for (int k = 0; k < la; k++)
                    if (a[si + k] != b[sj + k]) return a[si + k] < b[sj + k] ? -1 : 1;
                i = ei; j = ej;
                continue;
            }
            if (ca != cb)
            {
                char ua = char.ToUpperInvariant(ca), ub = char.ToUpperInvariant(cb);
                if (ua != ub) return ua < ub ? -1 : 1;
            }
            i++; j++;
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }

    /// <summary>Folders first, then the chosen column, then the name.</summary>
    public static Comparison<FileItem> Comparer(string column, bool descending, string group = "none")
    {
        var inner = Column(column, descending);
        if (!Grouping.IsActive(group)) return inner;
        return (x, y) => { int g = Grouping.Compare(x, y, group); return g != 0 ? g : inner(x, y); };
    }

    private static Comparison<FileItem> Column(string column, bool descending)
    {
        int dir = descending ? -1 : 1;
        return column switch
        {
            "date" => (x, y) => Folders(x, y) ?? dir * Chain(x.Modified.CompareTo(y.Modified), x, y),
            // Downloads: what came last, folders among the files. A replaced file can keep its old creation date, and an extracted one its old modification date.
            Arrived => (x, y) => dir * Chain(Arrival(x).CompareTo(Arrival(y)), x, y),
            "created" => (x, y) => Folders(x, y) ?? dir * Chain(x.Created.CompareTo(y.Created), x, y),
            "deleted" => (x, y) => dir * Chain((x.Bin?.Deleted ?? default).CompareTo(y.Bin?.Deleted ?? default), x, y),
            "orig" => (x, y) => dir * Chain(string.Compare(x.Dir, y.Dir, StringComparison.OrdinalIgnoreCase), x, y),
            "size" => (x, y) => Folders(x, y) ?? dir * Chain(SizeKey(x).CompareTo(SizeKey(y)), x, y),
            "type" => (x, y) => Folders(x, y) ?? dir * Chain(string.Compare(TypeKey(x), TypeKey(y), StringComparison.OrdinalIgnoreCase), x, y),
            _ => (x, y) => Folders(x, y) ?? dir * NaturalCompare(x.Name, y.Name),
        };
    }

    /// <summary>The order of the Downloads folder when it is sorted by date.</summary>
    public const string Arrived = "arrived";

    private static DateTime Arrival(FileItem f) => f.Created > f.Modified ? f.Created : f.Modified;

    /// <summary>The size shown in the row: a folder has one only once it is computed (-1 until then).</summary>
    private static long SizeKey(FileItem f) => f.IsDir && !f.IsDrive ? f.FolderSize : f.Size;

    private static string TypeKey(FileItem f) => f.IsDrive ? "" : f.Ext;

    private static int? Folders(FileItem x, FileItem y)
    {
        if (x.IsDir == y.IsDir) return null;
        return x.IsDir ? -1 : 1;
    }

    private static int Chain(int primary, FileItem x, FileItem y) => primary != 0 ? primary : NaturalCompare(x.Name, y.Name);

    /// <summary>Below this, one thread is as fast.</summary>
    private const int ParallelFrom = 20_000;

    public static void Sort(List<FileItem> items, string column, bool descending, string group = "none")
    {
        var inner = Column(column, descending);
        var all = CollectionsMarshal.AsSpan(items);
        if (!Grouping.IsActive(group)) { Sort(all.ToArray(), inner).CopyTo(all); return; }

        // The group of each item is worked out once, not at every comparison (a text is built each time).
        var now = DateTime.Now;
        var groups = new Dictionary<(int Rank, string Label), List<FileItem>>();
        foreach (var f in items)
        {
            var key = Grouping.Of(f, group, now);
            if (!groups.TryGetValue(key, out var members)) groups[key] = members = new();
            members.Add(f);
        }
        var keys = new List<(int Rank, string Label)>(groups.Keys);
        keys.Sort(Grouping.Compare);
        int at = 0;
        foreach (var key in keys)
        {
            var sorted = Sort(groups[key].ToArray(), inner);
            sorted.CopyTo(all.Slice(at));
            at += sorted.Length;
        }
    }

    /// <summary>Sorts a big array in slices on several cores, then merges them two by two. Returns the sorted array.</summary>
    private static FileItem[] Sort(FileItem[] items, Comparison<FileItem> cmp)
    {
        int slices = items.Length < ParallelFrom ? 1 : (int)BitOperations.RoundUpToPowerOf2((uint)Math.Clamp(Environment.ProcessorCount, 2, 16));
        if (slices == 1) { Array.Sort(items, cmp); return items; }
        var comparer = Comparer<FileItem>.Create(cmp);
        int Edge(int i) => (int)((long)items.Length * i / slices);
        Parallel.For(0, slices, i => Array.Sort(items, Edge(i), Edge(i + 1) - Edge(i), comparer));
        var other = new FileItem[items.Length];
        for (int width = 1; width < slices; width *= 2)
        {
            Parallel.For(0, slices / (width * 2), i =>
            {
                int lo = Edge(i * width * 2), mid = Edge(i * width * 2 + width), hi = Edge((i + 1) * width * 2);
                for (int a = lo, b = mid, k = lo; k < hi; k++)
                    other[k] = b >= hi || (a < mid && cmp(items[a], items[b]) <= 0) ? items[a++] : items[b++];
            });
            (items, other) = (other, items);
        }
        return items;
    }

    /// <summary>Insertion position of an item in an already sorted list.</summary>
    public static int InsertIndex(IList<FileItem> sorted, FileItem item, Comparison<FileItem> cmp)
    {
        int lo = 0, hi = sorted.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (cmp(sorted[mid], item) <= 0) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
}
