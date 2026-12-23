using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Wander.Core;

namespace Wander.Views;

/// <summary>Column header of the Details view: sort on click, resize by dragging, columns shown from the right-click menu.</summary>
public sealed class FileHeader : Border
{
    private readonly Grid _grid = new();
    private readonly ColumnDefinition[] _cols = new ColumnDefinition[ColumnModel.Count];
    private readonly TextBlock[] _titles = new TextBlock[ColumnModel.Count];
    private readonly FrameworkElement[] _cells = new FrameworkElement[ColumnModel.Count];
    public event Action<string>? SortRequested;

    private readonly Func<(string Column, bool Descending)> _sort;

    /// <param name="sort">The sort of the folder shown (it is remembered per folder).</param>
    public FileHeader(Func<(string Column, bool Descending)> sort)
    {
        _sort = sort;
        SetResourceReference(BackgroundProperty, "TPanelBrush");
        SetResourceReference(BorderBrushProperty, "TLineBrush");
        BorderThickness = new Thickness(0, 0, 0, 1);
        Height = 32;
        Child = _grid;
        for (int i = 0; i < ColumnModel.Count; i++)
        {
            _cols[i] = new ColumnDefinition();
            _grid.ColumnDefinitions.Add(_cols[i]);
            var def = ColumnModel.All[i];
            var cell = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var tb = new TextBlock
            {
                FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
                Margin = i == 0 ? new Thickness(44, 0, 8, 0) : new Thickness(8, 0, def.RightAlign ? 8 + ColumnModel.BarRoom : 8, 0),
                TextAlignment = def.RightAlign ? TextAlignment.Right : TextAlignment.Left,
                TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false,
            };
            _titles[i] = tb;
            cell.Children.Add(tb);
            if (i > 0)
            {
                var thumb = new Thumb { Width = 7, HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.SizeWE };
                var tf = new FrameworkElementFactory(typeof(Border)); tf.SetValue(Border.BackgroundProperty, Brushes.Transparent);
                thumb.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = tf };
                var captured = def;
                thumb.DragDelta += (_, e) =>
                {
                    captured.Width = Math.Max(captured.MinWidth, captured.Width - e.HorizontalChange);
                    ColumnModel.Commit();
                };
                var line = new Border { Width = 1, Margin = new Thickness(0, 8, 0, 8), HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
                line.SetResourceReference(Border.BackgroundProperty, "TLineBrush");
                cell.Children.Add(line);
                cell.Children.Add(thumb);
            }
            string id = def.Id;
            if (def.Sortable) cell.MouseLeftButtonUp += (_, _) => SortRequested?.Invoke(id);
            else cell.Cursor = Cursors.Arrow;
            Grid.SetColumn(cell, i);
            _cells[i] = cell;
            _grid.Children.Add(cell);
        }
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ContextMenu = BuildMenu();
        ContextMenuOpening += (_, _) => ContextMenu = BuildMenu();
        Loaded += (_, _) => { ColumnModel.Changed += Update; AppSettings.Changed += Update; Update(); };
        Unloaded += (_, _) => { ColumnModel.Changed -= Update; AppSettings.Changed -= Update; };
    }

    private ContextMenu BuildMenu()
    {
        var m = new ContextMenu();
        foreach (var c in ColumnModel.All)
        {
            if (c.Id == "name" || c.BinOnly) continue;
            var item = new MenuItem { Header = c.Title, IsCheckable = true, IsChecked = c.Visible, StaysOpenOnClick = true };
            var cc = c;
            item.Click += (_, _) => { cc.Visible = item.IsChecked; ColumnModel.Commit(); };
            m.Items.Add(item);
        }
        m.Items.Add(new Separator());
        var group = new MenuItem { Header = Tr("Group by") };
        foreach (var mode in Grouping.Modes)
        {
            string md = mode;
            var gi = new MenuItem { Header = GroupName(md), IsCheckable = true, IsChecked = AppSettings.Current.GroupBy == md };
            gi.Click += (_, _) => { AppSettings.Current.GroupBy = md; AppSettings.Notify(); };
            group.Items.Add(gi);
        }
        m.Items.Add(group);
        return m;
    }

    public static string GroupName(string mode) => mode switch
    {
        "type" => Tr("Type"), "date" => Tr("Date modified"), "size" => Tr("Size"), _ => Tr("(None)"),
    };

    public void Update()
    {
        var s = AppSettings.Current;
        _cols[0].Width = new GridLength(1000, GridUnitType.Star);
        _cols[0].MinWidth = ColumnModel.All[0].MinWidth;
        _cols[0].MaxWidth = ColumnModel.NameMaxWidth;
        for (int i = 0; i < ColumnModel.Count; i++)
        {
            var c = ColumnModel.All[i];
            if (i > 0) _cols[i].Width = new GridLength(c.Shown ? c.Width : 0);
            _cells[i].Visibility = c.Shown ? Visibility.Visible : Visibility.Collapsed;
            var (sortCol, sortDesc) = _sort();
            bool sorted = sortCol == c.Id;
            _titles[i].Text = c.Title + (sorted ? (sortDesc ? "  ▼" : "  ▲") : "");
            _titles[i].SetResourceReference(TextBlock.ForegroundProperty, sorted ? "TLinkBrush" : "TMutedBrush");
        }
    }
}
