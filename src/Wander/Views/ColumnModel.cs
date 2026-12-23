using System;
using System.Collections.Generic;
using System.Linq;
using Wander.Core;

namespace Wander.Views;

public sealed class ColumnDef
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public double Width { get; set; }
    public bool Visible { get; set; } = true;
    public bool RightAlign { get; init; }
    public double MinWidth { get; init; } = 60;
    /// <summary>Width that still shows the usual content of the column: it shrinks to it before any column is left out.</summary>
    public double CompactWidth { get; init; } = 60;
    /// <summary>When the room is short, the column with the highest rank leaves first.</summary>
    public int DropRank { get; init; }
    public bool Sortable { get; init; } = true;
    /// <summary>Only meaningful inside the Recycle Bin (original location, deletion date): not offered anywhere else.</summary>
    public bool BinOnly { get; init; }
    /// <summary>Meaningless inside the Recycle Bin: hidden there.</summary>
    public bool HideInBin { get; init; }

    /// <summary>Shown right now: the user's choice, adjusted for the Recycle Bin view.</summary>
    public bool Shown => ColumnModel.BinMode ? BinOnly || (Visible && !HideInBin) : Visible && !BinOnly;
}

/// <summary>Columns of the Details view: shared by the header and every row.</summary>
public static class ColumnModel
{
    public static readonly List<ColumnDef> All = new()
    {
        new ColumnDef { Id = "name", Title = Tr("Name"), Width = 0, MinWidth = 180 },
        new ColumnDef { Id = "orig", Title = Tr("Original location"), Width = 260, CompactWidth = 120, DropRank = 3, BinOnly = true },
        new ColumnDef { Id = "deleted", Title = Tr("Date deleted"), Width = 150, CompactWidth = 134, DropRank = 2, BinOnly = true },
        new ColumnDef { Id = "date", Title = Tr("Date modified"), Width = 150, CompactWidth = 134, DropRank = 2, HideInBin = true },
        new ColumnDef { Id = "created", Title = Tr("Date created"), Width = 150, CompactWidth = 134, DropRank = 5, Visible = false, HideInBin = true },
        new ColumnDef { Id = "type", Title = Tr("Type"), Width = 150, CompactWidth = 100, DropRank = 4 },
        new ColumnDef { Id = "size", Title = Tr("Size"), Width = 150, CompactWidth = 84, DropRank = 1, RightAlign = true },
        new ColumnDef { Id = "dims", Title = Tr("Dimensions"), Width = 110, CompactWidth = 96, DropRank = 6, Visible = false, Sortable = false },
        new ColumnDef { Id = "attrs", Title = Tr("Attributes"), Width = 90, CompactWidth = 70, DropRank = 7, Visible = false, Sortable = false },
    };

    public static int Count => All.Count;

    /// <summary>The name column grows with the window up to here, then the other columns stay next to it (a 1,400 px gap between a name and its date is unreadable).</summary>
    public const double NameMaxWidth = 560;

    /// <summary>Room kept free right of the last column: the scroll bar floats there instead of covering the sizes.</summary>
    public const double Gutter = 14;

    /// <summary>The other columns give up their spare width before the name gets narrower than this.</summary>
    private const double NameComfort = 340;

    private static double[]? _fit;
    private static double _fitRoom = -1;

    /// <summary>
    /// Width of every column in a row or header this wide (0 = not shown there). Columns keep the user's widths as long as the name has
    /// enough room; in a narrow window, a half of the dual pane or at a large interface size they shrink first, then the least useful ones leave.
    /// </summary>
    public static double[] Fit(double row)
    {
        if (_fit != null && row == _fitRoom) return _fit;
        double room = row - Gutter, min = All[0].MinWidth, total = 0, compact = 0;
        var w = new double[All.Count];
        for (int i = 1; i < w.Length; i++)
            if (All[i].Shown) { total += w[i] = All[i].Width; compact += Math.Min(w[i], All[i].CompactWidth); }
        while (compact > 0 && min + compact > room)
        {
            int drop = 0;
            for (int i = 1; i < w.Length; i++) if (w[i] > 0 && (drop == 0 || All[i].DropRank > All[drop].DropRank)) drop = i;
            total -= w[drop]; compact -= Math.Min(w[drop], All[drop].CompactWidth); w[drop] = 0;
        }
        if (NameComfort + total > room && total > compact)
        {
            double keep = Math.Clamp((room - NameComfort - compact) / (total - compact), 0, 1);      // share of the extra width that still fits
            for (int i = 1; i < w.Length; i++)
                if (w[i] > 0) { double c = Math.Min(w[i], All[i].CompactWidth); w[i] = Math.Floor(c + (w[i] - c) * keep); }
        }
        double others = 0;
        for (int i = 1; i < w.Length; i++) others += w[i];
        w[0] = Math.Max(Math.Min(min, Math.Max(0, room)), Math.Min(NameMaxWidth, room - others));
        _fitRoom = row;
        return _fit = w;
    }

    /// <summary>Width of a row that shows every column at the user's width: no row is wider.</summary>
    public static double FullWidth => NameMaxWidth + All.Where(c => c.Id != "name" && c.Shown).Sum(c => c.Width) + Gutter;

    public static event Action? Changed;

    /// <summary>True while a Recycle Bin is displayed: the bin columns replace the date columns.</summary>
    public static bool BinMode { get; private set; }

    public static void SetBinMode(bool on)
    {
        if (BinMode == on) return;
        BinMode = on;
        _fit = null;
        Changed?.Invoke();
    }

    public static void LoadFromSettings()
    {
        _fit = null;
        foreach (var s in AppSettings.Current.Columns)
        {
            var c = All.FirstOrDefault(x => x.Id == s.Id);
            if (c == null || c.Id == "name") continue;
            if (s.Width >= c.MinWidth) c.Width = s.Width;
            c.Visible = s.Visible;
        }
    }

    public static void Commit()
    {
        _fit = null;
        AppSettings.Current.Columns = All.Where(c => c.Id != "name")
            .Select(c => new ColumnSetting { Id = c.Id, Width = c.Width, Visible = c.Visible }).ToList();
        AppSettings.Notify(raise: false);
        Changed?.Invoke();
    }

    public static ColumnDef Get(string id) => All.First(c => c.Id == id);
}
