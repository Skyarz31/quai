using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// "Analyze disk usage": folders sorted by size (double-click to drill down), the largest files, and exact duplicates.
/// It only reads: deleting from here goes through the Recycle Bin and asks first.
/// </summary>
public sealed class DiskUsageWindow
{
    private readonly Window _w;
    private readonly Action<string> _navigate;
    private readonly string _root;
    private readonly CancellationTokenSource _cts = new();
    private readonly TextBlock _title = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _sub = new() { FontSize = 12.5 };
    private readonly ProgressBar _bar = new() { IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 8, 0, 0) };
    private readonly ListBox _list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly Button _up = new() { Content = "\uE74A", FontFamily = Skin.Icons, Width = 32, Height = 32, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _tabFolders, _tabFiles, _tabDupes;
    private DiskUsageResult? _scan;
    private List<DuplicateGroup>? _dupes;
    private DuNode? _node;
    private string _mode = "folders";

    /// <param name="recycle">Moves files to the Recycle Bin through the queue, with undo.</param>
    public static void Show(Window owner, string folder, Action<string> navigate, Action<List<string>> recycle, bool duplicates = false) => new DiskUsageWindow(owner, folder, navigate, recycle, duplicates);

    private readonly Action<List<string>> _recycle;
    private readonly Button _keepOne;

    private DiskUsageWindow(Window owner, string folder, Action<string> navigate, Action<List<string>> recycle, bool duplicates)
    {
        _recycle = recycle;
        if (duplicates) _mode = "dupes";
        _keepOne = Dialogs.MakeButton(Tr("Keep one of each…"), (Style)Application.Current.Resources["WanderButton"]);
        _keepOne.Click += (_, _) => KeepOne();
        _keepOne.HorizontalAlignment = HorizontalAlignment.Right; _keepOne.Visibility = Visibility.Collapsed;
        _navigate = navigate; _root = folder;
        _w = Dialogs.Create(owner, Tr("Disk usage"), 760);
        _w.SizeToContent = SizeToContent.Manual; _w.Height = 640; _w.MinWidth = 560; _w.MinHeight = 380;
        _w.ResizeMode = ResizeMode.CanResize;
        var wander = (Style)Application.Current.Resources["WanderButton"];
        _up.Style = (Style)Application.Current.Resources["IconButton"];
        _tabFolders = Tab(Tr("Folders"), "folders"); _tabFiles = Tab(Tr("Largest files"), "files"); _tabDupes = Tab(Tr("Duplicates"), "dupes");

        var root = new Grid { Margin = new Thickness(20, 16, 20, 14) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(_up);
        var ts = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(ts, 1);
        _sub.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        ts.Children.Add(_title); ts.Children.Add(_sub); head.Children.Add(ts);
        root.Children.Add(head);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 6) };
        Grid.SetRow(tabs, 1);
        tabs.Children.Add(_tabFolders); tabs.Children.Add(_tabFiles); tabs.Children.Add(_tabDupes);
        root.Children.Add(tabs);
        _list.Style = (Style)Application.Current.Resources["WanderList"];
        _list.ItemContainerStyle = (Style)Application.Current.Resources["WanderRow"];
        _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        Grid.SetRow(_list, 2); root.Children.Add(_list);
        var foot = new StackPanel { Margin = new Thickness(0, 6, 0, 0) }; Grid.SetRow(foot, 3);
        foot.Children.Add(_bar);
        foot.Children.Add(_keepOne);
        root.Children.Add(foot);
        _w.Content = root;

        _up.Click += (_, _) => { if (_node?.Parent != null) { _node = _node.Parent; Render(); } };
        _list.MouseDoubleClick += (_, _) => Activate();
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Activate(); e.Handled = true; }
            else if (e.Key == Key.Back && _node?.Parent != null) { _node = _node.Parent; Render(); e.Handled = true; }
            else if (e.Key == Key.Delete) { DeleteSelected(); e.Handled = true; }
        };
        _w.Closed += (_, _) => _cts.Cancel();
        _w.Loaded += (_, _) => Start();
        _w.Show();
    }

    private Button Tab(string text, string mode)
    {
        var b = new Button { Content = text, Style = (Style)Application.Current.Resources["WanderButton"], Margin = new Thickness(0, 0, 6, 0), MinWidth = 100 };
        b.Click += (_, _) => { _mode = mode; Render(); if (mode == "dupes" && _dupes == null) StartDuplicates(); };
        return b;
    }

    private async void Start()
    {
        _title.Text = PathUtil.DisplayTitle(_root);
        _sub.Text = Tr("Scanning…");
        try
        {
            _scan = await DiskUsage.ScanAsync(_root, _cts.Token, files => _w.Dispatcher.BeginInvoke(() => { if (_scan == null) _sub.Text = Tr("Scanning… {0} files", files.ToString("N0")); }));      // the last one can come after the end
            _node = _scan.Root;
            _bar.Visibility = Visibility.Collapsed;
            Render();
            if (_mode == "dupes") StartDuplicates();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _sub.Text = ex.Message; _bar.Visibility = Visibility.Collapsed; }
    }

    private async void StartDuplicates()
    {
        if (_scan == null) return;
        _bar.Visibility = Visibility.Visible; _bar.IsIndeterminate = false; _bar.Maximum = 1; _bar.Value = 0;
        _sub.Text = Tr("Looking for duplicates…");
        try
        {
            _dupes = await System.Threading.Tasks.Task.Run(() => DiskUsage.FindDuplicates(_scan, _cts.Token, (d, t) => _w.Dispatcher.BeginInvoke(() => { _bar.Maximum = t; _bar.Value = d; })));
            _bar.Visibility = Visibility.Collapsed;
            Render();
        }
        catch (OperationCanceledException) { }
    }

    private static Brush Muted() => (Brush)Application.Current.Resources["TMutedBrush"];

    private void Render()
    {
        if (_scan == null || _node == null) return;
        foreach (var (b, m) in new[] { (_tabFolders, "folders"), (_tabFiles, "files"), (_tabDupes, "dupes") })
            b.Style = (Style)Application.Current.Resources[_mode == m ? "AccentButton" : "WanderButton"];
        _up.IsEnabled = _mode == "folders" && _node.Parent != null;
        _up.Visibility = _mode == "folders" ? Visibility.Visible : Visibility.Collapsed;
        _keepOne.Visibility = _mode == "dupes" && _dupes is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        var rows = new List<UIElement>();
        switch (_mode)
        {
            case "folders":
                _title.Text = _node.Path;
                _sub.Text = $"{Format.Size(_node.Size)} · {Format.Count((int)Math.Min(int.MaxValue, _node.Files), "file", "files")}";
                foreach (var c in _node.Children.Take(500)) rows.Add(Row("\uE8B7", c.Name, Format.Size(c.Size), _node.Size > 0 ? (double)c.Size / _node.Size : 0, c));
                if (_node.OwnFiles > 0) rows.Add(Row("\uE8A5", Tr("{0} files in this folder", _node.OwnFiles), Format.Size(_node.OwnSize), _node.Size > 0 ? (double)_node.OwnSize / _node.Size : 0, null));
                break;
            case "files":
                _title.Text = Tr("Largest files in {0}", PathUtil.DisplayTitle(_root));
                _sub.Text = Tr("The {0} biggest files", _scan.Largest.Count);
                foreach (var f in _scan.Largest) rows.Add(Row("\uE8A5", Path.GetFileName(f.Path), Format.Size(f.Size), _scan.Largest.Count > 0 ? (double)f.Size / _scan.Largest[0].Size : 0, f, Path.GetDirectoryName(f.Path)));
                break;
            default:
                _title.Text = Tr("Duplicate files in {0}", PathUtil.DisplayTitle(_root));
                if (_dupes == null) { _sub.Text = Tr("Looking for duplicates…"); break; }
                long wasted = _dupes.Sum(d => d.Wasted);
                _sub.Text = _dupes.Count == 0 ? Tr("No duplicates found (files over 64 KB).") : Tr("{0} groups, {1} could be freed (keep one copy of each)", _dupes.Count, Format.Size(wasted));
                foreach (var g in _dupes.Take(300))
                {
                    rows.Add(new TextBlock { Text = Tr("{0} × {1}", g.Paths.Count, Format.Size(g.Size)), FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 10, 0, 2), IsHitTestVisible = false, Tag = "header" });
                    foreach (var p in g.Paths) rows.Add(Row("\uE8A5", Path.GetFileName(p), "", 0, p, Path.GetDirectoryName(p)));
                }
                break;
        }
        _list.Items.Clear();
        foreach (var r in rows)
        {
            var item = new ListBoxItem { Content = r, Tag = (r as FrameworkElement)?.Tag };
            if (r is TextBlock) { item.IsEnabled = false; item.Opacity = 1; }
            _list.Items.Add(item);
        }
    }

    private static FrameworkElement Row(string glyph, string name, string size, double fraction, object? tag, string? sub = null)
    {
        var g = new Grid { Height = sub == null ? 36 : 44, Tag = tag };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        var icon = new TextBlock { Text = glyph, FontFamily = Skin.Icons, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.8 };
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(sp, 1);
        sp.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13.5 });
        if (sub != null) { var t = new TextBlock { Text = sub, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis }; t.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush"); sp.Children.Add(t); }
        var bar = new Border { Height = 8, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), Opacity = 0.18 };
        bar.SetResourceReference(Border.BackgroundProperty, "TTextBrush");
        var fill = new Border { Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left };
        fill.SetResourceReference(Border.BackgroundProperty, "TAccentBrush");
        var barHost = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) }; Grid.SetColumn(barHost, 2);
        barHost.Children.Add(bar); bar.Margin = new Thickness(0);
        barHost.Children.Add(fill);
        barHost.SizeChanged += (_, e) => fill.Width = Math.Max(2, e.NewSize.Width * Math.Min(1, fraction));
        var sz = new TextBlock { Text = size, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), FontSize = 13 }; Grid.SetColumn(sz, 3);
        g.Children.Add(icon); g.Children.Add(sp);
        if (fraction > 0 || size.Length > 0) { g.Children.Add(barHost); g.Children.Add(sz); }
        return g;
    }

    /// <summary>The files to give up so that one of each group stays: the oldest, which is the original more often than not.</summary>
    internal static List<string> Extra(IEnumerable<DuplicateGroup> groups) => groups.SelectMany(g =>
        g.Paths.Where(PathUtil.Exists).OrderBy(p => { try { return System.IO.File.GetCreationTimeUtc(PathUtil.ToLong(p)); } catch { return DateTime.MaxValue; } }).ThenBy(p => p.Length).Skip(1)).ToList();

    private void KeepOne()
    {
        if (_dupes == null) return;
        var extra = Extra(_dupes);
        if (extra.Count == 0) return;
        if (!Dialogs.Confirm(_w, Tr("Keep one of each…").TrimEnd('…'), Tr("The oldest copy of each file stays where it is. These {0} others go to the Recycle Bin (Ctrl+Z brings them back). Some programs need their own copy: look at the list first.", extra.Count.ToString("N0")), extra, Tr("Move to Recycle Bin"), true)) return;
        _w.Close();
        _recycle(extra);
    }

    private object? SelectedTag => (_list.SelectedItem as ListBoxItem)?.Tag;

    private void Activate()
    {
        switch (SelectedTag)
        {
            case DuNode n when _mode == "folders": if (n.Children.Count > 0 || n.OwnFiles > 0) { _node = n; Render(); } else { _navigate(n.Path); _w.Close(); } break;
            case BigFile f: _navigate(f.Path.Length > 0 ? (Path.GetDirectoryName(f.Path) ?? f.Path) + "|" + Path.GetFileName(f.Path) : ""); _w.Close(); break;
            case string p: _navigate((Path.GetDirectoryName(p) ?? p) + "|" + Path.GetFileName(p)); _w.Close(); break;
        }
    }

    private void DeleteSelected()
    {
        string? path = SelectedTag switch { BigFile f => f.Path, string p => p, DuNode n when _mode == "folders" => n.Path, _ => null };
        if (path == null || !PathUtil.Exists(path)) return;
        if (!Dialogs.Confirm(_w, Tr("Move to Recycle Bin"), Tr("Move this item to the Recycle Bin?"), new[] { path }, Tr("Move to Recycle Bin"), true)) return;
        var failed = FileOperations.RecycleNow(new[] { path });
        if (failed.Count > 0) { Toast.Show(Tr("Could not move to the Recycle Bin."), true); return; }
        if (_list.SelectedItem is ListBoxItem it) _list.Items.Remove(it);
    }
}
