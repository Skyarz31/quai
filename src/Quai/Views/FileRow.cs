using System;
using System.Windows;
using System.Windows.Controls;
using Quai.Core;
using System.IO;
using Quai.Services;

namespace Quai.Views;

/// <summary>A row of the Details view. Its columns are those of the header (ColumnModel).</summary>
public sealed class FileRow : FileVisual
{
    private readonly TextBlock[] _cells = new TextBlock[ColumnModel.Count];
    private readonly ColumnDefinition[] _cols = new ColumnDefinition[ColumnModel.Count];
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
        for (int i = 0; i < ColumnModel.Count; i++) { _cols[i] = new ColumnDefinition(); ColumnDefinitions.Add(_cols[i]); }
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });   // absorbs the room the name column does not take

        var nameGrid = new Grid { Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Icon.Width = 18; Icon.Height = 18; Icon.HorizontalAlignment = HorizontalAlignment.Left;
        nameGrid.Children.Add(Icon);
        SetColumn(NameText, 1); SetColumn(Edit, 1);
        nameGrid.Children.Add(NameText); nameGrid.Children.Add(Edit);
        Children.Add(nameGrid);

        SetColumnSpan(nameGrid, 1);
        AddDropMarker();
        SetColumnSpan(Children[Children.Count - 1], ColumnModel.Count + 1);

        ApplyColumns();
        Loaded += (_, _) => { ColumnModel.Changed += ApplyColumns; ApplyColumns(); };
        Unloaded += (_, _) => ColumnModel.Changed -= ApplyColumns;
    }

    /// <summary>Where the row's real content ends: the room to its right is empty space, not part of the file.</summary>
    public double ContentWidth => ColumnDefinitions.Count > 0 ? Math.Min(ActualWidth, ColumnDefinitions[ColumnDefinitions.Count - 1].Offset) : ActualWidth;

    private void ApplyColumns()
    {
        Height = RowHeight;
        _cols[0].Width = new GridLength(1000, GridUnitType.Star);
        _cols[0].MinWidth = ColumnModel.All[0].MinWidth;
        _cols[0].MaxWidth = ColumnModel.NameMaxWidth;
        for (int i = 1; i < ColumnModel.Count; i++)
        {
            var c = ColumnModel.All[i];
            _cols[i].Width = new GridLength(c.Shown ? c.Width : 0);
            if (!c.Shown && _cells[i] == null) continue;   // cells exist only for columns that have been shown (a row costs less to build)
            if (_cells[i] == null)
            {
                _cells[i] = Cell(c.RightAlign);
                SetColumn(_cells[i], i);
                Children.Insert(1, _cells[i]);   // above the name, below the drop / label / cloud markers
            }
            _cells[i].Visibility = c.Shown ? Visibility.Visible : Visibility.Collapsed;
        }
        if (Item != null) Refresh();
    }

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
        for (int i = 1; i < ColumnModel.Count; i++)
        {
            var c = ColumnModel.All[i];
            if (!c.Shown || _cells[i] == null) continue;
            _cells[i].Text = c.Id switch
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
        }
    }

    /// <summary>Image size is read lazily, only for visible rows of an image file, two files at a time.</summary>
    private string Dimensions(FileItem it)
    {
        if (it.IsDir || it.IsDrive || !MediaInfo.IsImage(it.Ext)) return "";
        MediaInfo.RequestDimensions(it);
        return "";
    }
}
