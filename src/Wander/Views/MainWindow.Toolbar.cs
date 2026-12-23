using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Wander.Core;

namespace Wander.Views;

/// <summary>
/// The toolbar in a narrow window (or at a large interface size): the address keeps the room it needs. The filter field shrinks, then hides until
/// Ctrl+F; at last the view and display buttons move into one "…" menu. Before, the address vanished and the last buttons were cut.
/// </summary>
public sealed partial class MainWindow
{
    private const double FilterWidth = 190, FilterMin = 110, CrumbRoom = 230;
    private readonly Button _more = IconBtn("\uE712", Tr("View and display"));
    private Grid? _filterBox;
    private FrameworkElement? _toolGrid, _navRow, _viewSeg;
    private bool _filterTucked;

    private void WireToolbar(Grid tools, FrameworkElement nav, Grid filterBox, FrameworkElement seg)
    {
        _toolGrid = tools; _navRow = nav; _filterBox = filterBox; _viewSeg = seg;
        _more.Visibility = Visibility.Collapsed;
        _more.Click += (_, _) => ShowMoreMenu();
        tools.SizeChanged += (_, e) => { if (e.WidthChanged) FitToolbar(); };
        _filter.IsKeyboardFocusedChanged += (_, _) => FitToolbar();
        _filter.TextChanged += (_, _) => FitToolbar();
    }

    private static double Taken(UIElement e)
    {
        if (e.Visibility == Visibility.Collapsed) { e.Visibility = Visibility.Visible; e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); double w = e.DesiredSize.Width; e.Visibility = Visibility.Collapsed; return w; }
        if (e.DesiredSize.Width <= 0) e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return e.DesiredSize.Width;
    }

    private void FitToolbar()
    {
        if (_toolGrid == null || _toolGrid.ActualWidth <= 0) return;
        // what always stays: Back, Forward, Up, Refresh, the search and the settings
        double room = _toolGrid.ActualWidth - Taken(_navRow!) - 3 * 40, buttons = Taken(_viewSeg!) + Taken(_hiddenBtn) + Taken(_extBtn);
        bool tuck = room - buttons < CrumbRoom;
        double filter = room - (tuck ? Taken(_more) : buttons) - CrumbRoom;
        var show = tuck ? Visibility.Collapsed : Visibility.Visible;
        if (_viewSeg!.Visibility != show)
        {
            _viewSeg.Visibility = _hiddenBtn.Visibility = _extBtn.Visibility = show;
            _more.Visibility = tuck ? Visibility.Visible : Visibility.Collapsed;
        }
        _filterTucked = filter < FilterMin;
        bool used = _filter.IsKeyboardFocused || _filter.Text.Length > 0;
        _filter.Width = filter >= FilterMin ? System.Math.Min(FilterWidth, filter) : 150;
        _filterBox!.Visibility = !_filterTucked || used ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Ctrl+F: also when the field is tucked away.</summary>
    private void FocusFilter()
    {
        if (_filterBox != null) { _filterBox.Visibility = Visibility.Visible; _filterBox.UpdateLayout(); }
        _filter.Focus();
        _filter.SelectAll();
    }

    private void ShowMoreMenu()
    {
        // placed from the card: from the button, the menu would take the inset colors of the toolbar fields
        var card = (UIElement)_toolGrid!.Parent;
        var m = new ContextMenu { PlacementTarget = card, Placement = PlacementMode.Bottom, PlacementRectangle = _more.TransformToAncestor((System.Windows.Media.Visual)card).TransformBounds(new Rect(_more.RenderSize)) };
        void Check(string title, bool on, System.Action run, string keys = "")
        {
            var mi = Item(title, "", run, keys);
            mi.IsChecked = on;
            m.Items.Add(mi);
        }
        string view = AppSettings.Current.View;
        Check(Tr("Details"), view == "details", () => SetView("details"), "Ctrl+1");
        Check(Tr("List"), view == "list", () => SetView("list"), "Ctrl+2");
        Check(Tr("Icons"), view == "icons", () => SetView("icons"), "Ctrl+3");
        m.Items.Add(new Separator());
        Check(Tr("Hidden files"), AppSettings.Current.ShowHidden, ToggleHidden, "Ctrl+H");
        Check(Tr("File extensions"), AppSettings.Current.ShowExtensions, ToggleExtensions);
        if (_filterTucked) { m.Items.Add(new Separator()); m.Items.Add(Item(Tr("Filter this folder"), "\uE71C", FocusFilter, "Ctrl+F")); }
        m.IsOpen = true;
    }
}
