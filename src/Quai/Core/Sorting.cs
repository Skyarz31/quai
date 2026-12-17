using System;
using System.Collections.Generic;

namespace Quai.Core;

public static class Sorting
{
    /// <summary>Tri « naturel » insensible à la casse : file2 avant file10.</summary>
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

    /// <summary>Dossiers d'abord, puis la colonne choisie, puis le nom.</summary>
    public static Comparison<FileItem> Comparer(string column, bool descending)
    {
        int dir = descending ? -1 : 1;
        return column switch
        {
            "date" => (x, y) => Folders(x, y) ?? dir * Chain(x.Modified.CompareTo(y.Modified), x, y),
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

    public static void Sort(List<FileItem> items, string column, bool descending) =>
        items.Sort(Comparer(column, descending));

    /// <summary>Position d'insertion d'un élément dans une liste déjà triée.</summary>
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
