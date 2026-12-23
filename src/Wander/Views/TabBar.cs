using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>State of a tab: current folder and Back / Forward history.</summary>
public sealed class TabState
{
    public string Path { get; set; } = "";
    public List<string> Back { get; } = new();
    public List<string> Forward { get; } = new();
    /// <summary>Selection, scroll and filter of the folder when the tab was left.</summary>
    public ViewState? View { get; set; }
    public string Title => PathUtil.DisplayTitle(Path);

    public void Navigate(string path)
    {
        if (Path.Length > 0 && Path != path) { Back.Add(Path); if (Back.Count > 100) Back.RemoveAt(0); }
        Forward.Clear();
        Path = path;
    }

    /// <summary>Goes back (or forward) several steps at once, keeping both histories consistent.</summary>
    public string? Jump(bool back, int steps)
    {
        string? last = null;
        for (int i = 0; i < steps; i++) { last = back ? GoBack() : GoForward(); if (last == null) break; }
        return last;
    }

    public bool CanBack => Back.Count > 0;
    public bool CanForward => Forward.Count > 0;

    public string? GoBack()
    {
        if (!CanBack) return null;
        Forward.Add(Path);
        Path = Back[^1]; Back.RemoveAt(Back.Count - 1);
        return Path;
    }

    public string? GoForward()
    {
        if (!CanForward) return null;
        Back.Add(Path);
        Path = Forward[^1]; Forward.RemoveAt(Forward.Count - 1);
        return Path;
    }
}

/// <summary>Distributes the width among the tabs (up to 220 px each).</summary>
public sealed class TabPanel : Panel
{
    public const double MaxTab = 220, MinTab = 70;

    public double TabWidth(double available)
    {
        int n = Math.Max(1, InternalChildren.Count);
        return Math.Max(Math.Min(MinTab, available / n), Math.Min(MaxTab, available / n));       // many tabs: narrower, never out of the window
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = TabWidth(availableSize.Width);
        foreach (UIElement c in InternalChildren) c.Measure(new Size(w, availableSize.Height));
        return new Size(Math.Min(availableSize.Width, w * InternalChildren.Count), availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double w = TabWidth(finalSize.Width);
        double x = 0;
        foreach (UIElement c in InternalChildren) { c.Arrange(new Rect(x, 0, w, finalSize.Height)); x += w; }
        return finalSize;
    }
}

/// <summary>Tab bar: open, close, reorder with the mouse. The window buttons float on the right.</summary>
public sealed class TabBar : Grid
{
    private readonly TabPanel _panel = new();
    private readonly Button _add = new() { Content = "", Style = (Style)Application.Current.Resources["IconButton"], Width = 30, Height = 30, ToolTip = Tr("New tab (Ctrl+T)"), Margin = new Thickness(4, 0, 0, 0) };
    public ObservableCollection<TabState> Tabs { get; } = new();
    private TabState? _active;
    private TabState? _dragging;
    private Point _dragStart;
    private bool _dragMoved;

    public event Action<TabState>? TabSelected;
    public event Action<TabState>? TabCloseRequested;
    public event Action? NewTabRequested;
    public event Action<TabState>? TabDuplicateRequested;
    public event Action? ReopenRequested;
    public Func<bool>? CanReopen;
    public event Action? OrderChanged;

    public TabState? Active => _active;

