using System;
using System.Windows;
using System.Windows.Controls;
using Quai.Core;

namespace Quai.Views;

/// <summary>Cellule de la vue Liste : petite icône + nom, en colonnes.</summary>
public sealed class ListCell : FileVisual
{
    public const double CellWidth = 240;
    public static double CellHeight => AppSettings.Current.Density == "compact" ? 26 : 30;

    public ListCell()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Margin = new Thickness(0);
        Icon.Width = 18; Icon.Height = 18; Icon.HorizontalAlignment = HorizontalAlignment.Left; Icon.Margin = new Thickness(8, 0, 0, 0);
        SetColumn(NameText, 1); SetColumn(Edit, 1);
        NameText.Margin = new Thickness(6, 0, 8, 0);
        Children.Add(Icon); Children.Add(NameText); Children.Add(Edit);
        AddDropMarker();
        Height = CellHeight - 4;
    }
}

/// <summary>Tuile de la vue Icônes : miniature (ou icône) au-dessus du nom sur deux lignes.</summary>
public sealed class IconCell : FileVisual
{
    public const double CellWidth = 112;
    public const double CellHeightValue = 116;
    protected override int IconRequestSize => 96;
    protected override bool WantThumb => true;

    public IconCell()
    {
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(72) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Icon.Width = 64; Icon.Height = 64;
        Icon.HorizontalAlignment = HorizontalAlignment.Center; Icon.VerticalAlignment = VerticalAlignment.Center;
        Icon.Stretch = System.Windows.Media.Stretch.Uniform;
        Icon.Margin = new Thickness(0, 6, 0, 0);
        NameText.TextWrapping = TextWrapping.Wrap;
        NameText.TextTrimming = TextTrimming.CharacterEllipsis;
        NameText.TextAlignment = TextAlignment.Center;
        NameText.FontSize = 12;
        NameText.MaxHeight = 34;
        NameText.VerticalAlignment = VerticalAlignment.Top;
        NameText.Margin = new Thickness(4, 0, 4, 0);
        Edit.TextAlignment = TextAlignment.Center;
        Edit.VerticalAlignment = VerticalAlignment.Top;
        Edit.FontSize = 12;
        SetRow(NameText, 1); SetRow(Edit, 1);
        Children.Add(Icon); Children.Add(NameText); Children.Add(Edit);
        AddDropMarker();
        Width = CellWidth - 4; Height = CellHeightValue - 4;
    }
}
