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
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

public enum NavKind { Header, Folder }

/// <summary>A row of the tree (flattened list: the indent shows the level).</summary>
public sealed class NavNode : System.ComponentModel.INotifyPropertyChanged
{
    /// <summary>Never raised. Without it WPF watches each row through a table that lasts as long as Wander, and the row keeps its whole window in memory.</summary>
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }

    public NavKind Kind { get; init; }
    public string Name { get; set; } = "";
    public string Path { get; init; } = "";
    public int Depth { get; init; }
    public bool Expandable { get; init; }
    public bool Expanded { get; set; }
    /// <summary>The arrow shows only when there is something to unfold.</summary>
    public bool HasFolders { get; set; }
    public bool IsFavorite { get; init; }
    public string Section { get; init; } = "";
    /// <summary>Stable id of a built-in place ("desktop"...), used to hide and reorder it; empty for favorites and drives.</summary>
    public string Id { get; init; } = "";
    public ImageSource? Icon { get; set; }
    /// <summary>Segoe Fluent glyph for special places (This PC, Recent, Recycle Bin…).</summary>
    public string? Glyph { get; init; }
    /// <summary>Full name when the row shows a shorter one (OneDrive accounts: "Personal" for "OneDrive - Personal").</summary>
    public string? FullName { get; init; }
    /// <summary>The row that shows this entry now, if any.</summary>
    internal NavRow? Row { get; set; }
    /// <summary>What screen readers say.</summary>
    public override string ToString() => FullName ?? Name;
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
        System.Windows.Automation.AutomationProperties.SetName(_list, Tr("Sidebar"));
        _list.ItemsSource = _nodes;
        _list.BorderThickness = new Thickness(0);
        _list.Background = Brushes.Transparent;
        _list.SelectionMode = SelectionMode.Single;
        _list.AllowDrop = true;
        _list.ItemContainerStyle = (Style)Application.Current.Resources["NavItem"];
        _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        _list.SetValue(VirtualizingPanel.IsVirtualizingProperty, true);
        _list.Style = (Style)Application.Current.Resources["WanderList"];
        var tpl = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(NavRow)) };
        _list.ItemTemplate = tpl;
        _list.PreviewMouseLeftButtonUp += OnClick;
        _list.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle && NodeAt(e) is { Kind: NavKind.Folder } n) { OpenInNewTabRequested?.Invoke(n.Path); e.Handled = true; } };
        _list.PreviewMouseRightButtonUp += OnRightClick;
        _list.PreviewMouseLeftButtonDown += OnDragPress;
        _list.PreviewMouseMove += OnDragMove;
        _list.DragOver += OnDragOver;
        _list.DragLeave += (_, _) => _dropLine.Visibility = Visibility.Collapsed;
        _list.Drop += OnDrop;
        Children.Add(_list);
        _dropLine.SetResourceReference(Border.BackgroundProperty, "TAccentBrush");
        Children.Add(_dropLine);
        Build();
        IconCache.PrefetchPaths(_nodes.Where(n => n.Glyph == null && n.Kind == NavKind.Folder && n.Section is "user" or "fav" or "cloud")
            .Select(n => n.Path == FolderReader.ThisPc ? Environment.GetFolderPath(Environment.SpecialFolder.System) : n.Path).ToList());
        NavRow.ChevronClicked += OnChevron;
        WatchDrives();
        LookForFolders();
        _ = LoadDrivesAsync();
    }

    /// <summary>Its window is closed for good: nothing keeps it in memory.</summary>
    public void Detach()
    {
        NavRow.ChevronClicked -= OnChevron;
        _driveTimer.Stop();
    }

    private NavNode? NodeAt(MouseEventArgs e)
    {
        var c = ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) as ListBoxItem;
        return c?.DataContext as NavNode;
    }

    /// <summary>Kept in SidebarHidden when the OneDrive section is folded (not an account id: those are "onedrive" and "onedrive:…").</summary>
    private const string OneDriveFolded = "section:onedrive";

    /// <summary>Folds or unfolds a foldable section title (OneDrive): its rows hide or come back, the title stays.</summary>
    private void ToggleSection(NavNode header)
    {
        if (header is not { Kind: NavKind.Header, Section: "onedrive" }) return;
        SetPlaceShown(OneDriveFolded, AppSettings.Current.SidebarHidden.Contains(OneDriveFolded));
    }

    private static NavNode Header(string name, string section) => new() { Kind = NavKind.Header, Name = name, Section = section };

    private void Build()
    {
        _nodes.Clear();
        var hidden = AppSettings.Current.SidebarHidden;
        foreach (var section in SectionOrder())
        {
            if (section == "fav")
            {
                _nodes.Add(Header(Tr("Favorites"), "fav"));
                var favs = AppSettings.Current.Favorites;
                if (favs.Count == 0) _nodes.Add(new NavNode { Kind = NavKind.Header, Name = Tr("Drag a folder here"), Section = "hint" });
                foreach (var f in favs.Where(Reach.MayExist))
                    _nodes.Add(Folder(f, 0, "fav", true));
            }
            else if (section == "pc")
            {
                _nodes.Add(Header(Tr("Places"), "pc"));
                foreach (var n in OrderedPlaces().Where(n => !hidden.Contains(n.Id))) _nodes.Add(n);
            }
            else if (section == "onedrive")
            {
                // the title stays even when every account is hidden (like Favorites); no OneDrive on this PC = no section
                var clouds = OrderedClouds();
                if (clouds.Count == 0) continue;
                // a click on the title folds the section: every account is hidden, the title stays (with its arrow)
                bool folded = hidden.Contains(OneDriveFolded);
                _nodes.Add(new NavNode { Kind = NavKind.Header, Name = "OneDrive", Section = "onedrive", Expandable = true, Expanded = !folded });
                if (!folded) foreach (var n in clouds.Where(n => !hidden.Contains(n.Id))) _nodes.Add(n);
            }
            else if (!hidden.Contains("drives")) _nodes.Add(Header(Tr("Drives"), "drives"));
        }
        Reselect();
    }

    private static readonly string[] DefaultSections = { "fav", "pc", "onedrive", "drives" };

    /// <summary>The sections (Favorites, Places, Drives) in the user's order.</summary>
    private static List<string> SectionOrder()
    {
        var o = AppSettings.Current.SidebarSectionOrder.Where(DefaultSections.Contains).Distinct().ToList();
        foreach (var d in DefaultSections) if (!o.Contains(d)) o.Add(d);
        return o;
    }

    /// <summary>The section a row belongs to ("fav", "pc" or "drives"): the hint belongs to Favorites, the user folders to Places.</summary>
    private static string SectionOf(NavNode n) => n.Section switch { "fav" or "hint" => "fav", "drives" => "drives", "cloud" or "onedrive" => "onedrive", _ => "pc" };

    /// <summary>The drive rows go right under the "Drives" header, wherever that section is.</summary>
    private void InsertDrives(IEnumerable<NavNode> drives)
    {
        int i = _nodes.ToList().FindIndex(n => n.Section == "drives" && n.Kind == NavKind.Header);
        if (i < 0) return;
        foreach (var d in drives) _nodes.Insert(++i, d);
    }

    /// <summary>The built-in places in the user's order (default order for the ones never moved).</summary>
    private List<NavNode> OrderedPlaces()
    {
        var places = new List<NavNode>
        {
            new() { Kind = NavKind.Folder, Id = "thispc", Name = Tr("This PC"), Path = FolderReader.ThisPc, Section = "pc", Glyph = "\uE770" },
        };
        string recent = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        if (Directory.Exists(recent)) places.Add(new NavNode { Kind = NavKind.Folder, Id = "recent", Name = Tr("Recent"), Path = recent, Section = "pc", Glyph = "\uE81C" });
        foreach (var (id, name, path) in UserFolders())
            places.Add(new NavNode { Kind = NavKind.Folder, Id = id, Name = name, Path = path, Section = "user", Expandable = true });
        places.Add(new NavNode { Kind = NavKind.Folder, Id = "bin", Name = Tr("Recycle Bin"), Path = FolderReader.RecycleBin, Section = "pc", Glyph = "\uE74D" });
        places.Add(new NavNode { Kind = NavKind.Folder, Id = "network", Name = Tr("Network"), Path = FolderReader.Network, Section = "pc", Glyph = "\uE839" });
        var order = AppSettings.Current.SidebarOrder;
        return places.Select((n, i) => (n, key: order.IndexOf(n.Id) is var k && k >= 0 ? k : 1000 + i)).OrderBy(t => t.key).Select(t => t.n).ToList();
    }

    /// <summary>
    /// The OneDrive accounts, in the user's order, for the "OneDrive" section. Inside that section the "OneDrive - " prefix is dropped
    /// ("Personal", "&lt;organization&gt;"); the full name stays in the tooltip and in the "Show in sidebar" menu.
    /// </summary>
    private static List<NavNode> OrderedClouds()
    {
        var order = AppSettings.Current.SidebarOrder;
        return CloudSync.Accounts().Select((a, i) =>
        {
            string name = a.Label.StartsWith("OneDrive - ", StringComparison.Ordinal) ? a.Label.Substring(11) : a.Label;
            return (n: new NavNode { Kind = NavKind.Folder, Id = a.Id, Name = name, FullName = a.Label, Path = a.Path, Section = "cloud", Expandable = true },
                    key: order.IndexOf(a.Id) is var k && k >= 0 ? k : 1000 + i);
        }).OrderBy(t => t.key).Select(t => t.n).ToList();
    }

    /// <summary>Id and label of every place the menu can show or hide (including the ones hidden now).</summary>
    private List<(string Id, string Label)> AllPlaces()
    {
        var l = OrderedPlaces().Select(n => (n.Id, n.Name)).ToList();
        l.AddRange(OrderedClouds().Select(n => (n.Id, n.FullName ?? n.Name)));
        l.Add(("drives", Tr("Drives")));
        return l;
    }

    private IEnumerable<(string, string, string)> UserFolders()
    {
        var res = new List<(string, string, string)>
        {
            ("desktop", Tr("Desktop"), Known.Desktop), ("downloads", Tr("Downloads"), Known.Downloads), ("documents", Tr("Documents"), Known.Documents),
            ("pictures", Tr("Pictures"), Known.Pictures), ("music", Tr("Music"), Known.Music), ("videos", Tr("Videos"), Known.Videos),
        };
        foreach (var r in res) if (!string.IsNullOrEmpty(r.Item3) && Reach.MayExist(r.Item3)) yield return r;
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
        MergeDrives(drives);
    }

    /// <summary>Brings the drive rows in line with the drives that are there now: the others, and the folders open under them, are left alone.</summary>
    internal void MergeDrives(List<(string Label, string Path)> now)
    {
        if (!_nodes.Any(n => n.Section == "drives" && n.Kind == NavKind.Header)) return;      // section hidden
        bool changed = false;
        var added = new List<NavNode>();
        foreach (var gone in DriveRows().Where(n => !now.Any(d => d.Path == n.Path)).ToList())
        {
            Collapse(gone);
            _nodes.Remove(gone);
            changed = true;
        }
        for (int k = 0; k < now.Count; k++)
        {
            var (label, path) = now[k];
            if (DriveRows().FirstOrDefault(n => n.Path == path) is { } there)
            {
                if (there.Name != label) { there.Name = label; there.Row?.Redraw(there); }
                continue;
            }
            var node = new NavNode { Kind = NavKind.Folder, Name = label, Path = path, Section = "drives", Expandable = true, HasFolders = true };
            // before the next drive that already has a row, or after the last row of the section
            var next = now.Skip(k + 1).Select(d => DriveRows().FirstOrDefault(n => n.Path == d.Path)).FirstOrDefault(n => n != null);
            int at = next != null ? _nodes.IndexOf(next) : _nodes.ToList().FindLastIndex(n => n.Section == "drives") + 1;
            _nodes.Insert(at, node);
            added.Add(node);
            changed = true;
        }
        if (!changed) return;
        Reselect();
        IconCache.LoadLater(added.Where(n => !Reach.IsRemote(n.Path)).Select(n => n.Path).ToList(), (path, icon) =>
        {
            if (DriveRows().FirstOrDefault(n => n.Path == path) is { } row) { row.Icon = icon; row.Row?.Redraw(row); }
        });
        if (!_drivesRead) { _drivesRead = true; return; }
        // favorites of a drive that comes or goes appear and disappear with it
        var shown = _nodes.Where(n => n.IsFavorite).Select(n => n.Path).ToList();
        if (!AppSettings.Current.Favorites.Where(Reach.MayExist).SequenceEqual(shown)) ReloadFavorites();
        DrivesChanged?.Invoke();
    }

    private IEnumerable<NavNode> DriveRows() => _nodes.Where(n => n.Section == "drives" && n.Depth == 0 && n.Kind == NavKind.Folder);

    /// <summary>A drive was plugged in or removed while Wander was open.</summary>
    public event Action? DrivesChanged;

    private bool _drivesRead;
    private readonly System.Windows.Threading.DispatcherTimer _driveTimer = new();
    private System.Windows.Interop.HwndSource? _source;
    private readonly int _born = Environment.TickCount;

    /// <summary>Windows tells every window when a drive comes or goes (WM_DEVICECHANGE).</summary>
    private void WatchDrives()
    {
        _driveTimer.Tick += (_, _) =>
        {
            // a stick is often announced before it can be read: looked at again a little later, for its name
            if (_driveTimer.Interval.TotalSeconds < 1) _driveTimer.Interval = TimeSpan.FromSeconds(2.5); else _driveTimer.Stop();
            _ = LoadDrivesAsync();
        };
        Loaded += (_, _) =>
        {
            if (_source != null) return;
            _source = PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource;
            _source?.AddHook(OnWindowMessage);
            if (Environment.TickCount - _born > 3000) _ = LoadDrivesAsync();      // the window was prepared long before it is shown
        };
        Unloaded += (_, _) => { _source?.RemoveHook(OnWindowMessage); _source = null; };
    }

    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_DEVICECHANGE = 0x219, NodesChanged = 7, Arrival = 0x8000, Removed = 0x8004;
        if (msg == WM_DEVICECHANGE && (int)wParam is NodesChanged or Arrival or Removed)
        {
            _driveTimer.Stop();
            _driveTimer.Interval = TimeSpan.FromMilliseconds(300);      // several messages come at once
            _driveTimer.Start();
        }
        return IntPtr.Zero;
    }

    // Bench / test hooks
    internal IEnumerable<string> NodeNames() => _nodes.Where(n => n.Section != "drives" || n.Kind == NavKind.Header).Select(n => n.Name);
    internal void HidePlaceForTest(string id) => SetPlaceShown(id, false);
    internal void ShowPlaceForTest(string id) => SetPlaceShown(id, true);
    internal void MovePlaceForTest(string id, string beforeId) => MovePlaceTo(id, beforeId, false);
    /// <summary>Bench: presses and releases the left button on a section title, through the list's real handlers.</summary>
    internal bool ClickHeaderForTest(string section)
    {
        _list.UpdateLayout();
        var node = _nodes.FirstOrDefault(n => n.Kind == NavKind.Header && n.Section == section);
        if (node == null || _list.ItemContainerGenerator.ContainerFromItem(node) is not ListBoxItem item) return false;
        var row = FindChild<NavRow>(item);
        if (row == null) return false;
        var target = row.Children.OfType<TextBlock>().First();
        foreach (var ev in new[] { UIElement.PreviewMouseDownEvent, UIElement.PreviewMouseUpEvent })   // tunneling: each element on the way raises its own *LeftButton* event, like a real click
            target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = ev, Source = target });
        return true;
    }

    private static T? FindChild<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) return t;
            if (FindChild<T>(c) is { } r) return r;
        }
        return null;
    }

    internal void MoveSectionForTest(string section, string beforeSection) => MoveSectionTo(section, beforeSection, false);

    public void ReloadFavorites()
    {
        var expanded = _nodes.Where(n => n.Expanded).Select(n => n.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var drives = _nodes.Where(n => n.Section == "drives" && n.Depth == 0 && n.Kind == NavKind.Folder).ToList();
        Build();
        LookForFolders();
        if (AppSettings.Current.SidebarHidden.Contains("drives")) { Reselect(); return; }
        if (drives.Count == 0) { _ = LoadDrivesAsync(); return; }
        foreach (var d in drives) d.Expanded = false;       // their folders are not put back
        InsertDrives(drives);
        Reselect();
    }

    private bool _looking, _lookAgain;

    /// <summary>Finds out which rows have folders inside, on a side thread. A drive or a folder of the network always keeps its arrow: asking could take long.</summary>
    private async void LookForFolders()
    {
        if (_looking) { _lookAgain = true; return; }
        _looking = true;
        try
        {
            do
            {
                _lookAgain = false;
                bool hidden = AppSettings.Current.ShowHidden;
                var rows = _nodes.Where(n => n.Kind == NavKind.Folder && n.Expandable).ToList();
                var found = await Task.Run(() => rows.Select(n => n.Section == "drives" && n.Depth == 0 || HasFolders(n.Path, hidden)).ToList());
                for (int i = 0; i < rows.Count; i++)
                {
                    if (rows[i].HasFolders == found[i]) continue;
                    rows[i].HasFolders = found[i];
                    rows[i].Row?.Redraw(rows[i]);
                }
            } while (_lookAgain);
        }
        finally { _looking = false; }
    }

    internal static bool HasFolders(string path, bool hidden)
    {
        if (Reach.IsRemote(path)) return true;
        try { return Directory.EnumerateDirectories(path, "*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = hidden ? 0 : FileAttributes.Hidden | FileAttributes.System }).Any(); }
        catch { return false; }
    }

    public void SetCurrent(string path)
    {
        _current = path;
        Reselect();
        LookForFolders();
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
        var pressed = _pressHeader; _pressHeader = null;
        if (n is { Kind: NavKind.Header, Expandable: true } && ReferenceEquals(n, pressed)) { ToggleSection(n); e.Handled = true; return; }
        if (n is { Kind: NavKind.Header, Section: "drives" } && ReferenceEquals(n, pressed)) { NavigateRequested?.Invoke(FolderReader.ThisPc); e.Handled = true; return; }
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
        n.Row?.Redraw(n);
    }

    private async Task Expand(NavNode n)
    {
        n.Expanded = true;
        n.Row?.Redraw(n);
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
        if (i + 1 < _nodes.Count && _nodes[i + 1].Kind == NavKind.Folder && _nodes[i + 1].Depth > n.Depth) return;   // folded and unfolded again meanwhile: already filled
        foreach (var d in dirs)
        {
            i++;
            _nodes.Insert(i, new NavNode { Kind = NavKind.Folder, Name = System.IO.Path.GetFileName(d), Path = d, Depth = n.Depth + 1, Section = n.Section, Expandable = true });
        }
        if (dirs.Count == 0) { n.Expanded = false; n.HasFolders = false; n.Row?.Redraw(n); }
        Reselect();
        LookForFolders();
    }

    // ---------- Menu contextuel ----------
    private void OnRightClick(object sender, MouseButtonEventArgs e)
    {
        var n = NodeAt(e);
        if (n == null || n.Kind != NavKind.Folder)
        {
            // Header or empty space: only the sidebar's own settings
            var m = new ContextMenu();
            m.Items.Add(ShowMenu());
            m.IsOpen = true;
            e.Handled = true;
            return;
        }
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
        menu.Items.Add(new Separator());
        if (!n.IsFavorite && n.Id.Length > 0)
        {
            var hide = new MenuItem { Header = Tr("Remove from sidebar") }; hide.Click += (_, _) => SetPlaceShown(n.Id, false);
            menu.Items.Add(hide);
        }
        menu.Items.Add(ShowMenu());
        menu.IsOpen = true;
        e.Handled = true;
    }

    /// <summary>"Show in sidebar": a checkbox per built-in place, to bring back one that was removed.</summary>
    private MenuItem ShowMenu()
    {
        var root = new MenuItem { Header = Tr("Show in sidebar") };
        foreach (var (id, label) in AllPlaces())
        {
            string pid = id;
            var it = new MenuItem { Header = label, IsCheckable = true, IsChecked = !AppSettings.Current.SidebarHidden.Contains(id), StaysOpenOnClick = true };
            it.Click += (_, _) => SetPlaceShown(pid, it.IsChecked);
            root.Items.Add(it);
        }
        return root;
    }

    private void SetPlaceShown(string id, bool shown)
    {
        var hidden = AppSettings.Current.SidebarHidden;
        if (shown) hidden.RemoveAll(h => h == id);
        else if (!hidden.Contains(id)) hidden.Add(id);
        AppSettings.Notify(raise: false);
        ReloadFavorites();
    }

    // ---------- Reordering by drag and drop (hold a place or a favorite and drop it where you want) ----------
    private const string DragFormat = "Wander.SidebarItem";
    private NavNode? _dragNode;
    private string? _dragSection;
    private NavNode? _pressHeader;   // the title pressed (a click folds it or opens the drives, unless the press turns into a drag)
    private Point _dragFrom;
    private readonly Border _dropLine = new() { Height = 2, CornerRadius = new CornerRadius(1), IsHitTestVisible = false, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(14, 0, 14, 0) };

    private static bool Reorderable(NavNode? n) => n is { Kind: NavKind.Folder } && (n.IsFavorite || n.Id.Length > 0);

    /// <summary>The section a header stands for ("fav", "pc", "drives"), or null for a row or the empty-favorites hint.</summary>
    private static string? DraggableSection(NavNode? n) => n is { Kind: NavKind.Header } && n.Section is "fav" or "pc" or "onedrive" or "drives" ? n.Section : null;

    private void OnDragPress(object sender, MouseButtonEventArgs e)
    {
        var node = e.OriginalSource is FrameworkElement { Tag: "chev" } ? null : NodeAt(e);
        _dragSection = DraggableSection(node);
        _dragNode = Reorderable(node) ? node : null;
        _dragFrom = e.GetPosition(_list);
        // A header is never selected nor highlighted. It can be held and moved; a click folds OneDrive and opens the drives.
        if (node is { Kind: NavKind.Header }) { e.Handled = true; Keyboard.Focus(_list); }
        _pressHeader = node is { Kind: NavKind.Header } && (node.Expandable || node.Section == "drives") ? node : null;
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if ((_dragNode == null && _dragSection == null) || e.LeftButton != MouseButtonState.Pressed) { _dragNode = null; _dragSection = null; return; }
        var p = e.GetPosition(_list);
        if (Math.Abs(p.X - _dragFrom.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - _dragFrom.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var n = _dragNode; var sec = _dragSection; _dragNode = null; _dragSection = null; _pressHeader = null;
        var data = new DataObject(DragFormat, sec != null ? "section:" + sec : n!.IsFavorite ? "fav:" + n.Path : "place:" + n.Id);
        try { DragDrop.DoDragDrop(_list, data, DragDropEffects.Move); }
        finally { _dropLine.Visibility = Visibility.Collapsed; }
    }

    /// <summary>The drop position under the pointer: the item and whether the drop goes after it (lower half).</summary>
    private (NavNode? Target, bool After, double Y) DropSpot(DragEventArgs e)
    {
        var c = ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) as ListBoxItem;
        if (c == null) return (null, false, 0);
        var pos = e.GetPosition(c);
        bool after = pos.Y > c.ActualHeight / 2;
        double y = c.TranslatePoint(new Point(0, after ? c.ActualHeight : 0), this).Y;
        return (c.DataContext as NavNode, after, y);
    }

    private bool TryReorderDrag(DragEventArgs e, bool drop)
    {
        if (!e.Data.GetDataPresent(DragFormat)) return false;
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        _dropLine.Visibility = Visibility.Collapsed;
        string src = (string)e.Data.GetData(DragFormat);
        if (src.StartsWith("section:", StringComparison.Ordinal)) return TryReorderSection(e, src.Substring(8), drop);
        var (target, after, y) = DropSpot(e);
        if (!Reorderable(target)) return true;
        bool srcFav = src.StartsWith("fav:", StringComparison.Ordinal);
        if (srcFav != target!.IsFavorite) return true;       // a favorite stays among favorites, a place among places
        string key = src.Substring(src.IndexOf(':') + 1);
        // …and a OneDrive account among the OneDrive accounts
        if (!srcFav && _nodes.FirstOrDefault(n => n.Id == key) is { } srcNode && SectionOf(srcNode) != SectionOf(target)) return true;
        string targetKey = srcFav ? target.Path : target.Id;
        if (string.Equals(key, targetKey, StringComparison.OrdinalIgnoreCase)) return true;
        e.Effects = DragDropEffects.Move;
        if (!drop)
        {
            _dropLine.Margin = new Thickness(14, Math.Max(0, y - 1), 14, 0);
            _dropLine.Visibility = Visibility.Visible;
            return true;
        }
        if (srcFav) MoveFavoriteTo(key, targetKey, after); else MovePlaceTo(key, targetKey, after);
        return true;
    }

    /// <summary>Dragging a section header: the drop goes before or after the section under the pointer (nearest edge).</summary>
    private bool TryReorderSection(DragEventArgs e, string src, bool drop)
    {
        var c = ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) as ListBoxItem;
        if (c?.DataContext is not NavNode over) return true;
        string target = SectionOf(over);
        if (target == src) return true;
        int first = _nodes.ToList().FindIndex(n => SectionOf(n) == target), last = _nodes.ToList().FindLastIndex(n => SectionOf(n) == target);
        var top = _list.ItemContainerGenerator.ContainerFromIndex(first) as FrameworkElement ?? c;
        var bottom = _list.ItemContainerGenerator.ContainerFromIndex(last) as FrameworkElement ?? c;
        double yTop = top.TranslatePoint(new Point(0, 0), this).Y, yBottom = bottom.TranslatePoint(new Point(0, bottom.ActualHeight), this).Y;
        bool after = e.GetPosition(this).Y > (yTop + yBottom) / 2;
        e.Effects = DragDropEffects.Move;
        if (!drop)
        {
            _dropLine.Margin = new Thickness(14, Math.Max(0, (after ? yBottom : yTop) - 1), 14, 0);
            _dropLine.Visibility = Visibility.Visible;
            return true;
        }
        MoveSectionTo(src, target, after);
        return true;
    }

    private void MoveSectionTo(string section, string targetSection, bool after)
    {
        var o = SectionOrder();
        if (!o.Remove(section)) return;
        int t = o.IndexOf(targetSection);
        if (t < 0) return;
        o.Insert(after ? t + 1 : t, section);
        AppSettings.Current.SidebarSectionOrder = o;
        AppSettings.Notify(raise: false);
        ReloadFavorites();
    }

    private void MovePlaceTo(string id, string targetId, bool after)
    {
        // one list for the places and the OneDrive accounts (moves never cross sections, so each keeps its own order)
        var ids = OrderedPlaces().Select(p => p.Id).Concat(OrderedClouds().Select(c => c.Id)).ToList();
        if (!ids.Remove(id)) return;
        int t = ids.IndexOf(targetId);
        if (t < 0) return;
        ids.Insert(after ? t + 1 : t, id);
        AppSettings.Current.SidebarOrder = ids;
        AppSettings.Notify(raise: false);
        ReloadFavorites();
    }

    private void MoveFavoriteTo(string path, string targetPath, bool after)
    {
        var fav = AppSettings.Current.Favorites;
        int i = fav.FindIndex(f => string.Equals(Trim(f), Trim(path), StringComparison.OrdinalIgnoreCase));
        if (i < 0) return;
        string item = fav[i]; fav.RemoveAt(i);
        int t = fav.FindIndex(f => string.Equals(Trim(f), Trim(targetPath), StringComparison.OrdinalIgnoreCase));
        if (t < 0) { fav.Insert(i, item); return; }
        fav.Insert(after ? t + 1 : t, item);
        AppSettings.Notify(raise: false);
        ReloadFavorites();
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

    public bool TakesOutside { get; set; } = true;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (TryReorderDrag(e, drop: false)) return;
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (TakesOutside && VirtualDrop.Has(e.Data))
        {
            if (DropNode(e) is { Kind: NavKind.Folder } to && !FolderReader.IsVirtual(to.Path)) e.Effects = DragDropEffects.Copy & e.AllowedEffects;
            return;
        }
        if (VirtualDrop.Files(e.Data) is not { } paths) return;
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
        if (TryReorderDrag(e, drop: true)) return;
        e.Handled = true;
        if (TakesOutside && VirtualDrop.Has(e.Data))
        {
            if (DropNode(e) is not { Kind: NavKind.Folder } to || FolderReader.IsVirtual(to.Path)) return;
            e.Effects = DragDropEffects.Copy & e.AllowedEffects;
            if (e.Effects != DragDropEffects.None) Take();
            return;
            async void Take() { if (await FolderView.Receive(e.Data) is { Length: > 0 } got) DropRequested?.Invoke(got, to.Path, DragDropEffects.Copy); }
        }
        if (VirtualDrop.Files(e.Data) is not { } paths) return;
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
    private readonly RotateTransform _turn = new();
    private bool _down;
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
        _arrow.RenderTransform = _turn;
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

    /// <summary>Fills the row again when its entry got another name or icon (putting the same entry back in the list redraws nothing).</summary>
    internal void Redraw(NavNode n) { if (ReferenceEquals(_node, n)) Bind(n); }

    /// <summary>The arrow points right when folded, down when unfolded. It turns when the row stays, and is set at once when the row shows another entry.</summary>
    private void TurnArrow(bool down, bool turning)
    {
        if (turning && down == _down) return;
        _down = down;
        double to = down ? 90 : 0;
        if (turning && Skin.AnimationsOn)
            _turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        else { _turn.BeginAnimation(RotateTransform.AngleProperty, null); _turn.Angle = to; }
    }

    private void Bind(NavNode? n)
    {
        bool same = n != null && ReferenceEquals(_node, n);
        _node = n;
        if (n == null) return;
        n.Row = this;
        if (n.Kind == NavKind.Header)
        {
            bool hint = n.Section == "hint";
            _indent.Width = 0;
            _chev.Visibility = Visibility.Collapsed; _icon.Visibility = Visibility.Collapsed; _glyph.Visibility = Visibility.Collapsed;
            SetColumn(_text, 0); SetColumnSpan(_text, 4);
            _text.Text = n.Name;
            _text.ToolTip = n.Section == "drives" ? Tr("Show the free space of the drives") : null;
            _text.FontSize = hint ? 12 : 12;
            _text.FontWeight = hint ? FontWeights.Normal : FontWeights.SemiBold;
            _text.Margin = new Thickness(14, hint ? 0 : 10, 0, hint ? 0 : 2);
            _text.SetResourceReference(TextBlock.ForegroundProperty, hint ? "TFaintBrush" : "TMutedBrush");
            Height = double.NaN;
            Cursor = n.Expandable || n.Section == "drives" ? Cursors.Hand : null;
            if (n.Expandable)
            {
                // foldable title (OneDrive): an arrow at the right, pointing down when open; the whole title is the click target
                SetColumn(_chev, 3); _chev.HorizontalAlignment = HorizontalAlignment.Right; _chev.IsHitTestVisible = false;
                _chev.Margin = new Thickness(0, 10, 2, 2); _chev.Visibility = Visibility.Visible;
                TurnArrow(n.Expanded, same);
            }
            return;
        }
        Cursor = null;
        SetColumn(_chev, 1); _chev.HorizontalAlignment = HorizontalAlignment.Stretch; _chev.IsHitTestVisible = true; _chev.Margin = new Thickness(0);
        SetColumn(_text, 3); SetColumnSpan(_text, 1);
        _text.Margin = new Thickness(0);
        _text.FontSize = 13.5; _text.FontWeight = FontWeights.Normal;
        _text.ClearValue(TextBlock.ForegroundProperty);
        _text.Text = n.Name;
        _text.ToolTip = n.FullName ?? (n.Depth == 0 && n.Name.Length > 18 ? n.Name : null);   // long names (OneDrive - <organization>) are cut: show them whole on hover
        _indent.Width = n.Depth * 14;
        _chev.Visibility = n.Expandable && (n.HasFolders || n.Expanded) ? Visibility.Visible : Visibility.Hidden;
        TurnArrow(n.Expanded, same);
        if (n.Glyph != null) { _glyph.Text = n.Glyph; _glyph.Visibility = Visibility.Visible; _icon.Visibility = Visibility.Collapsed; return; }
        _glyph.Visibility = Visibility.Collapsed;
        _icon.Visibility = Visibility.Visible;
        if (n.Icon == null)
        {
            n.Icon = n.Path == FolderReader.ThisPc ? IconCache.ForPath(Environment.GetFolderPath(Environment.SpecialFolder.System))
                : n.Section == "drives" ? IconCache.GetFast(new FileItem(n.Path, n.Path, true) { IsDrive = true, Path2 = n.Path }) : (n.Section is "user" or "fav" or "cloud") ? IconCache.ForPath(n.Path) : null;
        }
        _icon.Source = n.Icon;
    }
}
