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
}

/// <summary>Colonnes de la vue Détails : partagées par l'en-tête et toutes les lignes.</summary>
public static class ColumnModel
{
    public static readonly List<ColumnDef> All = new()
    {
        new ColumnDef { Id = "name", Title = "Nom", Width = 0, MinWidth = 220 },
        new ColumnDef { Id = "date", Title = "Modifié le", Width = 150 },
        new ColumnDef { Id = "type", Title = "Type", Width = 150 },
        new ColumnDef { Id = "size", Title = "Taille", Width = 150, RightAlign = true },
    };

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