    public TabBar()
    {
        Height = 52;   // the whole row, so the strip above the tabs reaches the top edge of the window
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        WindowChrome.SetIsHitTestVisibleInChrome(_panel, true);
        WindowChrome.SetIsHitTestVisibleInChrome(_add, true);
        var dock = new DockPanel { LastChildFill = false, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 140, 5) };
        SetColumnSpan(dock, 2);
        var holder = new Grid();
        holder.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Auto) });
        _add.Click += (_, _) => NewTabRequested?.Invoke();
        // the tab panel takes the available space, the "+" button follows the last tab
        var lay = new TabLayout(_panel, _add);
        lay.Margin = new Thickness(10, 0, 140, 11);
        lay.VerticalAlignment = VerticalAlignment.Bottom;
        SetColumnSpan(lay, 2);
        // The top of the bar (above the tabs) belongs to the window's title bar and would not react to clicks: a transparent strip as wide
        // as the tabs + "+" catches those clicks and forwards them to the tab (or the "+") under the mouse.
        _topStrip = new Border { Background = Brushes.Transparent, Height = 14, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(10, 0, 0, 0), Cursor = Cursors.Arrow };
        WindowChrome.SetIsHitTestVisibleInChrome(_topStrip, true);
        SetColumnSpan(_topStrip, 2);
        _topStrip.MouseLeftButtonDown += OnTopStripDown;
        _topStrip.MouseMove += (_, e) => HoverTop(e.GetPosition(_panel).X);
        _topStrip.MouseLeave += (_, _) => HoverTop(-1);
        _panel.SizeChanged += (_, _) => _topStrip.Width = Math.Max(0, _panel.ActualWidth + 34);
        Children.Add(_topStrip);
        Children.Add(lay);
        Tabs.CollectionChanged += (_, _) => Rebuild();
    }

    private Border _topStrip = null!;

    private void OnTopStripDown(object sender, MouseButtonEventArgs e) { if (ForwardTopClick(e.GetPosition(_panel).X, e)) e.Handled = true; }

    private UIElement? _hoverTop;

    /// <summary>The strip above the tabs hides the tab below from the mouse: it passes the hover on (x in the tab panel's coordinates, -1 = nothing).</summary>
    internal void HoverTop(double x)
    {
        UIElement? target = null;
        if (x >= _panel.ActualWidth && x >= 0 && x < _panel.ActualWidth + 34) target = _add;
        else if (x >= 0 && x < _panel.ActualWidth)
            foreach (UIElement c in _panel.Children)
            {
                var r = c.TransformToAncestor(_panel).TransformBounds(new Rect(c.RenderSize));
                if (x >= r.Left && x < r.Right) { target = c; break; }
            }
        if (ReferenceEquals(target, _hoverTop)) return;
        void Raise(UIElement el, RoutedEvent ev) => el.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = ev, Source = el });
        if (_hoverTop is Border old) Raise(old, Mouse.MouseLeaveEvent); else _add.ClearValue(Control.BackgroundProperty);
        _hoverTop = target;
        if (target is Border b) Raise(b, Mouse.MouseEnterEvent);
        else if (target == _add) _add.SetResourceReference(Control.BackgroundProperty, "TOverlayBrush");
    }

    /// <summary>A click on the strip above the tabs, at x (in the tab panel's coordinates): acts as a click on the tab or on the "+" below it.</summary>
    internal bool ForwardTopClick(double x, MouseButtonEventArgs? e = null)
    {
        if (x >= 0 && x < _panel.ActualWidth)
        {
            foreach (UIElement c in _panel.Children)
            {
                var r = c.TransformToAncestor(_panel).TransformBounds(new Rect(c.RenderSize));
                if (x < r.Left || x >= r.Right) continue;
                if (c is Border header && header.Tag is TabState)
                {
                    header.RaiseEvent(new MouseButtonEventArgs(e?.MouseDevice ?? Mouse.PrimaryDevice, e?.Timestamp ?? Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent, Source = header });
                    return true;
                }
                return false;
            }
            return false;
        }
        NewTabRequested?.Invoke();
        return true;
    }

    private sealed class TabLayout : Panel
    {
        private readonly TabPanel _tabs; private readonly Button _plus;
        public TabLayout(TabPanel tabs, Button plus) { _tabs = tabs; _plus = plus; Children.Add(tabs); Children.Add(plus); Height = 32; }
        protected override Size MeasureOverride(Size a)
        {
            _plus.Measure(new Size(40, a.Height));
            _tabs.Measure(new Size(Math.Max(0, a.Width - 40), a.Height));
            return new Size(a.Width, 32);
        }
        protected override Size ArrangeOverride(Size f)
        {
            double avail = Math.Max(0, f.Width - 40);
            double w = _tabs.TabWidth(avail) * _tabs.Children.Count;
            w = Math.Min(w, avail);
            _tabs.Arrange(new Rect(0, 0, w, f.Height));
            _plus.Arrange(new Rect(w + 2, 1, 30, 30));
            return f;
        }
    }

    public void SetActive(TabState tab)
    {
        _active = tab;
        UpdateVisuals();
    }

    public void Rebuild()
    {
        _panel.Children.Clear();
        foreach (var t in Tabs) _panel.Children.Add(MakeHeader(t));
        _panel.InvalidateMeasure();
        (_panel.Parent as UIElement)?.InvalidateArrange();
        UpdateVisuals();
    }

    /// <summary>Updates titles and icons (after a navigation).</summary>
    public void UpdateVisuals()
    {
        foreach (Border h in _panel.Children.OfType<Border>())
        {
            var t = (TabState)h.Tag;
            bool active = ReferenceEquals(t, _active);
            h.SetResourceReference(Border.BackgroundProperty, active ? "TRaisedBrush" : "TTransparent");
            if (!active) h.Background = Brushes.Transparent;
            h.SetResourceReference(Border.BorderBrushProperty, active ? "TLineBrush" : "TTransparent");
            if (!active) h.BorderBrush = Brushes.Transparent;
            var grid = (Grid)h.Child;
            var title = grid.Children.OfType<TextBlock>().First();
            title.Text = t.Title;
            title.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            title.SetResourceReference(TextBlock.ForegroundProperty, active ? "TTextBrush" : "TMutedBrush");
            var img = grid.Children.OfType<Image>().First();
            img.Source = ZipFolder.Is(t.Path) ? IconCache.GetFast(new FileItem("", "x.zip", false)) : FolderReader.IsVirtual(t.Path) ? null : IconCache.GetFast(new FileItem(System.IO.Path.GetDirectoryName(t.Path) ?? "", PathUtil.DisplayTitle(t.Path), true));
            System.Windows.Automation.AutomationProperties.SetName(h, t.Title);
            var glyph = grid.Children.OfType<TextBlock>().Last();
            glyph.Text = t.Path == FolderReader.ThisPc ? "\uE770" : t.Path == FolderReader.RecycleBin ? "\uE74D" : FolderReader.IsVirtual(t.Path) ? "\uE839" : "";
            var close = grid.Children.OfType<Border>().First();
            close.Visibility = active || h.IsMouseOver ? Visibility.Visible : Visibility.Collapsed;
            close.Opacity = active ? 1 : close.Opacity;
            h.ToolTip = FolderReader.IsVirtual(t.Path) ? PathUtil.DisplayTitle(t.Path) : t.Path;
        }
    }

    /// <summary>A border that screen readers announce as a tab.</summary>
    private sealed class TabHeader : Border
    {
        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        private sealed class Peer : System.Windows.Automation.Peers.FrameworkElementAutomationPeer
        {
            public Peer(TabHeader owner) : base(owner) { }
            protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.TabItem;
            protected override string GetClassNameCore() => "TabHeader";
        }
    }

    private UIElement MakeHeader(TabState tab)
    {
        var grid = new Grid { Margin = new Thickness(10, 0, 2, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });      // the cross takes its room only while it shows
        var icon = new Image { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, IsHitTestVisible = false };
        Grid.SetColumn(title, 1);
        var close = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Cursor = Cursors.Hand, Opacity = 0.0 };
        var x = new TextBlock { Text = "", FontFamily = Skin.Icons, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        x.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        close.Child = x;
        Grid.SetColumn(close, 2);
        close.MouseEnter += (_, _) => { close.SetResourceReference(Border.BackgroundProperty, "TDangerSoftBrush"); x.SetResourceReference(TextBlock.ForegroundProperty, "TDangerBrush"); };
        close.MouseLeave += (_, _) => { close.Background = Brushes.Transparent; x.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush"); };
        // On press, and handled: the tab header captures the mouse on press (to drag the tab), which used to swallow the release meant for this button.
        close.MouseLeftButtonDown += (_, e) => { e.Handled = true; TabCloseRequested?.Invoke(tab); };
        // This PC, the Recycle Bin and the network have no file icon: the same sign as in the sidebar
        var glyph = new TextBlock { FontFamily = Skin.Icons, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        glyph.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        grid.Children.Add(icon); grid.Children.Add(title); grid.Children.Add(close); grid.Children.Add(glyph);

        var header = new TabHeader { Child = grid, Tag = tab, Height = 30, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Margin = new Thickness(1, 0, 1, 0), Cursor = Cursors.Arrow, Background = Brushes.Transparent };
        WindowChrome.SetIsHitTestVisibleInChrome(header, true);
        header.MouseEnter += (_, _) =>
        {
            close.Opacity = 1; close.Visibility = Visibility.Visible;
            if (!ReferenceEquals(tab, _active)) header.SetResourceReference(Border.BackgroundProperty, "TOverlayBrush");
        };
        header.MouseLeave += (_, _) =>
        {
            close.Opacity = ReferenceEquals(tab, _active) ? 1 : 0;
            close.Visibility = ReferenceEquals(tab, _active) ? Visibility.Visible : Visibility.Collapsed;
            if (!ReferenceEquals(tab, _active)) header.Background = Brushes.Transparent;
        };
        header.MouseLeftButtonDown += (_, e) =>
        {
            _dragging = tab; _dragStart = e.GetPosition(this); _dragMoved = false;
            header.CaptureMouse();
            if (!ReferenceEquals(tab, _active)) TabSelected?.Invoke(tab);
        };
        header.MouseMove += (_, e) =>
        {
            if (_dragging != tab || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(_panel);
            if (!_dragMoved && Math.Abs(e.GetPosition(this).X - _dragStart.X) < 6) return;
            _dragMoved = true;
            double w = _panel.TabWidth(_panel.ActualWidth <= 0 ? 1000 : ActualWidth - 190);
            int target = (int)Math.Max(0, Math.Min(Tabs.Count - 1, Math.Floor(p.X / Math.Max(1, _panel.Children.Count > 0 ? _panel.Children[0].RenderSize.Width : w))));
            int cur = Tabs.IndexOf(tab);
            if (target != cur && cur >= 0) { Tabs.Move(cur, target); OrderChanged?.Invoke(); header.CaptureMouse(); }
        };
        header.MouseLeftButtonUp += (_, _) => { if (_dragging == tab) { _dragging = null; header.ReleaseMouseCapture(); } };
        header.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { TabCloseRequested?.Invoke(tab); e.Handled = true; } };
        var menu = new ContextMenu();
        var dup = new MenuItem { Header = Tr("Duplicate tab") };
        dup.Click += (_, _) => TabDuplicateRequested?.Invoke(tab);
        var cls = new MenuItem { Header = Tr("Close tab") };
        cls.Click += (_, _) => TabCloseRequested?.Invoke(tab);
        var others = new MenuItem { Header = Tr("Close other tabs") };
        others.Click += (_, _) => { foreach (var t in Tabs.Where(t => !ReferenceEquals(t, tab)).ToList()) TabCloseRequested?.Invoke(t); };
        var again = new MenuItem { Header = Tr("Reopen closed tab"), InputGestureText = "Ctrl+Shift+T" };
        again.Click += (_, _) => ReopenRequested?.Invoke();
        menu.Items.Add(dup); menu.Items.Add(cls); menu.Items.Add(others); menu.Items.Add(new Separator()); menu.Items.Add(again);
        menu.Opened += (_, _) => { others.IsEnabled = Tabs.Count > 1; again.IsEnabled = CanReopen?.Invoke() == true; };
        header.ContextMenu = menu;
        return header;
    }
}
