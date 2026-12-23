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
        new ColumnDef { Id = "name", Title = Tr("Name"), Width = 0, MinWidth = 220 },
        new ColumnDef { Id = "orig", Title = Tr("Original location"), Width = 260, BinOnly = true },
        new ColumnDef { Id = "deleted", Title = Tr("Date deleted"), Width = 150, BinOnly = true },
        new ColumnDef { Id = "date", Title = Tr("Date modified"), Width = 150, HideInBin = true },
        new ColumnDef { Id = "created", Title = Tr("Date created"), Width = 150, Visible = false, HideInBin = true },
        new ColumnDef { Id = "type", Title = Tr("Type"), Width = 150 },
        new ColumnDef { Id = "size", Title = Tr("Size"), Width = 150, RightAlign = true },
        new ColumnDef { Id = "dims", Title = Tr("Dimensions"), Width = 110, Visible = false, Sortable = false },
        new ColumnDef { Id = "attrs", Title = Tr("Attributes"), Width = 90, Visible = false, Sortable = false },
    };

    public static int Count => All.Count;

    /// <summary>The name column grows with the window up to here, then the other columns stay next to it (a 1,400 px gap between a name and its date is unreadable).</summary>
    public const double NameMaxWidth = 560;

    /// <summary>The scroll bar floats over the right end of the rows: figures aligned on the right stay clear of it.</summary>
    public const double BarRoom = 10;

    public static event Action? Changed;

    /// <summary>True while a Recycle Bin is displayed: the bin columns replace the date columns.</summary>
    public static bool BinMode { get; private set; }

    public static void SetBinMode(bool on)
    {
        if (BinMode == on) return;
        BinMode = on;
        Changed?.Invoke();
    }

    public static void LoadFromSettings()
    {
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
        AppSettings.Current.Columns = All.Where(c => c.Id != "name")
            .Select(c => new ColumnSetting { Id = c.Id, Width = c.Width, Visible = c.Visible }).ToList();
        AppSettings.Notify(raise: false);
        Changed?.Invoke();
    }

    public static ColumnDef Get(string id) => All.First(c => c.Id == id);
}
