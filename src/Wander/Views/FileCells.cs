using System;
using System.Windows;
using System.Windows.Controls;
using Wander.Core;

namespace Wander.Views;

/// <summary>Cell of the List view: small icon + name, in columns.</summary>
public sealed class ListCell : FileVisual
{
    public const double CellWidth = 240;
    public static double CellHeight => AppSettings.Current.Density == "compact" ? 26 : 30;

    protected override Thickness CloudMargin => new(18, 13, 0, 0);

    public ListCell()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Margin = new Thickness(0);
        Icon.Width = 18; Icon.Height = 18; Icon.HorizontalAlignment = HorizontalAlignment.Left; Icon.Margin = new Thickness(8, 0, 0, 0);
        SetColumn(NameText, 1);
        NameText.Margin = new Thickness(6, 0, 8, 0);
        Children.Add(Icon); Children.Add(NameText);
        Height = CellHeight - 4;
    }

    protected override void HostEdit(TextBox edit) { SetColumn(edit, 1); Children.Add(edit); }
}

/// <summary>Tile of the Icons view: thumbnail (or icon) above a two-line name.</summary>
public sealed class IconCell : FileVisual
{
    public const int MinSize = 64, MaxSize = 240, DefaultSize = 112, Step = 16;
    /// <summary>Tile width in pixels (the "zoom" of the Icons view); the picture is the tile minus its margins.</summary>
    public static double CellWidth => Math.Clamp(AppSettings.Current.IconSize, MinSize, MaxSize);
    public static double CellHeightValue => CellWidth + 4;
    private static double Picture => CellWidth - 48;
    protected override int IconRequestSize => 192;
    protected override bool WantThumb => true;
    protected override int CloudRow => 0;
    protected override Thickness CloudMargin => new((CellWidth - 4) / 2 + Picture / 2 - 12, 6 + Picture - 10, 0, 0);

    public IconCell()
    {
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(Picture + 8) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Icon.Width = Picture; Icon.Height = Picture;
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
        SetRow(NameText, 1);
        Children.Add(Icon); Children.Add(NameText);
        Width = CellWidth - 4; Height = CellHeightValue - 4;
    }

    protected override void HostEdit(TextBox edit)
    {
        edit.TextAlignment = TextAlignment.Center;
        edit.VerticalAlignment = VerticalAlignment.Top;
        edit.FontSize = 12;
        SetRow(edit, 1);
        Children.Add(edit);
    }
}
