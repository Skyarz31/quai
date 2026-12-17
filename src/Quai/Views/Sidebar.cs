using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

public enum NavKind { Header, Folder }

/// <summary>A row of the tree (flattened list: the indent shows the level).</summary>
public sealed class NavNode
{
    public NavKind Kind { get; init; }
    public string Name { get; set; } = "";
    public string Path { get; init; } = "";
    public int Depth { get; init; }
    public bool Expandable { get; init; }
    public bool Expanded { get; set; }
    public bool IsFavorite { get; init; }
    public string Section { get; init; } = "";
    public ImageSource? Icon { get; set; }
    /// <summary>Segoe Fluent glyph for special places (This PC, Recent, Recycle Bin…).</summary>
    public string? Glyph { get; init; }
}

/// <summary>Sidebar: Favorites (by drag and drop), This PC, drives, user folders — with subfolders on demand.</summary>
public sealed class Sidebar : Grid
{
    private readonly ListBox _list = new();
    private readonly ObservableCollection<NavNode> _nodes = new();
    private string _current = "";

    public event Action<string>? NavigateRequested;
    public event Action<string>? OpenInNewTabRequested;
    public event Action<string[], string, DragDropEffects>? DropRequested;

    public Sidebar()
    {
        _list.ItemsSource = _nodes;
        _list.BorderThickness = new Thickness(0);
        _list.Background = Brushes.Transparent;
        _list.SelectionMode = SelectionMode.Single;
        _list.AllowDrop = true;
        _list.ItemContainerStyle = (Style)Application.Current.Resources["NavItem"];
        _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        _list.SetValue(VirtualizingPanel.IsVirtualizingProperty, true);
        _list.Style = (Style)Application.Current.Resources["QuaiList"];
        var tpl = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(NavRow)) };
        _list.ItemTemplate = tpl;
        _list.PreviewMouseLeftButtonUp += OnClick;
        _list.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle && NodeAt(e) is { Kind: NavKind.Folder } n) { OpenInNewTabRequested?.Invoke(n.Path); e.Handled = true; } };
        _list.PreviewMouseRightButtonUp += OnRightClick;
        _list.DragOver += OnDragOver;
        _list.Drop += OnDrop;
        Children.Add(_list);
        Build();
        AppSettings.Changed += () => { };
        NavRow.ChevronClicked += OnChevron;
        _ = LoadDrivesAsync();
    }

    private NavNode? NodeAt(MouseEventArgs e)
    {
        var c = ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) as ListBoxItem;
        return c?.DataContext as NavNode;
    }

    private static NavNode Header(string name, string section) => new() { Kind = NavKind.Header, Name = name, Section = section };

    private void Build()
    {
        _nodes.Clear();
        _nodes.Add(Header(Tr("Favorites"), "fav"));
        var favs = AppSettings.Current.Favorites;
        if (favs.Count == 0) _nodes.Add(new NavNode { Kind = NavKind.Header, Name = Tr("Drag a folder here"), Section = "hint" });
        foreach (var f in favs.Where(Directory.Exists))
            _nodes.Add(Folder(f, 0, "fav", true));
        _nodes.Add(Header(Tr("Places"), "pc"));
        _nodes.Add(new NavNode { Kind = NavKind.Folder, Name = Tr("This PC"), Path = FolderReader.ThisPc, Section = "pc", Glyph = "\uE770" });
        string recent = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        if (Directory.Exists(recent)) _nodes.Add(new NavNode { Kind = NavKind.Folder, Name = Tr("Recent"), Path = recent, Section = "pc", Glyph = "\uE81C" });
        foreach (var (name, path) in UserFolders())
            _nodes.Add(Folder(path, 0, "user", false, name));
        string? onedrive = Environment.GetEnvironmentVariable("OneDrive");
        if (!string.IsNullOrEmpty(onedrive) && Directory.Exists(onedrive)) _nodes.Add(Folder(onedrive, 0, "user", false, "OneDrive"));
        _nodes.Add(new NavNode { Kind = NavKind.Folder, Name = Tr("Recycle Bin"), Path = FolderReader.RecycleBin, Section = "pc", Glyph = "\uE74D" });
        _nodes.Add(new NavNode { Kind = NavKind.Folder, Name = Tr("Network"), Path = FolderReader.Network, Section = "pc", Glyph = "\uE839" });
        _nodes.Add(Header(Tr("Drives"), "drives"));
        Reselect();
    }

    private IEnumerable<(string, string)> UserFolders()
    {
        var res = new List<(string, string)>
        {
            (Tr("Desktop"), Known.Desktop), (Tr("Downloads"), Known.Downloads), ("Documents", Known.Documents),
            (Tr("Pictures"), Known.Pictures), (Tr("Music"), Known.Music), (Tr("Videos"), Known.Videos),
        };
        foreach (var r in res) if (!string.IsNullOrEmpty(r.Item2) && Directory.Exists(r.Item2)) yield return r;
    }

    private static NavNode Folder(string path, int depth, string section, bool fav, string? name = null)
    {
        string label = name ?? PathUtil.DisplayTitle(path);
        return new NavNode { Kind = NavKind.Folder, Name = label, Path = path, Depth = depth, Section = section, IsFavorite = fav, Expandable = true };
    }

    private async Task LoadDrivesAsync()
    {
        var drives = await Task.Run(() =>
        {
            var list = new List<(string Label, string Path)>();
            foreach (var d in DriveInfo.GetDrives())
            {
                string label = d.Name.TrimEnd('\\');
                try
                {
                    if (d.DriveType != DriveType.Network && d.DriveType != DriveType.CDRom && d.IsReady)
                    {
                        string v = d.VolumeLabel;
                        label = (string.IsNullOrEmpty(v) ? Tr("Local disk") : v) + " (" + label + ")";
                    }
                    else if (d.DriveType == DriveType.Network) label = Tr("Network ({0})", label);
                    else if (d.DriveType == DriveType.CDRom) label = Tr("Drive ({0})", label);
                }
                catch { }
                list.Add((label, d.Name));
            }
            return list;
        });
        int idx = _nodes.ToList().FindIndex(n => n.Section == "drives" && n.Kind == NavKind.Header);
        if (idx < 0) return;
        foreach (var d in drives)
            _nodes.Add(new NavNode { Kind = NavKind.Folder, Name = d.Label, Path = d.Path, Section = "drives", Expandable = true });
        Reselect();
    }

    public void ReloadFavorites()
    {
        var expanded = _nodes.Where(n => n.Expanded).Select(n => n.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var drives = _nodes.Where(n => n.Section == "drives" && n.Depth == 0 && n.Kind == NavKind.Folder).ToList();
        Build();
        foreach (var d in drives) _nodes.Add(d);
        Reselect();
    }

    public void SetCurrent(string path)
    {
        _current = path;
        Reselect();
    }

    private void Reselect()
    {
        var match = _nodes.FirstOrDefault(n => n.Kind == NavKind.Folder && string.Equals(Trim(n.Path), Trim(_current), StringComparison.OrdinalIgnoreCase));
        _list.SelectedItem = match;
    }

    private static string Trim(string p) => p == FolderReader.ThisPc ? p : System.IO.Path.TrimEndingDirectorySeparator(p);

    // ---------- Clics ----------
    private void OnClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        var n = NodeAt(e);
        if (n == null || n.Kind != NavKind.Folder) return;
        if (e.OriginalSource is FrameworkElement { Tag: "chev" }) return;
        NavigateRequested?.Invoke(n.Path);
    }

    private void OnChevron(NavNode n)
    {
        if (!_nodes.Contains(n)) return;
        if (n.Expanded) Collapse(n); else _ = Expand(n);
    }

    private void Collapse(NavNode n)
    {
        int i = _nodes.IndexOf(n);
        n.Expanded = false;
        while (i + 1 < _nodes.Count && _nodes[i + 1].Depth > n.Depth && _nodes[i + 1].Kind == NavKind.Folder) _nodes.RemoveAt(i + 1);
        Refresh(n);
    }

    private async Task Expand(NavNode n)
    {
        n.Expanded = true;
        Refresh(n);
        bool hidden = AppSettings.Current.ShowHidden;
        var dirs = await Task.Run(() =>
        {
            try
            {
                var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = hidden ? 0 : FileAttributes.Hidden | FileAttributes.System };
                var l = Directory.EnumerateDirectories(n.Path, "*", opt).Take(1000).ToList();
                l.Sort((a, b) => Sorting.NaturalCompare(System.IO.Path.GetFileName(a), System.IO.Path.GetFileName(b)));
                return l;
            }
            catch { return new List<string>(); }
        });
        int i = _nodes.IndexOf(n);
        if (i < 0 || !n.Expanded) return;
        foreach (var d in dirs)
        {
            i++;
            _nodes.Insert(i, new NavNode { Kind = NavKind.Folder, Name = System.IO.Path.GetFileName(d), Path = d, Depth = n.Depth + 1, Section = n.Section, Expandable = true });
        }
        if (dirs.Count == 0) { n.Expanded = false; Refresh(n); }
        Reselect();
    }

    private void Refresh(NavNode n)
    {
        int i = _nodes.IndexOf(n);
        if (i >= 0) { _nodes[i] = n; Reselect(); }
    }

    // ---------- Menu contextuel ----------
    private void OnRightClick(object sender, MouseButtonEventArgs e)
    {
        var n = NodeAt(e);
        if (n == null || n.Kind != NavKind.Folder) return;
        var menu = new ContextMenu();
        var open = new MenuItem { Header = Tr("Open") }; open.Click += (_, _) => NavigateRequested?.Invoke(n.Path);
        var tab = new MenuItem { Header = Tr("Open in new tab") }; tab.Click += (_, _) => OpenInNewTabRequested?.Invoke(n.Path);
        menu.Items.Add(open); menu.Items.Add(tab);
        if (!FolderReader.IsVirtual(n.Path))
        {
            menu.Items.Add(new Separator());
            if (n.IsFavorite)
            {
                var rm = new MenuItem { Header = Tr("Remove from favorites") };
                rm.Click += (_, _) => RemoveFavorite(n.Path);
                menu.Items.Add(rm);
            }
            else
            {
                var add = new MenuItem { Header = Tr("Add to favorites") };
                add.Click += (_, _) => AddFavorite(n.Path);
                menu.Items.Add(add);
            }
            var props = new MenuItem { Header = Tr("Properties") };
            props.Click += (_, _) => FileLauncher.Properties(n.Path);
            menu.Items.Add(props);
        }
        menu.IsOpen = true;
        e.Handled = true;
    }

    public void AddFavorite(string path)
    {
        var fav = AppSettings.Current.Favorites;
        if (fav.Any(f => string.Equals(Trim(f), Trim(path), StringComparison.OrdinalIgnoreCase))) return;
        fav.Add(path);
        AppSettings.Notify(raise: false);
        ReloadFavorites();
    }

    public void RemoveFavorite(string path)
    {
        AppSettings.Current.Favorites.RemoveAll(f => string.Equals(Trim(f), Trim(path), StringComparison.OrdinalIgnoreCase));
        AppSettings.Notify(raise: false);
        ReloadFavorites();
    }

    // ---------- Drag and drop: pin a folder or copy/move files into it ----------
    private NavNode? DropNode(DragEventArgs e)
    {
        var c = ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) as ListBoxItem;
        return c?.DataContext as NavNode;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
        var n = DropNode(e);
        if (IsPinTarget(n) && paths.All(Directory.Exists)) { e.Effects = DragDropEffects.Link; return; }
        if (n is { Kind: NavKind.Folder, Path: FolderReader.RecycleBin }) { e.Effects = DragDropEffects.Move & e.AllowedEffects; return; }   // drop = move to the Recycle Bin
        if (n is { Kind: NavKind.Folder } && !FolderReader.IsVirtual(n.Path))
            e.Effects = FolderView.ChooseEffect(paths, n.Path, e.KeyStates, e.AllowedEffects);
    }

    /// <summary>Dropping on the "Favorites" header, on the empty hint, or on an existing favorite = pin.</summary>
    private static bool IsPinTarget(NavNode? n) => n != null && n.Kind == NavKind.Header && n.Section is "fav" or "hint";

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
        var n = DropNode(e);
        if (IsPinTarget(n) && paths.All(Directory.Exists))
        {
            foreach (var p in paths) AddFavorite(p);
            return;
        }
        if (n is { Kind: NavKind.Folder, Path: FolderReader.RecycleBin }) { DropRequested?.Invoke(paths, n.Path, DragDropEffects.Move); return; }
        if (n is { Kind: NavKind.Folder } && !FolderReader.IsVirtual(n.Path))
        {
            var fx = FolderView.ChooseEffect(paths, n.Path, e.KeyStates, e.AllowedEffects);
            if (fx != DragDropEffects.None) DropRequested?.Invoke(paths, n.Path, fx);
        }
    }
}

