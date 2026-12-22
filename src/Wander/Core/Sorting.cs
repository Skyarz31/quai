using System;
using System.Collections.Generic;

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
            "created" => (x, y) => Folders(x, y) ?? dir * Chain(x.Created.CompareTo(y.Created), x, y),
            "deleted" => (x, y) => dir * Chain((x.Bin?.Deleted ?? default).CompareTo(y.Bin?.Deleted ?? default), x, y),
            "orig" => (x, y) => dir * Chain(string.Compare(x.Dir, y.Dir, StringComparison.OrdinalIgnoreCase), x, y),
            "size" => (x, y) => Folders(x, y) ?? (x.IsDir ? NaturalCompare(x.Name, y.Name) * dir : dir * Chain(x.Size.CompareTo(y.Size), x, y)),
            "type" => (x, y) => Folders(x, y) ?? dir * Chain(string.Compare(TypeKey(x), TypeKey(y), StringComparison.OrdinalIgnoreCase), x, y),
            _ => (x, y) => Folders(x, y) ?? dir * NaturalCompare(x.Name, y.Name),
        };
    }

    private static string TypeKey(FileItem f) => f.IsDrive ? "" : f.Ext;

    private static int? Folders(FileItem x, FileItem y)
    {
        if (x.IsDir == y.IsDir) return null;
        return x.IsDir ? -1 : 1;
    }

    private static int Chain(int primary, FileItem x, FileItem y) => primary != 0 ? primary : NaturalCompare(x.Name, y.Name);

    public static void Sort(List<FileItem> items, string column, bool descending, string group = "none") =>
        items.Sort(Comparer(column, descending, group));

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
