using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Quai.Core;

namespace Quai.Views;

/// <summary>En-tête de colonnes de la vue Détails : tri au clic, redimensionnement par glisser, colonnes affichables au clic droit.</summary>
public sealed class FileHeader : Border
{
    private readonly Grid _grid = new();
    private readonly ColumnDefinition[] _cols = new ColumnDefinition[4];
    private readonly TextBlock[] _titles = new TextBlock[4];
    private readonly FrameworkElement[] _cells = new FrameworkElement[4];
    public event Action<string>? SortRequested;

    public FileHeader()
    {
        SetResourceReference(BackgroundProperty, "TPanelBrush");
        SetResourceReference(BorderBrushProperty, "TLineBrush");
        BorderThickness = new Thickness(0, 0, 0, 1);
        Height = 32;
        Child = _grid;
        for (int i = 0; i < 4; i++)
        {
            _cols[i] = new ColumnDefinition();
            _grid.ColumnDefinitions.Add(_cols[i]);
            var def = ColumnModel.All[i];
            var cell = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var tb = new TextBlock
            {
                FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
                Margin = i == 0 ? new Thickness(44, 0, 8, 0) : new Thickness(8, 0, 8, 0),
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
            cell.MouseLeftButtonUp += (_, _) => SortRequested?.Invoke(id);
            Grid.SetColumn(cell, i);
            _cells[i] = cell;
            _grid.Children.Add(cell);
        }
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
            if (c.Id == "name") continue;
            var item = new MenuItem { Header = c.Title, IsCheckable = true, IsChecked = c.Visible, StaysOpenOnClick = true };
            var cc = c;
            item.Click += (_, _) => { cc.Visible = item.IsChecked; ColumnModel.Commit(); };
            m.Items.Add(item);
        }
        return m;
    }

    public void Update()
    {
        var s = AppSettings.Current;
        _cols[0].Width = new GridLength(1, GridUnitType.Star);
        _cols[0].MinWidth = ColumnModel.All[0].MinWidth;
        for (int i = 0; i < 4; i++)
        {
            var c = ColumnModel.All[i];
            if (i > 0) _cols[i].Width = new GridLength(c.Visible ? c.Width : 0);
            _cells[i].Visibility = c.Visible ? Visibility.Visible : Visibility.Collapsed;
            bool sorted = s.SortColumn == c.Id;
            _titles[i].Text = c.Title + (sorted ? (s.SortDescending ? "  ▼" : "  ▲") : "");
            _titles[i].SetResourceReference(TextBlock.ForegroundProperty, sorted ? "TAccentBrush" : "TMutedBrush");
        }
    }
}