/// <summary>Presentation of a sidebar row.</summary>
public sealed class NavRow : Grid
{
    public static event Action<NavNode>? ChevronClicked;
    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13.5 };
    private readonly TextBlock _glyph = new() { FontFamily = Skin.Icons, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Image _icon = new() { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
    private readonly Border _chev = new() { Width = 22, Height = 24, CornerRadius = new CornerRadius(7), Background = Brushes.Transparent, Cursor = Cursors.Hand, Tag = "chev", VerticalAlignment = VerticalAlignment.Center };
    private readonly System.Windows.Shapes.Path _arrow = new()
    {
        Data = Geometry.Parse("M 0,0 L 5,5 L 0,10"), StrokeThickness = 1.7, Width = 6, Height = 10, Stretch = Stretch.Uniform,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5),
        IsHitTestVisible = false, Tag = "chev",
    };
    private readonly Border _indent = new();
    private NavNode? _node;

    public NavRow()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Margin = new Thickness(4, 0, 8, 0);
        _arrow.SetResourceReference(Shape.StrokeProperty, "TMutedBrush");
        _chev.Child = _arrow;
        _chev.MouseEnter += (_, _) => _chev.SetResourceReference(Border.BackgroundProperty, "TSelectBrush");
        _chev.MouseLeave += (_, _) => _chev.Background = Brushes.Transparent;
        _chev.MouseLeftButtonDown += (_, e) => { e.Handled = true; if (_node != null) ChevronClicked?.Invoke(_node); };
        SetColumn(_chev, 1); SetColumn(_icon, 2); SetColumn(_text, 3);
        RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.HighQuality);
        SetColumn(_glyph, 2);
        _glyph.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        Children.Add(_indent); Children.Add(_chev); Children.Add(_icon); Children.Add(_glyph); Children.Add(_text);
        DataContextChanged += (_, e) => Bind(e.NewValue as NavNode);
    }

    private void Bind(NavNode? n)
    {
        _node = n;
        if (n == null) return;
        if (n.Kind == NavKind.Header)
        {
            bool hint = n.Section == "hint";
            _indent.Width = 0;
            _chev.Visibility = Visibility.Collapsed; _icon.Visibility = Visibility.Collapsed; _glyph.Visibility = Visibility.Collapsed;
            SetColumn(_text, 0); SetColumnSpan(_text, 4);
            _text.Text = n.Name;
            _text.FontSize = hint ? 12 : 12;
            _text.FontWeight = hint ? FontWeights.Normal : FontWeights.SemiBold;
            _text.Margin = new Thickness(14, hint ? 0 : 10, 0, hint ? 0 : 2);
            _text.SetResourceReference(TextBlock.ForegroundProperty, hint ? "TFaintBrush" : "TMutedBrush");
            Height = double.NaN;
            return;
        }
        SetColumn(_text, 3); SetColumnSpan(_text, 1);
        _text.Margin = new Thickness(0);
        _text.FontSize = 13.5; _text.FontWeight = FontWeights.Normal;
        _text.ClearValue(TextBlock.ForegroundProperty);
        _text.Text = n.Name;
        _indent.Width = n.Depth * 14;
        _chev.Visibility = n.Expandable ? Visibility.Visible : Visibility.Hidden;
        _arrow.RenderTransform = new RotateTransform(n.Expanded ? 90 : 0);
        if (n.Glyph != null) { _glyph.Text = n.Glyph; _glyph.Visibility = Visibility.Visible; _icon.Visibility = Visibility.Collapsed; return; }
        _glyph.Visibility = Visibility.Collapsed;
        _icon.Visibility = Visibility.Visible;
        if (n.Icon == null)
        {
            n.Icon = n.Path == FolderReader.ThisPc ? IconCache.ForPath(Environment.GetFolderPath(Environment.SpecialFolder.System))
                : n.Section == "drives" ? IconCache.GetFast(new FileItem(n.Path, n.Path, true) { IsDrive = true, Path2 = n.Path }) : (n.Section is "user" or "fav") ? IconCache.ForPath(n.Path) : null;
        }
        _icon.Source = n.Icon;
    }
}
