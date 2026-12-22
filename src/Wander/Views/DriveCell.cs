using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Wander.Core;

namespace Wander.Views;

/// <summary>Tile of a drive in This PC: its icon, its name, a gauge of the used space and "X free of Y".</summary>
public sealed class DriveCell : FileVisual
{
    public const double CellWidth = 300, CellHeight = 88;
    private const double GaugeWidth = CellWidth - 4 - 74 - 14;

    private readonly Border _track = new() { Height = 8, CornerRadius = new CornerRadius(4), Width = GaugeWidth, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 5) };
    private readonly Border _fill = new() { CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _space = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private string? _grown;

    protected override int IconRequestSize => 96;
    protected override bool WantThumb => true;

    public DriveCell()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Width = CellWidth - 4; Height = CellHeight - 4;
        Icon.Width = 46; Icon.Height = 46;
        _track.SetResourceReference(Border.BackgroundProperty, "THoverBrush");
        _track.Child = _fill;
        _space.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        NameText.FontSize = 13.5;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        text.Children.Add(NameText); text.Children.Add(_track); text.Children.Add(_space);
        SetColumn(text, 1);
        Children.Add(Icon); Children.Add(text);
    }

    /// <summary>Used part of the drive, from 0 to 1; null when the space is not known (empty card reader, disconnected drive).</summary>
    internal static double? Used(FileItem it) => it.Size > 0 && it.Free >= 0 ? Math.Clamp(1 - (double)it.Free / it.Size, 0, 1) : null;

    /// <summary>Less than a tenth left: the gauge turns red.</summary>
    internal static bool AlmostFull(FileItem it) => Used(it) > 0.9;

    protected override void Refresh()
    {
        base.Refresh();
        var it = Item!;
        double? used = Used(it);
        _track.Visibility = used == null ? Visibility.Collapsed : Visibility.Visible;
        _space.Text = used == null ? it.TypeOverride ?? "" : Tr("{0} free of {1}", Format.Size(it.Free), Format.Size(it.Size));
        if (used == null) return;
        _fill.SetResourceReference(Border.BackgroundProperty, AlmostFull(it) ? "TDangerBrush" : "TAccentGradBrush");
        double width = used == 0 ? 0 : Math.Max(8, used.Value * GaugeWidth);
        if (_grown == it.FullPath || !Skin.AnimationsOn) { _fill.BeginAnimation(WidthProperty, null); _fill.Width = width; }
        else _fill.BeginAnimation(WidthProperty, new DoubleAnimation(0, width, TimeSpan.FromMilliseconds(450)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        _grown = it.FullPath;
    }

    protected override void HostEdit(TextBox edit) { SetColumn(edit, 1); Children.Add(edit); }
}
