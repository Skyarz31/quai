using System;
using System.Collections.Generic;
using System.Linq;
using Quai.Core;

namespace Quai.Views;

public sealed class ColumnDef
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public double Width { get; set; }
    public bool Visible { get; set; } = true;
    public bool RightAlign { get; init; }
    public double MinWidth { get; init; } = 60;
    public bool Sortable { get; init; } = true;
    /// <summary>Hidden until the user turns it on from the header's right-click menu.</summary>
}

/// <summary>Columns of the Details view: shared by the header and every row.</summary>
public static class ColumnModel
{
    public static readonly List<ColumnDef> All = new()
    {
        new ColumnDef { Id = "name", Title = Tr("Name"), Width = 0, MinWidth = 220 },
        new ColumnDef { Id = "date", Title = Tr("Date modified"), Width = 150 },
        new ColumnDef { Id = "created", Title = Tr("Date created"), Width = 150, Visible = false },
        new ColumnDef { Id = "type", Title = Tr("Type"), Width = 150 },
        new ColumnDef { Id = "size", Title = Tr("Size"), Width = 150, RightAlign = true },
        new ColumnDef { Id = "dims", Title = Tr("Dimensions"), Width = 110, Visible = false, Sortable = false },
        new ColumnDef { Id = "attrs", Title = Tr("Attributes"), Width = 90, Visible = false, Sortable = false },
    };

    public static int Count => All.Count;

    public static event Action? Changed;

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
