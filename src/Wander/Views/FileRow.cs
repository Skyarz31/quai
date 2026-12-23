using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wander.Core;
using System.IO;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// A row of the Details view. Its columns are those of the header (ColumnModel). It places its few children itself and draws the texts of its
/// columns directly: one control per text made up most of the time needed to show a folder.
/// </summary>
public sealed class FileRow : FileVisual
{
    private const double IconLeft = 12, NameLeft = 38, NameRight = 6, CellMargin = 8;
    private readonly string[] _texts = new string[ColumnModel.Count];
    private int _columnsSeen = -1;
    private static int _columnsVersion;
    static FileRow() { ColumnModel.Changed += () => _columnsVersion++; }

    public static double RowHeight => AppSettings.Current.Density == "compact" ? 26 : 30;

    /// <summary>Color of the drawn texts, kept in step with the theme.</summary>
    private static readonly DependencyProperty InkProperty = DependencyProperty.Register("Ink", typeof(Brush), typeof(FileRow), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void HostEdit(TextBox edit) => Children.Add(edit);

    public FileRow()
    {
        Icon.Width = 18; Icon.Height = 18; Icon.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(Icon);
        Children.Add(NameText);
        SetResourceReference(InkProperty, "TMutedBrush");
        ApplyColumns();
        Loaded += (_, _) => { ColumnModel.Changed += ApplyColumns; if (_columnsSeen != _columnsVersion) ApplyColumns(); };
        Unloaded += (_, _) => ColumnModel.Changed -= ApplyColumns;
    }

    /// <summary>Where the row's real content ends: the room to its right is empty space, not part of the file.</summary>
    public double ContentWidth => Math.Min(ActualWidth, NameWidth(ActualWidth) + Fixed());

    private static double Fixed()
    {
        double w = 0;
        for (int i = 1; i < ColumnModel.Count; i++) if (ColumnModel.All[i].Shown) w += ColumnModel.All[i].Width;
        return w;
    }

    /// <summary>The name takes the room the other columns leave, between its limits (the same rule as the header).</summary>
    private static double NameWidth(double row) => Math.Max(ColumnModel.All[0].MinWidth, Math.Min(ColumnModel.NameMaxWidth, (row - Fixed()) * 1000 / 1001));

    private void ApplyColumns()
    {
        _columnsSeen = _columnsVersion;
        Height = RowHeight;
        if (Item != null) Refresh();
        InvalidateMeasure();
        InvalidateVisual();
    }

    private bool InNameColumn(UIElement e) => ReferenceEquals(e, NameText) || e is TextBox;

    protected override Size MeasureOverride(Size room)
    {
        double width = double.IsInfinity(room.Width) ? ActualWidth : room.Width;
        var name = new Size(Math.Max(0, NameWidth(width) - NameLeft - NameRight), room.Height);
        foreach (UIElement e in Children) e.Measure(InNameColumn(e) ? name : room);
        return new Size(0, 0);      // its height is set, and it takes the width it is given
    }

    protected override Size ArrangeOverride(Size size)
    {
        double name = Math.Max(0, NameWidth(size.Width) - NameLeft - NameRight);
        foreach (UIElement e in Children)
            e.Arrange(ReferenceEquals(e, Icon) ? new Rect(IconLeft, 0, 18, size.Height) : InNameColumn(e) ? new Rect(NameLeft, 0, name, size.Height) : new Rect(size));
        return size;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (GetValue(InkProperty) is not Brush ink) return;
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip, x = Math.Round(NameWidth(ActualWidth) * dip) / dip;
        for (int i = 1; i < ColumnModel.Count; i++)
        {
            var c = ColumnModel.All[i];
            if (!c.Shown) continue;
            if (!string.IsNullOrEmpty(_texts[i])) CellText.Draw(dc, _texts[i], ink, new Rect(x + CellMargin, 0, Math.Max(0, c.Width - 2 * CellMargin - (c.RightAlign ? ColumnModel.BarRoom : 0)), ActualHeight), c.RightAlign, dip);
            x += c.Width;
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) { base.OnDpiChanged(oldDpi, newDpi); InvalidateVisual(); }

    private static string Attributes(FileAttributes a) =>
        ((a & FileAttributes.ReadOnly) != 0 ? "R" : "") + ((a & FileAttributes.Hidden) != 0 ? "H" : "") +
        ((a & FileAttributes.System) != 0 ? "S" : "") + ((a & FileAttributes.Archive) != 0 ? "A" : "");

    private static string SizeText(FileItem it) =>
        it.IsDrive ? (it.Free >= 0 && it.Size > 0 ? Tr("{0} free of {1}", Format.Size(it.Free), Format.Size(it.Size)) : "")
        : it.IsDir ? (it.FolderSize >= 0 ? Format.Size(it.FolderSize) : "")
        : Format.Size(it.Size);

    protected override void Refresh()
    {
        base.Refresh();
        var it = Item!;
        bool changed = false;
        for (int i = 1; i < ColumnModel.Count; i++)
        {
            var c = ColumnModel.All[i];
            if (!c.Shown) continue;
            string text = c.Id switch
            {
                "date" => it.IsDrive ? "" : Format.Date(it.Modified),
                "orig" => it.Bin?.Original is { } o ? System.IO.Path.GetDirectoryName(o) ?? "" : "",
                "deleted" => it.Bin != null ? Format.Date(it.Bin.Deleted) : "",
                "created" => it.IsDrive ? "" : Format.Date(it.Created),
                "type" => IconCache.TypeNameFast(it),
                "size" => SizeText(it),
                "attrs" => it.IsDrive ? "" : Attributes(it.Attributes),
                "dims" => it.Dimensions ?? Dimensions(it),
                _ => "",
            };
            if (text != _texts[i]) { _texts[i] = text; changed = true; }
        }
        if (changed) InvalidateVisual();
    }

    /// <summary>Image size is read lazily, only for visible rows of an image file, two files at a time.</summary>
    private string Dimensions(FileItem it)
    {
        if (it.IsDir || it.IsDrive || !MediaInfo.IsImage(it.Ext)) return "";
        MediaInfo.RequestDimensions(it);
        return "";
    }
}
