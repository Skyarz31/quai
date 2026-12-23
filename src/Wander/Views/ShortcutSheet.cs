using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Wander.Services;

namespace Wander.Views;

/// <summary>Every keyboard shortcut on one page, over the window (F1 or "?"). The user's own (keys.json) come first.</summary>
public sealed class ShortcutSheet : Grid
{
    /// <summary>Groups of (what it does, keys). Alternatives are separated by " / ".</summary>
    internal static (string Title, (string What, string Keys)[] Rows)[] Groups() => new[]
    {
        (Tr("Move around"), new[]
        {
            (Tr("Back / Forward"), "Alt+Left / Alt+Right"), (Tr("Parent folder"), "Alt+Up / Backspace"), (Tr("Type a path"), "Ctrl+L / F4"),
            (Tr("Refresh"), "F5"), (Tr("New tab"), "Ctrl+T"), (Tr("Close tab"), "Ctrl+W"), (Tr("Next tab"), "Ctrl+Tab"), (Tr("New window"), "Ctrl+N"),
        }),
        (Tr("Find"), new[]
        {
            (Tr("Command palette"), "Ctrl+K"), (Tr("Filter this folder"), "Ctrl+F"), (Tr("Search in subfolders"), "Ctrl+E"), (Tr("Run a program"), "Ctrl+Shift+R"),
        }),
        (Tr("Files"), new[]
        {
            (Tr("Open"), "Enter"), (Tr("Quick look"), "Space"), (Tr("Rename"), "F2"), (Tr("New folder"), "Ctrl+Shift+N"),
            (Tr("Copy"), "Ctrl+C"), (Tr("Cut"), "Ctrl+X"), (Tr("Paste"), "Ctrl+V"), (Tr("Undo"), "Ctrl+Z"), (Tr("Redo"), "Ctrl+Y"),
            (Tr("Delete (Recycle Bin)"), "Del"), (Tr("Delete permanently"), "Shift+Del"), (Tr("Copy path"), "Ctrl+Shift+C"), (Tr("Properties"), "Alt+Enter"),
            (Tr("Windows menu"), "Shift+F10"),
        }),
        (Tr("Selection"), new[]
        {
            (Tr("Select all"), "Ctrl+A"), (Tr("Select none"), "Esc"), (Tr("Invert selection"), "Num *"), (Tr("Select by pattern…"), "Num +"), (Tr("Deselect by pattern…"), "Num -"),
        }),
        (Tr("View"), new[]
        {
            (Tr("Details, List, Icons"), "Ctrl+1 / Ctrl+2 / Ctrl+3"), (Tr("Icon size"), "Ctrl+Plus / Ctrl+Minus"), (Tr("Hidden files"), "Ctrl+H"), (Tr("Sidebar"), "Ctrl+B"),
            (Tr("Preview"), "Alt+P"), (Tr("Settings"), "Ctrl+,"), (Tr("Keyboard shortcuts"), "F1 / ?"),
        }),
        (Tr("Dual pane"), new[]
        {
            (Tr("Show or hide"), "F3"), (Tr("Switch pane"), "Tab"), (Tr("Copy to the other pane"), "F5"), (Tr("Move to the other pane"), "F6"),
        }),
    };

    private readonly Border _card;
    private readonly Grid _columns = new();
    private readonly ScrollViewer _scroll;
    private readonly Action _closed;
    private readonly List<(string Title, (string What, string Keys)[] Rows)> _groups = new();
    private int _shown;

    public bool IsOpen { get; private set; }

