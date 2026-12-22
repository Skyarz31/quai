using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Wander.Views;

/// <summary>
/// Placeholder rows with a soft light sweeping across them, shown instead of a bare "Loading…" while a slow folder is read.
/// One shared brush and one animation drive every bar, so it costs next to nothing.
/// </summary>
public sealed class LoadingSkeleton : Grid
{
    private readonly TranslateTransform _sweep = new(-1, 0);
    private readonly LinearGradientBrush _brush;
    private static readonly double[] NameWidths = { 0.34, 0.22, 0.41, 0.28, 0.19, 0.37, 0.25, 0.31, 0.2, 0.43, 0.27, 0.35, 0.23, 0.3 };

    public LoadingSkeleton()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        Margin = new Thickness(18, 10, 18, 0);
        VerticalAlignment = VerticalAlignment.Top;

        _brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0), RelativeTransform = _sweep };
        _brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.30));
        _brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.5));   // recolored from the theme in Apply()
        _brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.70));

        var rows = new StackPanel();
        for (int i = 0; i < NameWidths.Length; i++) rows.Children.Add(Row(NameWidths[i], i));
        Children.Add(rows);
        Loaded += (_, _) => Apply();
    }

    private UIElement Row(double nameWidth, int i)
    {
        var g = new Grid { Height = 31, Opacity = Math.Max(0.25, 1 - i * 0.065) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        g.Children.Add(Bar(18, 18, 5, 0, HorizontalAlignment.Left));
        var name = Bar(double.NaN, 11, 5, 1, HorizontalAlignment.Left);
        name.Width = 120 + nameWidth * 520;
        g.Children.Add(name);
        g.Children.Add(Bar(88, 10, 5, 2, HorizontalAlignment.Left));
        g.Children.Add(Bar(46, 10, 5, 3, HorizontalAlignment.Right));
        return g;
    }

    private Border Bar(double w, double h, double radius, int column, HorizontalAlignment align)
    {
        var b = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(radius), HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center, Background = _brush };
        b.SetResourceReference(Border.BorderBrushProperty, "TLineBrush");
        SetColumn(b, column);
        return b;
    }

    /// <summary>Colors follow the current theme (called each time the skeleton is shown).</summary>
    private void Apply()
    {
        var baseColor = ((SolidColorBrush)Skin.Brush("TLine")).Color;
        var shine = ((SolidColorBrush)Skin.Brush("TAccent")).Color;
        _brush.GradientStops[0].Color = baseColor;
        _brush.GradientStops[1].Color = Color.FromArgb(120, shine.R, shine.G, shine.B);
        _brush.GradientStops[2].Color = baseColor;
        _brush.MappingMode = BrushMappingMode.RelativeToBoundingBox;
        _brush.SpreadMethod = GradientSpreadMethod.Pad;
    }

    public void Start()
    {
        Apply();
        Visibility = Visibility.Visible;
        if (!Skin.AnimationsOn) return;
        var anim = new DoubleAnimation(-1, 1, TimeSpan.FromMilliseconds(1400)) { RepeatBehavior = RepeatBehavior.Forever };
        _sweep.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    public void Stop()
    {
        if (Visibility != Visibility.Visible) return;
        _sweep.BeginAnimation(TranslateTransform.XProperty, null);
        Visibility = Visibility.Collapsed;
    }
}
