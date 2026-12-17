using System;
using System.Windows;
using System.Windows.Controls;
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

/// <summary>Une ligne de la vue Détails. Les colonnes sont celles de l'en-tête (ColumnModel).</summary>
public sealed class FileRow : FileVisual
{
    private readonly TextBlock _date = Cell(false);
    private readonly TextBlock _type = Cell(false);
    private readonly TextBlock _size = Cell(true);
    private readonly ColumnDefinition[] _cols = new ColumnDefinition[4];
    public static double RowHeight => AppSettings.Current.Density == "compact" ? 26 : 30;

    private static TextBlock Cell(bool right)
    {
        var t = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(8, 0, 8, 0), FontSize = 13,
            TextAlignment = right ? TextAlignment.Right : TextAlignment.Left,
            IsHitTestVisible = false,
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        return t;
    }

    public FileRow()
    {
        for (int i = 0; i < 4; i++) { _cols[i] = new ColumnDefinition(); ColumnDefinitions.Add(_cols[i]); }

        var nameGrid = new Grid { Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Icon.Width = 18; Icon.Height = 18; Icon.HorizontalAlignment = HorizontalAlignment.Left;
        nameGrid.Children.Add(Icon);
        SetColumn(NameText, 1); SetColumn(Edit, 1);
        nameGrid.Children.Add(NameText); nameGrid.Children.Add(Edit);
        Children.Add(nameGrid);

        SetColumn(_date, 1); SetColumn(_type, 2); SetColumn(_size, 3);
        Children.Add(_date); Children.Add(_type); Children.Add(_size);
        SetColumnSpan(nameGrid, 1);
        AddDropMarker();
        SetColumnSpan(Children[Children.Count - 1], 4);

        ApplyColumns();
        Loaded += (_, _) => { ColumnModel.Changed += ApplyColumns; ApplyColumns(); };
        Unloaded += (_, _) => ColumnModel.Changed -= ApplyColumns;
    }

    private void ApplyColumns()
    {
        Height = RowHeight;
        _cols[0].Width = new GridLength(1, GridUnitType.Star);
        _cols[0].MinWidth = ColumnModel.Get("name").MinWidth;
        Place(1, "date", _date); Place(2, "type", _type); Place(3, "size", _size);
    }

    private void Place(int i, string id, UIElement cell)
    {
        var c = ColumnModel.Get(id);
        _cols[i].Width = new GridLength(c.Visible ? c.Width : 0);
        cell.Visibility = c.Visible ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void Refresh()
    {
        base.Refresh();
        var it = Item!;
        _date.Text = it.IsDrive ? "" : Format.Date(it.Modified);
        _type.Text = IconCache.TypeName(it);
        _size.Text = it.IsDrive ? (it.Free >= 0 && it.Size > 0 ? $"{Format.Size(it.Free)} libres sur {Format.Size(it.Size)}" : "")
                   : it.IsDir ? (it.FolderSize >= 0 ? Format.Size(it.FolderSize) : "")
                   : Format.Size(it.Size);
    }
}