    public ShortcutSheet(Action customize, Action closed)
    {
        _closed = closed;
        SetResourceReference(BackgroundProperty, "TSmokeBrush");
        Visibility = Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(this, Tr("Keyboard shortcuts"));
        MouseDown += (_, e) => { if (ReferenceEquals(e.OriginalSource, this)) Close(); };

        var title = new TextBlock { Text = Tr("Keyboard shortcuts"), FontSize = 22, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TTextBrush");
        var close = new Button { Content = "\uE711", Style = (Style)Application.Current.Resources["IconButton"], ToolTip = Tr("Close"), FontSize = 12 };
        System.Windows.Automation.AutomationProperties.SetName(close, Tr("Close"));
        close.Click += (_, _) => Close();
        var edit = new Button { Content = Tr("Customize…"), Style = (Style)Application.Current.Resources["WanderButton"], Margin = new Thickness(0, 0, 8, 0) };
        edit.Click += (_, _) => { Close(); customize(); };
        var head = new DockPanel { Margin = new Thickness(28, 20, 18, 12) };
        DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(edit, Dock.Right);
        head.Children.Add(close); head.Children.Add(edit); head.Children.Add(title);

        _columns.Margin = new Thickness(28, 0, 28, 22);
        _scroll = new ScrollViewer { Content = _columns, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var body = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        body.Children.Add(head); body.Children.Add(_scroll);
        _card = new Border
        {
            Style = (Style)Application.Current.Resources["Card"], CornerRadius = new CornerRadius(20), Child = body, MaxWidth = 1040, Margin = new Thickness(28),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Focusable = true, FocusVisualStyle = null,
            Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["SoftShadow"],
        };
        Children.Add(_card);
        SizeChanged += (_, _) => Arrange();
    }

    /// <param name="own">The user's shortcuts: command and keys.</param>
    public void Open(IEnumerable<(string What, string Keys)> own)
    {
        _groups.Clear();
        var mine = own.ToArray();
        if (mine.Length > 0) _groups.Add((Tr("Your shortcuts"), mine));
        _groups.AddRange(Groups());
        _shown = 0;
        IsOpen = true;
        Visibility = Visibility.Visible;
        Arrange();
        _scroll.ScrollToTop();
        _card.Focus();
        Motion.Enter(this, ms: 140);
        Motion.Enter(_card, dy: 18, ms: 220);
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _closed();
        Motion.Leave(this, () => { if (!IsOpen) Visibility = Visibility.Collapsed; });
    }

    /// <summary>The window hands its keys over while the page is open; everything else is ignored so nothing happens to the files behind it.</summary>
    public void OnKey(Key key)
    {
        switch (key)
        {
            case Key.Escape: case Key.F1: Close(); break;
            case Key.Down: _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + 40); break;
            case Key.Up: _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - 40); break;
            case Key.PageDown: _scroll.PageDown(); break;
            case Key.PageUp: _scroll.PageUp(); break;
        }
    }

    /// <summary>As many columns as the window has room for; each group goes to the shortest one.</summary>
    private void Arrange()
    {
        if (!IsOpen || ActualWidth <= 0) return;
        int n = Math.Clamp((int)((Math.Min(ActualWidth, 1096) - 112) / 270), 1, 3);
        if (n == _shown) return;
        _shown = n;
        _columns.Children.Clear(); _columns.ColumnDefinitions.Clear();
        var stacks = new StackPanel[n];
        var rows = new double[n];
        for (int i = 0; i < n; i++)
        {
            _columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 320 });
            stacks[i] = new StackPanel { Margin = new Thickness(i == 0 ? 0 : 16, 0, i == n - 1 ? 0 : 16, 0), MinWidth = 236 };
            SetColumn(stacks[i], i);
            _columns.Children.Add(stacks[i]);
        }
        foreach (var (title, lines) in _groups)
        {
            int to = Array.IndexOf(rows, rows.Min());
            var t = new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 6) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TLinkBrush");
            stacks[to].Children.Add(t);
            foreach (var (what, keys) in lines) stacks[to].Children.Add(Line(what, keys));
            rows[to] += lines.Length + 1.5;
        }
    }

    private static UIElement Line(string what, string keys)
    {
        var row = new DockPanel { MinHeight = 28 };
        var caps = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var alternatives = keys.Split(" / ");
        for (int i = 0; i < alternatives.Length; i++)
        {
            if (i > 0) caps.Children.Add(new Border { Width = 6 });
            foreach (var key in alternatives[i].Split('+', StringSplitOptions.RemoveEmptyEntries))
                caps.Children.Add(Cap(key == "Num " ? "Num +" : key switch { "Plus" => "+", "Minus" => "−", _ => KeyNames.Local(key) }));
        }
        DockPanel.SetDock(caps, Dock.Right);
        var text = new TextBlock { Text = what, FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 10, 3) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TTextBrush");
        row.Children.Add(caps); row.Children.Add(text);
        return row;
    }

    private static UIElement Cap(string key)
    {
        var t = new TextBlock { Text = key, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        var b = new Border { Child = t, MinWidth = 22, Height = 22, Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1, 1, 1, 2) };
        b.SetResourceReference(Border.BackgroundProperty, "TBgBrush");
        b.SetResourceReference(Border.BorderBrushProperty, "TLineBrush");
        return b;
    }
}
