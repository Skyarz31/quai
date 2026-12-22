using System;
using System.Globalization;

namespace Wander.Core;

/// <summary>"Group by" for the Details view: which group an item belongs to, and in which order groups appear.</summary>
public static class Grouping
{
    public static readonly string[] Modes = { "none", "type", "date", "size" };

    public static bool IsActive(string mode) => mode is "type" or "date" or "size";

    /// <summary>Order of the group (ascending) and its display label. Folders always form the first group, except when grouping by date.</summary>
    public static (int Rank, string Label) Of(FileItem f, string mode, DateTime now)
    {
        if (f.IsDrive) return (0, Tr("Drives"));
        switch (mode)
        {
            case "type":
                if (f.IsDir) return (0, Tr("Folders"));
                return (1, f.Ext.Length > 0 ? Tr("{0} files", f.Ext.TrimStart('.').ToUpperInvariant()) : Tr("Files without extension"));
            case "date":
                return DateBucket(f.Modified, now);
            case "size":
                if (f.IsDir) return (0, Tr("Folders"));
                long s = f.Size;
                if (s <= 0) return (1, Tr("Empty"));
                if (s < 16 * 1024) return (2, Tr("Tiny (under 16 KB)"));
                if (s < 1024 * 1024) return (3, Tr("Small (under 1 MB)"));
                if (s < 128L * 1024 * 1024) return (4, Tr("Medium (under 128 MB)"));
                if (s < 1024L * 1024 * 1024) return (5, Tr("Large (under 1 GB)"));
                return (6, Tr("Huge (1 GB and more)"));
            default:
                return (0, "");
        }
    }

    internal static (int, string) DateBucket(DateTime d, DateTime now)
    {
        if (d == default) return (9, Tr("Unspecified"));
        var today = now.Date;
        if (d >= today) return (1, Tr("Today"));
        if (d >= today.AddDays(-1)) return (2, Tr("Yesterday"));
        int dow = ((int)today.DayOfWeek + 6) % 7;                  // Monday = 0
        var weekStart = today.AddDays(-dow);
        if (d >= weekStart) return (3, Tr("Earlier this week"));
        if (d >= weekStart.AddDays(-7)) return (4, Tr("Last week"));
        var monthStart = new DateTime(today.Year, today.Month, 1);
        if (d >= monthStart) return (5, Tr("Earlier this month"));
        if (d >= monthStart.AddMonths(-1)) return (6, Tr("Last month"));
        if (d.Year == today.Year) return (7, Tr("Earlier this year"));
        return (8, Tr("A long time ago"));
    }

    /// <summary>Compares two items by group (rank, then label). Zero when grouping is off or both share a group.</summary>
    public static int Compare(FileItem x, FileItem y, string mode)
    {
        var now = DateTime.Now;
        return Compare(Of(x, mode, now), Of(y, mode, now));
    }

    /// <summary>Order of two groups: rank, then label.</summary>
    public static int Compare((int Rank, string Label) x, (int Rank, string Label) y) =>
        x.Rank != y.Rank ? x.Rank.CompareTo(y.Rank) : string.Compare(x.Label, y.Label, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);
}
