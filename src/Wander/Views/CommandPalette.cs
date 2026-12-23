using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Wander.Views;

/// <summary>A palette entry. <paramref name="Id"/> is the English title, stable across UI languages (used by custom shortcuts).</summary>
public sealed record PaletteItem(string Title, string Group, string Keys, Action Run, string Glyph = "\uE768", bool Enabled = true, string Id = "");

/// <summary>Command palette (Ctrl+K): every Wander action, favorite folders, drives, and "Run" for the rest.</summary>
public sealed class CommandPalette : Grid
{
    private readonly TextBox _box = new() { Height = 44, FontSize = 16, Padding = new Thickness(14, 0, 14, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ListBox _list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, MaxHeight = 380 };
    private readonly Func<IEnumerable<PaletteItem>> _items;
    private readonly Func<string, IEnumerable<PaletteItem>> _extra;
    private readonly Action _closed;
    private List<PaletteItem> _all = new();
    private readonly Border _card;

    public CommandPalette(Func<IEnumerable<PaletteItem>> items, Func<string, IEnumerable<PaletteItem>> extra, Action closed, string? placeholder = null)
    {
        _items = items; _extra = extra; _closed = closed; placeholder ??= Tr("Type a command, a folder or a program…");
        SetResourceReference(BackgroundProperty, "TSmokeBrush");
        MouseDown += (_, e) => { if (e.OriginalSource == this) Close(); };

        var card = _card = new Border { Style = (Style)Application.Current.Resources["Card"], Width = 600, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 80, 0, 0), Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["SoftShadow"] };
        var stack = new StackPanel();
        var hint = new TextBlock { Text = placeholder, Margin = new Thickness(16, 0, 0, 0), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, FontSize = 16 };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
        var boxHost = new Grid { Margin = new Thickness(8) };
        boxHost.Children.Add(_box); boxHost.Children.Add(hint);
        stack.Children.Add(boxHost);
        _list.Style = (Style)Application.Current.Resources["WanderList"];
        _list.Margin = new Thickness(6, 0, 6, 8);
        _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        _list.ItemContainerStyle = (Style)Application.Current.Resources["WanderRow"];
        _list.ItemTemplate = Template();
        stack.Children.Add(_list);
        card.Child = stack;
        Children.Add(card);

        System.Windows.Automation.AutomationProperties.SetName(_box, placeholder);
        _box.TextChanged += (_, _) => { hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Refresh(); };
        _box.PreviewKeyDown += OnKey;
        _list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) is ListBoxItem) Accept();
        };
    }

    private static DataTemplate Template()
    {
        var t = new DataTemplate();
        var f = new FrameworkElementFactory(typeof(PaletteRow));
        t.VisualTree = f;
        return t;
    }

    public void Open()
    {
        _all = _items().ToList();
        Visibility = Visibility.Visible;
        _box.Text = "";
        Refresh();
        _box.Focus();
        Keyboard.Focus(_box);
        Motion.Enter(this, ms: 120);
        Motion.Enter(_card, dy: -12);
    }

    public void Close()
    {
        if (Visibility != Visibility.Visible) return;
        Visibility = Visibility.Collapsed;
        _closed();
    }

    private void Refresh()
    {
        string q = _box.Text.Trim();
        IEnumerable<PaletteItem> result;
        if (q.Length == 0) result = _all.Where(i => i.Enabled).Take(60);
        else
        {
            var tokens = Normalize(q).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            result = _all.Where(i => i.Enabled).Select(i => (Item: i, Score: Score(i, tokens))).Where(x => x.Score > 0)
                         .OrderByDescending(x => x.Score).Select(x => x.Item).Take(40).ToList();
            result = result.Concat(_extra(q));
        }
        var list = result.ToList();
        _list.ItemsSource = list;
        if (list.Count > 0) _list.SelectedIndex = 0;
    }

    private static int Score(PaletteItem i, string[] tokens)
    {
        string title = Normalize(i.Title), hay = title + " " + Normalize(i.Group);
        int score = 0;
        foreach (var t in tokens)
        {
            int idx = hay.IndexOf(t, StringComparison.Ordinal);
            if (idx < 0) return 0;
            score += 100 - Math.Min(idx, 60) + (idx == 0 || hay[idx - 1] == ' ' ? 40 : 0);
        }
        return score - Math.Min(title.Length, 80) / 4;
    }

    /// <summary>Lower case without accents: "Éléments" finds "elements".</summary>
    public static string Normalize(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); e.Handled = true; break;
            case Key.Down: Move(1); e.Handled = true; break;
            case Key.Up: Move(-1); e.Handled = true; break;
            case Key.PageDown: Move(8); e.Handled = true; break;
            case Key.PageUp: Move(-8); e.Handled = true; break;
            case Key.Enter: Accept(); e.Handled = true; break;
        }
    }

    private void Move(int d)
    {
        int n = _list.Items.Count;
        if (n == 0) return;
        _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + d, 0, n - 1);
        _list.ScrollIntoView(_list.SelectedItem);
    }

    private void Accept()
    {
        if (_list.SelectedItem is not PaletteItem it) return;
        Close();
        Dispatcher.BeginInvoke(it.Run, System.Windows.Threading.DispatcherPriority.Input);
    }

    private sealed class PaletteRow : Grid
    {
        private readonly TextBlock _icon = new() { FontFamily = Skin.Icons, FontSize = 15, Width = 30, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 14 };
        private readonly TextBlock _group = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Margin = new Thickness(10, 0, 0, 0) };
        private readonly TextBlock _keys = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Margin = new Thickness(12, 0, 16, 0), MinWidth = 70 };

        public PaletteRow()
        {
            Height = 36;
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _icon.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            _group.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
            _keys.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            SetColumn(_title, 1); SetColumn(_group, 2); SetColumn(_keys, 3);
            Children.Add(_icon); Children.Add(_title); Children.Add(_group); Children.Add(_keys);
            DataContextChanged += (_, e) =>
            {
                if (e.NewValue is not PaletteItem p) return;
                _icon.Text = p.Glyph; _title.Text = p.Title; _group.Text = p.Group; _keys.Text = Wander.Services.KeyNames.Local(p.Keys);
            };
        }
    }
}
