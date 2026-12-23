using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// The content of a folder: column header, virtualized list (Details / List / Icons), rectangle selection,
/// drag and drop, in-place rename and tracking of the folder's changes. All disk reads happen off the UI thread.
/// </summary>
public sealed partial class FolderView : Grid
{
    private readonly FileList _list = new();
    private readonly FileHeader _header;
    private readonly BulkCollection _items = new();
    private readonly List<FileItem> _all = new();
    private readonly Dictionary<string, FileItem> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly EmptyState _message = new();
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Border _band = new() { BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed };

    private CancellationTokenSource? _cts;
    private FileSystemWatcher? _watcher;
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _pendingLock = new();
    private readonly DispatcherTimer _watchTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly LoadingSkeleton _skeleton = new();
    private readonly DispatcherTimer _loadingTimer = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private string _path = "";
    private string? _selectName;
    private string _filter = "";
    private SearchQuery? _query;
    private bool _loaded;
    private string _view = "";

    public string Path => _path;
    public string Filter => _filter;
    public bool IsThisPc => _path == FolderReader.ThisPc;
    public bool IsRecycleBin => _path == FolderReader.RecycleBin;
    /// <summary>Not a real folder (This PC, Recycle Bin, Network, a computer): nothing can be created or pasted here.</summary>
    public bool IsVirtual => FolderReader.IsVirtual(_path);
    public int TotalCount => _all.Count;
    public int ShownCount => _items.Count;
    public bool ListLoaded => _loaded;
    public string? LastError { get; private set; }
    private bool _gone;

    /// <summary>Measurements of the last opening (see docs/PERF.md).</summary>
    public double LastFirstPaintMs { get; private set; }
    public double LastCompleteMs { get; private set; }
    private Stopwatch _loadClock = new();

    public event Action<string>? NavigateRequested;
    public event Action<string>? OpenInNewTabRequested;
    public event Action? StateChanged;
    public event Action<FileItem?, Point>? ContextMenuRequested;
    /// <summary>Right button pressed (the menu opens on release): time to start building the native menu.</summary>
    public event Action<FileItem?>? RightPressed;
    public event Action<string[], string, DragDropEffects>? DropRequested;
    public event Action<string>? SortChanged;
    public event Action<FileItem, string>? RenameRequested;
    public event Action? LoadCompleted;
    public event Action? RestoreSelectedRequested;
    public event Action? RestoreAllRequested;
    public event Action? EmptyBinRequested;

    private readonly Border _binBar = new() { Visibility = Visibility.Collapsed, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 6, 10, 6) };
    private readonly Button _restoreBtn = new();

    /// <summary>The strip shown above the Recycle Bin: restore and empty, one click away.</summary>
    private void BuildBinBar()
    {
        _binBar.SetResourceReference(Border.BackgroundProperty, "TPanelBrush");
        _binBar.SetResourceReference(Border.BorderBrushProperty, "TLineBrush");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        Button Make(Button b, string text, string tip, Action go)
        {
            b.Style = (Style)Application.Current.Resources["WanderButton"];
            b.Content = text; b.ToolTip = tip; b.Margin = new Thickness(0, 0, 8, 0);
            b.Click += (_, _) => go();
            row.Children.Add(b);
            return b;
        }
        Make(_restoreBtn, Tr("Restore selected"), Tr("Puts the selected items back where they were deleted from."), () => RestoreSelectedRequested?.Invoke());
        _restoreBtn.IsEnabled = false;
        Make(new Button(), Tr("Restore all"), Tr("Puts every item of the Recycle Bin back where it was deleted from."), () => RestoreAllRequested?.Invoke());
        Make(new Button(), Tr("Empty Recycle Bin"), Tr("Permanently deletes everything in the Recycle Bin. This cannot be undone."), () => EmptyBinRequested?.Invoke());
        _binBar.Child = row;
        SetRow(_binBar, 0);
        Children.Add(_binBar);
    }

    public FolderView()
    {
        _header = new FileHeader(() => (SortColumn, SortDescending));
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        BuildBinBar();
        SetRow(_header, 1);
        System.Windows.Automation.AutomationProperties.SetName(_list, Tr("Files"));
        Children.Add(_header);
        _header.SortRequested += OnSortRequested;

        _list.Style = (Style)Application.Current.Resources["WanderList"];
        _list.ItemsSource = _items;
        _list.AllowDrop = true;
        _list.SelectionMode = SelectionMode.Extended;
        _list.SetValue(TextSearch.TextPathProperty, "Name");
        _list.IsTextSearchEnabled = true; // type the first letters of a name to jump to it, like in Explorer
        _list.SizeChanged += (_, _) => UpdateRowWidth();
        _list.PreviewMouseWheel += OnBandWheel;
        IconCache.ExtWarmed += OnExtWarmed;
        _driveTimer.Tick += (_, _) => UpdateDrives();
        _list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => { if (e.ViewportWidthChange != 0) UpdateRowWidth(); }));
        _list.Loaded += (_, _) => { _scroll = null; UpdateRowWidth(); ColumnModel.Changed += UpdateRowWidth; };
        _list.Unloaded += (_, _) => ColumnModel.Changed -= UpdateRowWidth;
        _list.SelectionChanged += (_, _) => { _restoreBtn.IsEnabled = _list.SelectedItems.Count > 0; StateChanged?.Invoke(); };
        _list.PreviewMouseLeftButtonDown += OnPreviewMouseDown;
        _list.PreviewMouseMove += OnPreviewMouseMove;
        _list.PreviewMouseLeftButtonUp += OnPreviewMouseUp;
        _list.PreviewMouseRightButtonDown += OnPreviewRightDown;
        _list.PreviewMouseRightButtonUp += OnRightUp;
        _list.MouseDoubleClick += OnDoubleClick;
        _list.PreviewKeyDown += OnListKeyDown;
        WatchKeyboard();
        _list.PreviewMouseWheel += OnWheel;
        _list.DragOver += OnDragOver;
        _list.DragLeave += (_, _) => ClearDropHighlight();
        _list.Drop += OnDrop;
        _list.LostMouseCapture += (_, _) => EndBand();

        var host = new Grid();
        host.Children.Add(_list);
        _band.SetResourceReference(Border.BackgroundProperty, "TSelectBrush");
        _band.SetResourceReference(Border.BorderBrushProperty, "TAccentBrush");
        _overlay.Children.Add(_band);
        host.Children.Add(_overlay);
        host.Children.Add(_message);
        host.Children.Add(_skeleton);
        SetRow(host, 2);
        Children.Add(host);

        _watchTimer.Tick += (_, _) => { _watchTimer.Stop(); ApplyPendingChanges(); };
        _loadingTimer.Tick += (_, _) => { _loadingTimer.Stop(); if (!_loaded) { _message.Visibility = Visibility.Collapsed; _skeleton.Start(); } };
        _slowTimer.Tick += OnSlowClick;
        AppSettings.Changed += OnSettingsChanged;
        _list.GroupStyle.Add(BuildGroupStyle());
        _list.SetValue(VirtualizingPanel.IsVirtualizingWhenGroupingProperty, true);
        ApplyView(AppSettings.Current.View);
    }

    // =====================================================================================================
    //  Chargement
    // =====================================================================================================

    /// <param name="state">What this folder looked like when its tab was left.</param>
    public void Load(string path, string? selectName = null, bool keepSelection = false, ViewState? state = null)
    {
        if (keepSelection && path == _path) state = Capture();
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _restore = state?.Path == path ? state : null;
        if (path != _path) _current = _anchor = null;
        bool sameFolder = path == _path;
        if (!sameFolder) _arrive = _path.Length == 0 ? null : Below(path, _path) ? 14 : Below(_path, path) ? -14 : 0;
        _path = path;
        _selectName = selectName;
        _loaded = false;
        LastError = null; _gone = false;
        ColumnModel.SetBinMode(path == FolderReader.RecycleBin);
        LoadSort(path);
        _header.Update();
        _binBar.Visibility = path == FolderReader.RecycleBin ? Visibility.Visible : Visibility.Collapsed;
        ShowZipBar(path);
        StopWatching();
        bool remote = Reach.IsRemote(path);
        if (!remote) Watch(path, MakeWatcher(path));
        ResetCloud();
        _loadClock.Restart();
        LastFirstPaintMs = 0;
        _loadingTimer.Stop();
        _skeleton.Stop();
        _loadingTimer.Start();
        if (_view.Length > 0 && Wanted(AppSettings.Current.View) != _view)
        {
            _items.ReplaceAll(Array.Empty<FileItem>());      // the old folder must not show for an instant in the other presentation
            ApplyView(AppSettings.Current.View);
        }
        _header.Visibility = _view == "details" ? Visibility.Visible : Visibility.Collapsed;
        if (IsThisPc) _driveTimer.Start(); else _driveTimer.Stop();

        var s = AppSettings.Current;
        _seenKey = SeenFolders.Key(path, OrderOf(path, SortColumn), SortDescending);
        if (!sameFolder && SeenFolders.Get(_seenKey) is { } seen)
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => { if (!cts.IsCancellationRequested && !_loaded) OnBatch(seen, false); });
        _ = Task.Run(() =>
        {
            try
            {
                string sortCol = OrderOf(path, SortColumn); bool sortDesc = SortDescending;
                if (remote && !FolderReader.IsVirtual(path))
                {
                    // everything that asks the other computer happens here: it may be off, and take 40 s to say so
                    if (!Directory.Exists(path)) throw new DirectoryNotFoundException();
                    var w = MakeWatcher(path);
                    Dispatcher.BeginInvoke(() => { if (cts.IsCancellationRequested) w?.Dispose(); else Watch(path, w); });
                }
                FolderReader.Read(path, s.ShowHidden, sortCol, sortDesc, cts.Token, (items, final) =>
                {
                    if (cts.IsCancellationRequested) return;
                    Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
                    {
                        if (cts.IsCancellationRequested) return;
                        OnBatch(items, final);
                    });
                });
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Dispatcher.BeginInvoke(() => { if (!cts.IsCancellationRequested) OnLoadError(ex); });
            }
        }, cts.Token);
    }

    private string _seenKey = "";
    private double? _arrive;
    private static bool Below(string path, string parent) => parent == FolderReader.ThisPc ? !FolderReader.IsVirtual(path) : path.StartsWith(parent.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>A new folder slides in a little: from the right when going deeper, from the left when going back up. A refresh does not move.</summary>
    private void Arrive()
    {
        if (_arrive is not { } dx) return;
        _arrive = null;
        Motion.Enter(_list, dx: dx, ms: 160, opacity: 0.25);
    }

    public void Refresh() => Load(_path, null, keepSelection: true);

    private void OnBatch(IReadOnlyList<FileItem> items, bool final)
    {
        _loadingTimer.Stop();
        _skeleton.Stop();
        Arrive();
        if (LastFirstPaintMs == 0) LastFirstPaintMs = _loadClock.Elapsed.TotalMilliseconds;
        if (!final)
        {
            _message.Visibility = Visibility.Collapsed;
            _items.ReplaceAll(_filter.Length == 0 && ItemFilter == null ? items : items.Where(Passes));
            StateChanged?.Invoke();
            return;
        }
        _all.Clear();
        _all.AddRange(items);
        if (Grouping.IsActive(Group)) Sorting.Sort(_all, OrderOf(_path, SortColumn), SortDescending, Group);
        RebuildIndex();
        ReplaceShown();
        _loaded = true;
        LastCompleteMs = _loadClock.Elapsed.TotalMilliseconds;
        if (!IsVirtual) SeenFolders.Keep(_seenKey, _all, LastCompleteMs);
        RestoreSelection();
        UpdateMessage();
        StateChanged?.Invoke();
        LoadCompleted?.Invoke();
        ScanCloud(false);
        AskNetworkDrives();
    }

    private void OnLoadError(Exception ex)
    {
        _loadingTimer.Stop();
        _skeleton.Stop();
        _all.Clear(); _byName.Clear(); _items.ReplaceAll(Array.Empty<FileItem>());
        SeenFolders.Forget(_seenKey);
        _loaded = true;
        _gone = ex is DirectoryNotFoundException or FileNotFoundException;
        LastError = ex switch
        {
            UnauthorizedAccessException when FolderReader.IsServer(_path) => ex.Message,
            UnauthorizedAccessException => Tr("Access to this folder is denied."),
            DirectoryNotFoundException when Reach.DriveGone(_path) => Tr("This drive is not connected. Connect it, then press F5."),
            DirectoryNotFoundException => Tr("This folder cannot be found."),
            FileNotFoundException => Tr("This folder cannot be found."),
            IOException io => io.Message,
            _ => ex.Message,
        };
        ShowMessage(LastError);
        StateChanged?.Invoke();
        LoadCompleted?.Invoke();
    }

    private void RebuildIndex()
    {
        _byName.Clear();
        foreach (var i in _all) _byName[i.Name] = i;
    }

    private void ReplaceShown()
    {
        // with groups, WPF looks for each selected row by counting from the first one, for every row: minutes in a folder of 100,000 files
        if (Grouping.IsActive(Group) && _list.SelectedItems.Count > 0) _list.UnselectAll();
        if (_filter.Length == 0 && ItemFilter == null) _items.ReplaceAll(_all);
        else _items.ReplaceAll(_all.Where(Passes));
    }

    /// <summary>Wander's Open/Save window: only the files of the chosen type (folders always show). Null: every file.</summary>
    public Func<FileItem, bool>? ItemFilter
    {
        get => _itemFilter;
        set { _itemFilter = value; if (_loaded) { ReplaceShown(); UpdateMessage(); StateChanged?.Invoke(); } }
    }
    private Func<FileItem, bool>? _itemFilter;

    /// <summary>Wander's Open/Save window: a file opened (double-click, Enter) is chosen instead of being opened.</summary>
    public Action<FileItem>? FileActivated { get; set; }

    private bool Passes(FileItem i) =>
        (_itemFilter == null || i.IsDir || _itemFilter(i)) && (_query == null || _query.Matches(i.Name, i.IsDir, i.Size, i.Modified));

    private void UpdateMessage()
    {
        if (_items.Count > 0) { _message.Visibility = Visibility.Collapsed; return; }
        if (_filter.Length > 0) _message.Show("\uE721", Tr("No item matches the filter."), Tr("Esc clears the filter. Ctrl+E searches the subfolders too."));
        else if (IsRecycleBin) _message.Show("\uE74D", Tr("The Recycle Bin is empty."));
        else if (_path == FolderReader.Network) _message.Show("\uE839", Tr("No computer found."), Tr("Type a computer name in the address bar to open one."));
        else if (FolderReader.IsServer(_path)) _message.Show("\uE839", Tr("No shared folder found on this computer."));
        else if (_itemFilter != null && _all.Count > 0) _message.Show("\uE8B7", Tr("Nothing to choose here."), Tr("This folder only has files of other types."));
        else _message.Show("\uE8B7", Tr("This folder is empty."), Tr("Drop files here, or press Ctrl+Shift+N for a new folder."));
    }

    private void ShowMessage(string text) => _message.Show("\uE7BA", text);

    private void RestoreSelection()
    {
        if (_selectName != null && _byName.TryGetValue(_selectName, out var one) && _items.Contains(one))
        {
            _list.SelectedItem = one;
            ScrollTo(one);
            MoveTo(one);
        }
        else if (_restore is { } r)
        {
            if (r.Selected.Count > 0) _list.Select(_items.Where(it => r.Selected.Contains(it.Name)).ToList());
            if (r.X > 0 || r.Y > 0)
            {
                try { _list.UpdateLayout(); if (FindScrollViewer(_list) is { } sv) { sv.ScrollToVerticalOffset(r.Y); sv.ScrollToHorizontalOffset(r.X); _list.UpdateLayout(); } } catch { }
            }
            FileItem? Named(string? name) => name != null && _byName.TryGetValue(name, out var it) && _items.Contains(it) ? it : null;
            var at = Named(r.Current) ?? (r.Index >= 0 && _items.Count > 0 ? _items[Math.Min(r.Index, _items.Count - 1)] : null);
            if (at != null) MoveTo(at, Named(r.Anchor));
        }
        else if (HasKeyboard && !_list.IsKeyboardFocusWithin) _list.Focus();
        _selectName = null; _restore = null;
    }

    // =====================================================================================================
    //  Where the keyboard is: the arrows and Shift + arrows go on from there, whatever changed the list meanwhile
    // =====================================================================================================

    private FileItem? _current, _anchor;
    private bool _lost;                 // the list was changed by Wander: WPF no longer knows where the keyboard was
    private bool _hadKeyboard;
    private ViewState? _restore;

    /// <summary>What this folder looks like now: selection, place of the keyboard and of the scroll bar, filter.</summary>
    public ViewState? Capture()
    {
        if (!_loaded) return _restore;
        var sv = FindScrollViewer(_list);
        return new ViewState(_path, _filter, Selected.Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase),
            _current?.Name, _anchor?.Name, _current == null ? -1 : _items.IndexOf(_current), sv?.HorizontalOffset ?? 0, sv?.VerticalOffset ?? 0);
    }

    private void WatchKeyboard()
    {
        _list.GotKeyboardFocus += (_, e) =>
        {
            _hadKeyboard = true;
            if (e.NewFocus is not ListBoxItem { DataContext: FileItem it }) return;
            _current = it; _lost = false;
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) _anchor = it;
        };
        _list.LostKeyboardFocus += (_, e) => { if (e.NewFocus is DependencyObject d and not Window && !IsInList(d)) _hadKeyboard = false; };
    }

    private bool IsInList(DependencyObject d) => ReferenceEquals(d, _list) || d is System.Windows.Media.Visual v && _list.IsAncestorOf(v);

    /// <summary>The keyboard is in the list, or was when its row disappeared: never taken from a text box or another pane.</summary>
    private bool HasKeyboard => _list.IsKeyboardFocusWithin || _hadKeyboard && Keyboard.FocusedElement is null or Window;

    /// <summary>The keyboard goes on from this item.</summary>
    private void MoveTo(FileItem item, FileItem? anchor = null)
    {
        _current = item; _anchor = anchor ?? item; _lost = true;
        if (HasKeyboard && Keyboard.FocusedElement is not TextBox { IsVisible: true }) FocusCurrent();
    }

    private bool FocusCurrent()
    {
        if (_current is not { } item || _list.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem row) return false;
        var anchor = _anchor;
        if (!row.IsKeyboardFocused) row.Focus();
        _current = item; _anchor = anchor ?? item; _lost = false;
        _list.StartFrom(item);
        _list.StartFrom(_anchor);
        return true;
    }

    public void ScrollTo(FileItem item)
    {
        // Synchronously, before the next frame: scrolling later (at Loaded priority) drew the new folder at the top for one frame, then jumped.
        try { _list.UpdateLayout(); _list.ScrollIntoView(item); _list.UpdateLayout(); } catch { }
    }

    // =====================================================================================================
    //  Filtre, tri, vue
    // =====================================================================================================

    public void SetFilter(string text)
    {
        text = text.Trim();
        if (text == _filter) return;
        _filter = text;
        _query = text.Length == 0 ? null : SearchQuery.Parse(text);          // the words of the search window work here too: *.pdf, type:image, date:week
        if (_query is { Content: { } inside }) { _query.Words.Add(inside.ToLowerInvariant()); _query.Content = null; }      // only names are looked at here
        if (!_loaded) return;
        var keep = Selected;
        ReplaceShown();
        if (keep.Count > 0) _list.Select(keep.Where(Passes).ToList());
        _lost = true;
        UpdateMessage();
        StateChanged?.Invoke();
    }

    private void OnSortRequested(string column) =>
        SetSort(column, SortColumn == column ? !SortDescending : false);

    // ----- sort, remembered per folder (a sort chosen in the Recycle Bin stays in the Recycle Bin) -----
    public string SortColumn { get; private set; } = "name";
    public bool SortDescending { get; private set; }

    /// <summary>Sorts this folder by this column, and remembers it for this folder only.</summary>
    public void SetSort(string column, bool descending)
    {
        SortColumn = column; SortDescending = descending;
        var map = AppSettings.Current.FolderSorts;
        if ((column, descending) == DefaultSort(_path)) map.Remove(_path);
        else
        {
            if (!map.ContainsKey(_path) && map.Count >= 500) map.Remove(map.Keys.First());   // keeps the file small
            map[_path] = descending ? column + "|desc" : column;
        }
        AppSettings.Notify(raise: false);
        SortChanged?.Invoke(column);                     // the window resorts this view
    }

    private static readonly string RecentPath = Environment.GetFolderPath(Environment.SpecialFolder.Recent);

    /// <summary>By name; the Downloads folder shows what came last first, and Recent what was opened last.</summary>
    internal static (string Column, bool Descending) DefaultSort(string path) => IsDownloads(path) || (RecentPath.Length > 0 && string.Equals(path, RecentPath, StringComparison.OrdinalIgnoreCase)) ? ("date", true) : ("name", false);

    /// <summary>By date, Downloads is in order of arrival (see <see cref="Sorting.Arrived"/>).</summary>
    internal static string OrderOf(string path, string column) => column == "date" && IsDownloads(path) ? Sorting.Arrived : column;

    private static readonly string DownloadsPath = System.IO.Path.TrimEndingDirectorySeparator(Known.Downloads);
    private static bool IsDownloads(string path) => string.Equals(System.IO.Path.TrimEndingDirectorySeparator(path), DownloadsPath, StringComparison.OrdinalIgnoreCase);

    private void LoadSort(string path)
    {
        (SortColumn, SortDescending) = DefaultSort(path);
        if (!AppSettings.Current.FolderSorts.TryGetValue(path, out var v) || string.IsNullOrEmpty(v)) return;
        int bar = v.IndexOf('|');
        string col = bar < 0 ? v : v.Substring(0, bar);
        bool shown = ColumnModel.All.Any(c => c.Id == col && (path == FolderReader.RecycleBin ? !c.HideInBin : !c.BinOnly));
        if (!shown) return;
        SortColumn = col; SortDescending = bar >= 0 && v.Substring(bar + 1) == "desc";
    }

    public void Resort()
    {
        if (!_loaded) return;
        var s = AppSettings.Current;
        var keep = Selected.Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (Grouping.IsActive(Group)) _list.UnselectAll();
        Sorting.Sort(_all, OrderOf(_path, SortColumn), SortDescending, Group);
        ReplaceShown();
        if (keep.Count > 0) _list.Select(_items.Where(it => keep.Contains(it.Name)).ToList());
        if (_current != null && _items.Contains(_current)) MoveTo(_current, _anchor);
        _header.Update();
    }

    private DispatcherTimer? _sizeTimer;

    /// <summary>The size of a folder has just been computed: when the list is sorted by size, it goes to its place (several at a time).</summary>
    public void OnFolderSized()
    {
        if (SortColumn != "size") return;
        if (_sizeTimer == null)
        {
            _sizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _sizeTimer.Tick += (_, _) =>
            {
                if (Keyboard.FocusedElement is TextBox || Mouse.LeftButton == MouseButtonState.Pressed) return;     // not while renaming or dragging: next time
                _sizeTimer.Stop();
                if (!_loaded || SortColumn != "size") return;
                var order = Sorting.Comparer(OrderOf(_path, SortColumn), SortDescending, Group);
                bool sorted = true;
                for (int i = 1; i < _all.Count && sorted; i++) sorted = order(_all[i - 1], _all[i]) <= 0;
                if (sorted) return;
                double at = (_scroll ??= FindScrollViewer(_list))?.VerticalOffset ?? 0;
                Resort();
                _scroll?.ScrollToVerticalOffset(at);
            };
        }
        if (_sizeTimer.IsEnabled) return;
        _sizeTimer.Interval = TimeSpan.FromMilliseconds(_all.Count > 3000 ? 1500 : 300);      // a long list is not put in order at every moment
        _sizeTimer.Start();
    }

    /// <summary>Ctrl + mouse wheel zooms the Icons view (tile size), like the Windows Explorer.</summary>
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || _view != "icons") return;
        Zoom(e.Delta > 0 ? IconCell.Step : -IconCell.Step);
        e.Handled = true;
    }

    public static void Zoom(int delta)
    {
        int size = Math.Clamp(delta == 0 ? IconCell.DefaultSize : AppSettings.Current.IconSize + delta, IconCell.MinSize, IconCell.MaxSize);
        if (size == AppSettings.Current.IconSize) return;
        AppSettings.Current.IconSize = size;
        AppSettings.Notify();
    }

    /// <summary>Group mode in effect: only the Details view shows group headers.</summary>
    private string Group => _view == "details" ? AppSettings.Current.GroupBy : "none";
    private string _appliedGroup = "none";

    /// <summary>Applies the "Group by" setting: group headers in the list, and the grouped sort order.</summary>
    private void ApplyGrouping()
    {
        string g = Group;
        if (g == _appliedGroup) return;
        _appliedGroup = g;
        var keep = Selected;
        if (keep.Count > 0) _list.UnselectAll();           // see ReplaceShown
        var view = CollectionViewSource.GetDefaultView(_items);
        using (view.DeferRefresh())
        {
            view.GroupDescriptions.Clear();
            if (Grouping.IsActive(g)) view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FileItem.Group)));
        }
        if (!_loaded) return;
        Resort();
        if (keep.Count > 0) _list.Select(keep);
    }

    private static GroupStyle BuildGroupStyle()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("Name"));
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.FontSizeProperty, 13.0);
        text.SetResourceReference(TextBlock.ForegroundProperty, "TLinkBrush");
        var count = new FrameworkElementFactory(typeof(TextBlock));
        count.SetBinding(TextBlock.TextProperty, new Binding("ItemCount") { StringFormat = "  ({0})" });
        count.SetValue(TextBlock.FontSizeProperty, 12.0);
        count.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        row.SetValue(FrameworkElement.MarginProperty, new Thickness(14, 12, 0, 4));
        row.AppendChild(text); row.AppendChild(count);
        var panel = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
        // WPF pushes the rows of a group 5 px to the right: they no longer stood under the titles of their columns
        var group = new FrameworkElementFactory(typeof(StackPanel));
        group.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        group.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        var container = new Style(typeof(GroupItem));
        container.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(GroupItem)) { VisualTree = group }));
        return new GroupStyle { ContainerStyle = container, HeaderTemplate = new DataTemplate { VisualTree = row }, Panel = new ItemsPanelTemplate(panel) };
    }

    private int _appliedIconSize = AppSettings.Current.IconSize;

    private void OnSettingsChanged()
    {
        ApplyGrouping();
        if (_view == "icons" && _appliedIconSize != AppSettings.Current.IconSize) { _view = ""; ApplyView("icons"); }
        if (Wanted(AppSettings.Current.View) != _view) ApplyView(AppSettings.Current.View);
        if (_loaded && ShowHiddenChanged()) Refresh();
        else Resort();
    }

    private bool _lastShowHidden = AppSettings.Current.ShowHidden;
    private bool ShowHiddenChanged()
    {
        bool changed = _lastShowHidden != AppSettings.Current.ShowHidden;
        _lastShowHidden = AppSettings.Current.ShowHidden;
        return changed;
    }

    /// <summary>This PC always shows its drives as tiles with their free space; every other folder uses the chosen view.</summary>
    private string Wanted(string view) => IsThisPc ? "drives" : view;

    private readonly DispatcherTimer _driveTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private bool _readingDrives;

    /// <summary>Keeps the free space of This PC right while it is on screen, and shows a drive that was just plugged in or removed.</summary>
    public async void UpdateDrives()
    {
        // the drive of this folder has gone (unplugged, or a letter given by "subst" and taken back): its old list must not stay
        if (!IsVirtual && _loaded && _all.Count > 0 && await Gone(Path)) { Refresh(); return; }
        if (!IsThisPc || !_loaded || _readingDrives || !IsVisible || Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
        _readingDrives = true;
        try
        {
            var now = await Task.Run(FolderReader.ReadDrives);
            if (!IsThisPc || !_loaded) return;
            if (!now.Select(d => (d.FullPath, d.Name)).ToHashSet().SetEquals(_all.Select(d => (d.FullPath, d.Name)))) { Refresh(); return; }
            foreach (var d in now) if (d.Size > 0) SetSpace(d.FullPath, d.Size, d.Free);
        }
        catch { /* next time */ }
        finally { _readingDrives = false; }
    }

    private static Task<bool> Gone(string path) => Task.Run(() =>
    {
        string? root = System.IO.Path.GetPathRoot(PathUtil.Plain(path));
        return root is { Length: 3 } && !Environment.GetLogicalDrives().Contains(root, StringComparer.OrdinalIgnoreCase);
    });

    private void SetSpace(string root, long size, long free)
    {
        var it = _all.FirstOrDefault(d => d.IsDrive && d.FullPath == root);
        if (it == null || (it.Size == size && it.Free == free)) return;
        it.Size = size; it.Free = free;
        it.NotifyRefresh();
    }

    /// <summary>The space of network drives comes after the others are shown: their computer may be off, and take 40 s to say so.</summary>
    private void AskNetworkDrives()
    {
        if (!IsThisPc) return;
        foreach (var d in _all.Where(d => Reach.IsRemote(d.FullPath)))
        {
            string root = d.FullPath;
            Task.Run(() =>
            {
                try
                {
                    var i = new DriveInfo(root);
                    long size = i.TotalSize, free = i.AvailableFreeSpace;
                    Dispatcher.BeginInvoke(() => { if (IsThisPc) SetSpace(root, size, free); });
                }
                catch { /* not reachable: its type is shown instead */ }
            });
        }
    }

    public void ApplyView(string view)
    {
        view = Wanted(view);
        if (view == _view) return;
        _view = view;
        _appliedIconSize = AppSettings.Current.IconSize;
        _header.Visibility = view == "details" ? Visibility.Visible : Visibility.Collapsed;
        var template = new DataTemplate();
        Type visual;
        FrameworkElementFactory panel;
        switch (view)
        {
            case "icons":
                visual = typeof(IconCell);
                panel = new FrameworkElementFactory(typeof(VirtualWrapPanel));
                panel.SetValue(VirtualWrapPanel.ItemWidthProperty, IconCell.CellWidth);
                panel.SetValue(VirtualWrapPanel.ItemHeightProperty, IconCell.CellHeightValue);
                panel.SetValue(VirtualWrapPanel.ColumnFlowProperty, false);
                _list.ItemContainerStyle = (Style)Application.Current.Resources["WanderTile"];
                _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
                _list.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
                _list.Padding = new Thickness(8, 6, 8, 6);
                break;
            case "drives":
                visual = typeof(DriveCell);
                panel = new FrameworkElementFactory(typeof(VirtualWrapPanel));
                panel.SetValue(VirtualWrapPanel.ItemWidthProperty, DriveCell.CellWidth);
                panel.SetValue(VirtualWrapPanel.ItemHeightProperty, DriveCell.CellHeight);
                panel.SetValue(VirtualWrapPanel.ColumnFlowProperty, false);
                _list.ItemContainerStyle = (Style)Application.Current.Resources["WanderTile"];
                _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
                _list.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
                _list.Padding = new Thickness(8, 6, 8, 6);
                break;
            case "list":
                visual = typeof(ListCell);
                panel = new FrameworkElementFactory(typeof(VirtualWrapPanel));
                panel.SetValue(VirtualWrapPanel.ItemWidthProperty, ListCell.CellWidth);
                panel.SetValue(VirtualWrapPanel.ItemHeightProperty, ListCell.CellHeight);
                panel.SetValue(VirtualWrapPanel.ColumnFlowProperty, true);
                _list.ItemContainerStyle = (Style)Application.Current.Resources["WanderTile"];
                _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
                _list.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
                _list.Padding = new Thickness(8, 6, 8, 6);
                break;
            default:
                visual = typeof(FileRow);
                panel = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
                panel.SetValue(VirtualizingPanel.IsVirtualizingProperty, true);
                panel.SetValue(VirtualizingPanel.VirtualizationModeProperty, VirtualizationMode.Recycling);
                _list.ItemContainerStyle = (Style)Application.Current.Resources["WanderDetailsRow"];
                _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
                _list.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
                _list.Padding = new Thickness(0);
                break;
        }
        template.VisualTree = new FrameworkElementFactory(visual);
        _list.ItemTemplate = template;
        _list.ItemsPanel = new ItemsPanelTemplate(panel);
        _header.Update();
        ApplyGrouping();
        UpdateRowWidth();
    }

    private void OnExtWarmed(string key)
    {
        if (!_loaded && _items.Count == 0) return;
        bool dir = key == "\\dir";
        foreach (var it in _items)
            if (it.Visual != null && (dir ? it.IsDir : !it.IsDir && string.Equals(it.Ext, key, StringComparison.OrdinalIgnoreCase))) it.NotifyRefresh();
    }

    private ScrollViewer? _scroll;

    /// <summary>
    /// Details rows are only as wide as their columns: no rule, hover or selection fill runs into the empty room on the right.
    /// The width goes to the ListBox Tag, which the WanderDetailsRow template binds.
    /// </summary>
    private void UpdateRowWidth()
    {
        if (_view != "details") { _list.Tag = null; return; }
        _scroll ??= FindScrollViewer(_list);
        double viewport = _scroll is { ViewportWidth: > 0 } ? _scroll.ViewportWidth : _list.ActualWidth;
        if (viewport <= 0) return;
        _list.Tag = Math.Min(viewport, ColumnModel.FullWidth);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject d)
    {
        for (int i = 0, n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i < n; i++)
        {
            var ch = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            if (ch is ScrollViewer sv) return sv;
            if (FindScrollViewer(ch) is { } f) return f;
        }
        return null;
    }

    // =====================================================================================================
    //  Selection
    // =====================================================================================================

    public List<FileItem> Selected => _list.SelectedItems.Cast<FileItem>().ToList();
    public int SelectedCount => _list.SelectedItems.Count;
    public IEnumerable<FileItem> AllShown => _items;

    public void SelectAll() => _list.SelectAll();
    public void SelectNone() => _list.UnselectAll();

    public void InvertSelection()
    {
        var sel = new HashSet<FileItem>(Selected);
        _list.Select(_items.Where(i => !sel.Contains(i)).ToList());
    }

    /// <summary>Adds (or removes) every shown item matching <paramref name="match"/> to the selection.</summary>
    public int SelectWhere(Func<FileItem, bool> match, bool select)
    {
        var hit = _items.Where(match).ToHashSet();
        var before = Selected.ToHashSet();
        _list.Select(_items.Where(i => select ? hit.Contains(i) || before.Contains(i) : before.Contains(i) && !hit.Contains(i)).ToList());
        return hit.Count;
    }

    public System.Collections.Generic.IList<FileItem> ShownItems => _items;

    public void SelectByName(string name)
    {
        if (_byName.TryGetValue(name, out var it) && _items.Contains(it))
        {
            _list.SelectedItem = it;
            ScrollTo(it);
            MoveTo(it);
        }
    }

    /// <summary>Screenshot hook (<c>--show skeleton</c>): the placeholder rows as they look during a slow load.</summary>
    internal void ShowSkeletonForTest() { _items.ReplaceAll(Array.Empty<FileItem>()); _message.Visibility = Visibility.Collapsed; _skeleton.Start(); }

    public void FocusList()
    {
        if (_current != null && _items.Contains(_current) && FocusCurrent()) return;
        if (_list.SelectedItem != null && _list.ItemContainerGenerator.ContainerFromItem(_list.SelectedItem) is ListBoxItem c) c.Focus();
        else _list.Focus();
    }

    // =====================================================================================================
    //  Mouse: open, context menu, slow click = rename, selection rectangle
    // =====================================================================================================

    private FileItem? ItemAt(DependencyObject? source)
    {
        if (source == null) return null;
        var c = ItemsControl.ContainerFromElement(_list, source) as ListBoxItem;
        if (c != null && FindRow(c) is { } row && Mouse.GetPosition(row).X > row.ContentWidth) return null;   // the empty room right of the columns is not the file
        return c?.DataContext as FileItem ?? c?.Content as FileItem;
    }

    private static bool IsOnScrollBar(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is System.Windows.Controls.Primitives.ScrollBar) return true;
            d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private static FileRow? FindRow(DependencyObject d)
    {
        for (int i = 0, n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i < n; i++)
        {
            var ch = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            if (ch is FileRow r) return r;
            if (ch is ListBoxItem) continue;
            if (FindRow(ch) is { } found) return found;
        }
        return null;
    }

    public void OpenItem(FileItem it)
    {
        if (it.IsDir) NavigateRequested?.Invoke(it.FullPath);
        else if (it.Ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) && FileLauncher.ShortcutTarget(it.FullPath) is { } folder && Directory.Exists(folder))
            NavigateRequested?.Invoke(folder);   // a shortcut to a folder opens in Wander, not in the Windows Explorer
        else if (FileActivated != null) FileActivated(it);
        else if (IsInZip) OpenFromZip(it);
        else if (it.Ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) && ZipFolder.OpensLikeFolder) NavigateRequested?.Invoke(it.FullPath);
        else
        {
            string? err = FileLauncher.Open(it.FullPath);
            if (err != null) Toast.Show(Tr("Could not open this file: {0}", err), true);
        }
    }

    public void OpenSelection()
    {
        var sel = Selected;
        if (sel.Count == 0) return;
        if (sel.Count == 1) { OpenItem(sel[0]); return; }
        foreach (var f in sel.Where(s => !s.IsDir)) OpenItem(f);
        var dirs = sel.Where(s => s.IsDir).ToList();
        if (dirs.Count == 1) NavigateRequested?.Invoke(dirs[0].FullPath);
        else foreach (var d in dirs) OpenInNewTabRequested?.Invoke(d.FullPath);
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        _slowTimer.Stop();
        if (AppSettings.Current.SingleClick) return;          // already opened by the first click
        var it = ItemAt(e.OriginalSource as DependencyObject);
        if (it != null && e.ChangedButton == MouseButton.Left) OpenItem(it);
    }

    private void OnPreviewRightDown(object sender, MouseButtonEventArgs e)
    {
        var it = ItemAt(e.OriginalSource as DependencyObject);
        if (it == null) { _list.UnselectAll(); RightPressed?.Invoke(null); return; }
        if (!_list.SelectedItems.Contains(it))
        {
            _list.UnselectAll();
            _list.SelectedItem = it;
        }
        e.Handled = true; // keeps the multiple selection
        RightPressed?.Invoke(it);
    }

    private void OnRightUp(object sender, MouseButtonEventArgs e)
    {
        var it = ItemAt(e.OriginalSource as DependencyObject);
        ContextMenuRequested?.Invoke(it, PointToScreen(e.GetPosition(this)));
        e.Handled = true;
    }

    // --- slow click on an already selected name: rename ---
    private readonly DispatcherTimer _slowTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private FileItem? _slowCandidate;
    private Point _downPoint;
    private bool _dragArmed;
    private FileItem? _dragItem;

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _slowTimer.Stop();
        if (IsOnScrollBar(e.OriginalSource as DependencyObject)) return;   // dragging the scroll bar is not a selection rectangle
        _downPoint = e.GetPosition(_list);
        var it = ItemAt(e.OriginalSource as DependencyObject);
        _dragArmed = false; _dragItem = null;
        if (Renaming || FileVisual.InNameBox(e.OriginalSource)) { _slowCandidate = null; return; }      // a press in the name box selects text: the file itself must not leave with the mouse
        if (it == null)
        {
            if (Keyboard.Modifiers == ModifierKeys.None) _list.UnselectAll();
            StartBand(e);
            return;
        }
        _dragItem = it;
        _dragArmed = e.Timestamp != FileVisual.RenameEndedAt;      // the press that ends a rename only ends it
        bool onName = e.OriginalSource is TextBlock { Tag: "name" };
        _slowCandidate = onName && e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None
                         && _list.SelectedItems.Count == 1 && ReferenceEquals(_list.SelectedItem, it) && !it.IsDrive
            ? it : null;
        // An already selected item that starts being dragged must not lose the rest of the selection.
        if (_list.SelectedItems.Contains(it) && _list.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None)
            e.Handled = true;
    }

    private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_band.Visibility == Visibility.Visible || _bandActive)
        {
            EndBand();
            e.Handled = true;      // the list no longer holds the mouse: the column title or the folder under it would take this release for a click
            return;
        }
        var it = ItemAt(e.OriginalSource as DependencyObject);
        var up = e.GetPosition(_list);
        bool plainClick = it != null && _dragArmed && ReferenceEquals(it, _dragItem) && Keyboard.Modifiers == ModifierKeys.None
            && Math.Abs(up.X - _downPoint.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(up.Y - _downPoint.Y) < SystemParameters.MinimumVerticalDragDistance;
        if (plainClick && AppSettings.Current.SingleClick)
        {
            _dragArmed = false; _slowCandidate = null;
            _list.UnselectAll(); _list.SelectedItem = it;
            OpenItem(it!);
            e.Handled = true;
            return;
        }
        if (it != null && _list.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None && _dragArmed && _list.SelectedItems.Contains(it))
        {
            // released without dragging: the selection shrinks to the clicked item
            _list.UnselectAll();
            _list.SelectedItem = it;
        }
        _dragArmed = false;
        if (_slowCandidate != null && ReferenceEquals(_slowCandidate, it)) _slowTimer.Start();
        else _slowCandidate = null;
    }

    private void OnSlowClick(object? s, EventArgs e)
    {
        _slowTimer.Stop();
        var it = _slowCandidate; _slowCandidate = null;
        if (it != null && _list.SelectedItems.Count == 1 && ReferenceEquals(_list.SelectedItem, it)) BeginRename(it);
    }

    // --- selection rectangle ---
    private bool _bandActive;
    private Point _bandStart;
    private double _bandScrollX0, _bandScrollY0;
    private DispatcherTimer? _bandTimer;
    private Point _bandPointer;

    /// <summary>Bench hook: drags a rectangle, scrolls ten rows under it and reports how many items it selected before and after.</summary>
    internal string BandSelfTest()
    {
        _scroll ??= FindScrollViewer(_list);
        _bandActive = true; _bandStart = new Point(300, 20); _bandScrollX0 = 0; _bandScrollY0 = _scroll?.VerticalOffset ?? 0; _bandBase = new();
        UpdateBand(_bandPointer = new Point(300, 200));
        int before = SelectedCount;
        ScrollBand(1, 10);
        int after = SelectedCount;
        double offset = _scroll?.VerticalOffset ?? -1;
        ScrollBand(-1, 10);
        int back = SelectedCount;
        _bandActive = false; _band.Visibility = Visibility.Collapsed; _list.UnselectAll();
        return $"band_selected_before_after_back={before} {after} {back} (offset {offset})";
    }
    private HashSet<FileItem> _bandBase = new();

    private void StartBand(MouseButtonEventArgs e)
    {
        if (_items.Count == 0) return;
        _bandActive = true;
        _bandStart = e.GetPosition(_list);
        _scroll ??= FindScrollViewer(_list);
        _bandScrollX0 = _scroll?.HorizontalOffset ?? 0; _bandScrollY0 = _scroll?.VerticalOffset ?? 0;
        _bandTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _bandTimer.Tick -= OnBandTick; _bandTimer.Tick += OnBandTick; _bandTimer.Start();
        _bandBase = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? new HashSet<FileItem>(Selected) : new HashSet<FileItem>();
        _list.CaptureMouse();
    }

    private void EndBand()
    {
        _bandActive = false;
        _bandTimer?.Stop();
        _band.Visibility = Visibility.Collapsed;
        if (_list.IsMouseCaptured) _list.ReleaseMouseCapture();
    }

    /// <summary>Scrolls the list one notch (the wheel, or the pointer outside the list while dragging), in the direction the list scrolls.</summary>
    private void ScrollBand(int direction, int lines)
    {
        if (_scroll == null) return;
        bool horizontal = _scroll.ComputedVerticalScrollBarVisibility != Visibility.Visible && _scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible;
        for (int i = 0; i < lines; i++)
        {
            if (horizontal) { if (direction < 0) _scroll.LineLeft(); else _scroll.LineRight(); }
            else if (direction < 0) _scroll.LineUp(); else _scroll.LineDown();
        }
        _list.UpdateLayout();
        UpdateBand(_bandPointer);
    }

    /// <summary>Pixels per scroll unit: the Details list scrolls by whole rows, the other views by pixels.</summary>
    private double VerticalUnit() => _view == "details" && _scroll is { CanContentScroll: true } ? RowUnit() : 1;

    /// <summary>Height of one Details row including its rule (rows are all the same).</summary>
    private double RowUnit()
    {
        foreach (var it in _items)
        {
            if (_list.ItemContainerGenerator.ContainerFromItem(it) is ListBoxItem c && c.ActualHeight > 0) return c.ActualHeight;
            break;
        }
        for (int i = 0; i < _list.Items.Count && i < 200; i++)
            if (_list.ItemContainerGenerator.ContainerFromIndex(i) is ListBoxItem c2 && c2.ActualHeight > 0) return c2.ActualHeight;
        return FileRow.RowHeight + 1;
    }

    private void OnBandTick(object? s, EventArgs e)
    {
        if (!_bandActive) { _bandTimer?.Stop(); return; }
        var p = _bandPointer = Mouse.GetPosition(_list);
        if (p.Y < 0) ScrollBand(-1, 1); else if (p.Y > _list.ActualHeight) ScrollBand(1, 1);
        else if (p.X < 0) ScrollBand(-1, 1); else if (p.X > _list.ActualWidth) ScrollBand(1, 1);
    }

    private void OnBandWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_bandActive) return;
        ScrollBand(e.Delta > 0 ? -1 : 1, 3);
        e.Handled = true;
    }

    private void UpdateBand(Point p)
    {
        // the start point belongs to the content: it moves with it when the list scrolls under the held button
        double sx = _bandStart.X - ((_scroll?.HorizontalOffset ?? 0) - _bandScrollX0);
        double sy = _bandStart.Y - ((_scroll?.VerticalOffset ?? 0) - _bandScrollY0) * VerticalUnit();
        double x = Math.Min(sx, p.X), y = Math.Min(sy, p.Y);
        double w = Math.Abs(p.X - sx), h = Math.Abs(p.Y - sy);
        if (w < 3 && h < 3 && _band.Visibility != Visibility.Visible) return;
        Canvas.SetLeft(_band, x); Canvas.SetTop(_band, y);
        _band.Width = w; _band.Height = h;
        _band.Visibility = Visibility.Visible;
        var rect = new Rect(x, y, w, h);
        var hit = new HashSet<FileItem>(_bandBase);
        if (_view == "details" && _scroll is { CanContentScroll: true } && !Grouping.IsActive(Group))
        {
            // Uniform rows: work out which ones the rectangle covers from their index, so rows scrolled out of view (not realized) stay right.
            double unit = RowUnit(), off = _scroll.VerticalOffset * unit;
            double rowWidth = _list.Tag is double tw ? tw : _list.ActualWidth;
            if (x < rowWidth && x + w > 0)
            {
                int i1 = (int)Math.Max(0, Math.Floor((y + off) / unit)), i2 = (int)Math.Min(_items.Count - 1, Math.Floor((y + h + off) / unit));
                for (int i = i1; i <= i2; i++) hit.Add(_items[i]);
            }
        }
        else
        foreach (var it in _items)
        {
            if (_list.ItemContainerGenerator.ContainerFromItem(it) is not ListBoxItem c) continue;
            Point origin;
            try { origin = c.TranslatePoint(new Point(0, 0), _list); } catch { continue; }
            double cw = FindRow(c) is { } row ? row.ContentWidth : c.ActualWidth;
            if (new Rect(origin, new Size(cw, c.ActualHeight)).IntersectsWith(rect)) hit.Add(it);
        }
        var current = new HashSet<FileItem>(Selected);
        if (current.Count(it => !hit.Contains(it)) + hit.Count(it => !current.Contains(it)) > 50) { _list.Select(_items.Where(hit.Contains).ToList()); return; }
        foreach (var it in current) if (!hit.Contains(it)) _list.SelectedItems.Remove(it);
        foreach (var it in hit) if (!current.Contains(it)) _list.SelectedItems.Add(it);
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_bandActive && e.LeftButton == MouseButtonState.Pressed) { UpdateBand(_bandPointer = e.GetPosition(_list)); return; }
        if (_dragArmed && Renaming) _dragArmed = false;
        if (_dragArmed && e.LeftButton == MouseButtonState.Pressed && _dragItem != null)
        {
            var p = e.GetPosition(_list);
            if (Math.Abs(p.X - _downPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(p.Y - _downPoint.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragArmed = false;
            _slowCandidate = null; _slowTimer.Stop();
            if (!_list.SelectedItems.Contains(_dragItem)) { _list.UnselectAll(); _list.SelectedItem = _dragItem; }
            var paths = IsInZip ? TakeOutForDrag() : Selected.Where(i => !i.IsDrive).Select(i => i.FullPath).ToArray();
            if (paths.Length == 0) return;
            var data = new DataObject(DataFormats.FileDrop, paths);
            DragDrop.DoDragDrop(_list, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            ClearDropHighlight();
        }
    }

    // =====================================================================================================
    //  Drag and drop
    // =====================================================================================================

    private FileVisual? _dropVisual;

    private void ClearDropHighlight()
    {
        _dropVisual?.SetDropHighlight(false);
        _dropVisual = null;
    }

    private string DropTarget(DragEventArgs e, out FileItem? folder)
    {
        folder = null;
        var it = ItemAt(e.OriginalSource as DependencyObject);
        if (it != null && it.IsDir && !it.IsDrive) { folder = it; return it.FullPath; }
        if (it != null && it.IsDrive) { folder = it; return it.FullPath; }
        if (it is { IsDir: false } && it.Ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) && !IsVirtual) { folder = it; return it.FullPath; }
        if (ZipFolder.Split(_path, out _, out _)) return _path;
        return IsVirtual ? "" : _path;
    }

    /// <summary>Into an archive, files are always copied: it keeps its own compressed copy, and the originals stay.</summary>
    private static DragDropEffects EffectOf(string[] paths, string target, DragEventArgs e)
    {
        bool zip = ZipFolder.Split(target, out var file, out _) || target.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(PathUtil.ToLong(file = target));
        if (!zip) return ChooseEffect(paths, target, e.KeyStates, e.AllowedEffects);
        return paths.Any(p => p.Equals(file, StringComparison.OrdinalIgnoreCase) || PathUtil.IsSubPath(p, file)) ? DragDropEffects.None : DragDropEffects.Copy & e.AllowedEffects;
    }

    /// <summary>Whether files of a program that does not have them on the disk can be dropped here (a message of Outlook, a picture of a web page).</summary>
    public bool TakesOutside { get; set; } = true;

    /// <summary>Those files, written to the disk. Empty: they could not be, and the user was told why. Most are here when this returns; a browser may still have to download.</summary>
    internal static async System.Threading.Tasks.Task<string[]> Receive(IDataObject data)
    {
        try
        {
            if (!VirtualDrop.IsLater(data)) return VirtualDrop.Save(data).ToArray();
            var coming = VirtualDrop.SaveLater(data);
            if (await System.Threading.Tasks.Task.WhenAny(coming, System.Threading.Tasks.Task.Delay(500)) != coming) Toast.Show(Tr("Loading…"));
            return (await coming).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidCastException or NotImplementedException) { Toast.Show(Tr("These files could not be received: {0}", ex.Message), true); return Array.Empty<string>(); }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        ClearDropHighlight();
        bool outside = TakesOutside && VirtualDrop.Has(e.Data);
        var paths = outside ? null : VirtualDrop.Files(e.Data);
        if (!outside && paths == null) return;
        string target = DropTarget(e, out var folder);
        if (target.Length == 0) return;
        e.Effects = paths == null ? DragDropEffects.Copy & e.AllowedEffects : EffectOf(paths, target, e);
        if (e.Effects != DragDropEffects.None && folder?.Visual is FileVisual v) { _dropVisual = v; v.SetDropHighlight(true); }
    }

    public static DragDropEffects ChooseEffect(string[] paths, string target, DragDropKeyStates keys, DragDropEffects allowed)
    {
        if (paths.Length == 0) return DragDropEffects.None;
        // never into itself or one of its subfolders
        foreach (var p in paths)
            if (Directory.Exists(p) && (string.Equals(Path2.Trim(p), Path2.Trim(target), StringComparison.OrdinalIgnoreCase) || PathUtil.IsSubPath(p, target)))
                return DragDropEffects.None;
        bool sameDir = paths.All(p => string.Equals(Path2.Trim(System.IO.Path.GetDirectoryName(p) ?? ""), Path2.Trim(target), StringComparison.OrdinalIgnoreCase));
        DragDropEffects effect;
        if (keys.HasFlag(DragDropKeyStates.ControlKey)) effect = DragDropEffects.Copy;
        else if (keys.HasFlag(DragDropKeyStates.ShiftKey)) effect = DragDropEffects.Move;
        else effect = PathUtil.SameVolume(paths[0], target) ? DragDropEffects.Move : DragDropEffects.Copy;
        if (sameDir && effect == DragDropEffects.Move) return DragDropEffects.None;
        return effect & allowed;
    }

    private static class Path2
    {
        public static string Trim(string p) => System.IO.Path.TrimEndingDirectorySeparator(p);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        ClearDropHighlight();
        bool outside = TakesOutside && VirtualDrop.Has(e.Data);
        string target = DropTarget(e, out _);
        if (target.Length == 0) return;
        if (outside)
        {
            e.Effects = DragDropEffects.Copy & e.AllowedEffects;
            if (e.Effects != DragDropEffects.None) Take();
            return;
            async void Take() { if (await Receive(e.Data) is { Length: > 0 } got) DropRequested?.Invoke(got, target, DragDropEffects.Copy); }
        }
        if (VirtualDrop.Files(e.Data) is not { } paths) return;
        var fx = EffectOf(paths, target, e);
        if (fx == DragDropEffects.None) return;
        e.Effects = fx;
        DropRequested?.Invoke(paths, target, fx);
    }

    // =====================================================================================================
    //  List-specific keyboard (List / Icons views)
    // =====================================================================================================

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;
        bool moves = e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End or Key.Left or Key.Right;
        if (_view == "details")
        {
            if (!moves || !_lost || _current == null || !_items.Contains(_current)) return;
            if (!FocusCurrent()) { ScrollTo(_current); FocusCurrent(); }
            return;                     // WPF goes on from there
        }
        if (!moves) return;
        var panel = FindPanel();
        if (panel == null || _items.Count == 0) return;
        int per = panel.ItemsPerLine;
        int cur = _current != null ? _items.IndexOf(_current) : -1;
        if (cur < 0) cur = _list.SelectedItem is FileItem f ? _items.IndexOf(f) : -1;
        int next = cur;
        bool col = _view == "list";
        switch (e.Key)
        {
            case Key.Left: next = cur < 0 ? 0 : cur - (col ? per : 1); break;
            case Key.Right: next = cur < 0 ? 0 : cur + (col ? per : 1); break;
            case Key.Up: next = cur < 0 ? 0 : cur - (col ? 1 : per); break;
            case Key.Down: next = cur < 0 ? 0 : cur + (col ? 1 : per); break;
            case Key.Home: next = 0; break;
            case Key.End: next = _items.Count - 1; break;
            case Key.PageUp: next = Math.Max(0, cur - per * 3); break;
            case Key.PageDown: next = Math.Min(_items.Count - 1, cur + per * 3); break;
            default: return;
        }
        next = Math.Max(0, Math.Min(_items.Count - 1, next));
        e.Handled = true;
        if (next == cur) return;
        var target = _items[next];
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && cur >= 0)
        {
            int from = _anchor != null ? _items.IndexOf(_anchor) : -1;      // the range starts where Shift was pressed, not at the last item
            if (from < 0) { from = cur; _anchor = _items[cur]; }
            int a = Math.Min(from, next), b = Math.Max(from, next);
            _list.Select(_items.Skip(a).Take(b - a + 1).ToList());
        }
        else
        {
            _list.UnselectAll();
            _list.SelectedItem = target;
            _anchor = target;
        }
        _current = target;
        ScrollTo(target);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (ReferenceEquals(_current, target)) FocusCurrent();      // keeps the start of the range, even if Shift was released meanwhile
        });
    }

    private VirtualWrapPanel? FindPanel() => FindChild<VirtualWrapPanel>(_list);

    private static T? FindChild<T>(DependencyObject root) where T : DependencyObject
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) return t;
            var r = FindChild<T>(c);
            if (r != null) return r;
        }
        return null;
    }

    // =====================================================================================================
    //  Renaming and adding items
    // =====================================================================================================

    public void BeginRename(FileItem item)
    {
        if (item.IsDrive) return;
        ScrollTo(item);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (item.Visual is FileVisual v && ReferenceEquals(v.DataContext, item))
                v.BeginRename(newName => RenameRequested?.Invoke(item, newName), () => FocusList());
        });
    }

    /// <summary>Applies a successful rename: the sort is preserved by repositioning the item.</summary>
    public void ApplyRename(FileItem item, string newName)
    {
        _byName.Remove(item.Name);
        _all.Remove(item);
        bool shown = _items.Remove(item);
        if (_byName.TryGetValue(newName, out var replaced) && !ReferenceEquals(replaced, item)) RemoveItem(replaced);      // the file it takes the place of
        item.Rename(newName);
        _byName[newName] = item;
        item.Icon = null;
        var cmp = Sorting.Comparer(OrderOf(_path, SortColumn), SortDescending, Group);
        _all.Insert(Sorting.InsertIndex(_all, item, cmp), item);
        if (shown || Passes(item))
            _items.Insert(Sorting.InsertIndex(_items, item, cmp), item);
        _list.SelectedItem = item;
        ScrollTo(item);
        MoveTo(item);
        StateChanged?.Invoke();
    }

    /// <summary>Adds an item created by the application (new folder…) and selects it.</summary>
    public FileItem? AddCreated(string name, bool isDir)
    {
        string full = System.IO.Path.Combine(_path, name);
        FileSystemInfo info = isDir ? new DirectoryInfo(full) : new FileInfo(full);
        if (!info.Exists) return null;
        var it = MakeItem(info);
        InsertItem(it);
        _message.Visibility = Visibility.Collapsed;
        _list.UnselectAll();
        _list.SelectedItem = it;
        ScrollTo(it);
        MoveTo(it);
        return it;
    }

    private FileItem MakeItem(FileSystemInfo info)
    {
        var it = new FileItem(_path, info.Name, info is DirectoryInfo)
        {
            Attributes = info.Attributes,
            Modified = info.LastWriteTime,
            Created = info.CreationTime,
            Size = info is FileInfo fi ? fi.Length : -1,
        };
        return it;
    }

    private void InsertItem(FileItem it)
    {
        var cmp = Sorting.Comparer(OrderOf(_path, SortColumn), SortDescending, Group);
        _byName[it.Name] = it;
        _all.Insert(Sorting.InsertIndex(_all, it, cmp), it);
        if (Passes(it))
            _items.Insert(Sorting.InsertIndex(_items, it, cmp), it);
    }

    private void RemoveItem(FileItem it)
    {
        _byName.Remove(it.Name);
        _all.Remove(it);
        _items.Remove(it);
    }

    // =====================================================================================================
    //  Folder tracking (FileSystemWatcher): incremental updates
    // =====================================================================================================

    private void StopWatching()
    {
        if (_watcher != null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
        lock (_pendingLock) _pending.Clear();
    }

    private void Watch(string path, FileSystemWatcher? w)
    {
        if (w == null || path != _path || _watcher != null) { w?.Dispose(); return; }
        _watcher = w;
    }

    private FileSystemWatcher? MakeWatcher(string path)
    {
        if (FolderReader.IsVirtual(path) || !Directory.Exists(path)) return null;
        try
        {
            var w = new FileSystemWatcher(path)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Attributes,
                InternalBufferSize = 64 * 1024,
                IncludeSubdirectories = false,
            };
            w.Created += (_, e) => Enqueue(e.Name);
            w.Deleted += (_, e) => Enqueue(e.Name);
            w.Changed += (_, e) => Enqueue(e.Name);
            w.Renamed += (_, e) =>
            {
                Enqueue(e.OldName);
                if (e.Name != null) lock (_pendingLock) _pending.Remove(e.Name);           // "a.txt" became "A.txt": the new spelling counts
                Enqueue(e.Name);
            };
            w.Error += (_, _) => Dispatcher.BeginInvoke(() => { if (_loaded && ReferenceEquals(w, _watcher)) Refresh(); });
            w.EnableRaisingEvents = true;
            return w;
        }
        catch { return null; /* network folder or insufficient rights: no tracking, manual refresh still works */ }
    }

    private void Enqueue(string? name)
    {
        if (string.IsNullOrEmpty(name)) return;
        lock (_pendingLock) _pending.Add(name);
        Dispatcher.BeginInvoke(() => { if (!_watchTimer.IsEnabled) _watchTimer.Start(); });
    }

    /// <summary>
    /// Windows says nothing when the open folder itself is renamed or its drive goes away, nor when it comes back: looked at when the window
    /// comes to the front. Never for a place of the network, which may take a minute to answer.
    /// </summary>
    public async void CheckStillThere()
    {
        string path = _path;
        if (!_loaded || path.Length == 0 || FolderReader.IsVirtual(path) || Reach.IsRemote(path)) return;
        bool there = await System.Threading.Tasks.Task.Run(() => Directory.Exists(path));
        if (_loaded && path == _path && there == _gone && !Renaming) Refresh();
    }

    /// <summary>A name is being typed in the list.</summary>
    private bool Renaming => Keyboard.FocusedElement is TextBox { IsVisible: true } box && _list.IsAncestorOf(box);

    private void ApplyPendingChanges()
    {
        string[] names;
        lock (_pendingLock) { names = _pending.ToArray(); _pending.Clear(); }
        if (!_loaded || names.Length == 0) return;
        if (names.Length > 300)
        {
            if (!Renaming) { Refresh(); return; }
            // reading the folder again would close the name being typed, and give the file half a name: once it is done
            lock (_pendingLock) foreach (var n in names) _pending.Add(n);
            _watchTimer.Start();
            return;
        }
        bool showHidden = AppSettings.Current.ShowHidden;
        int place = _current == null ? -1 : _items.IndexOf(_current);
        foreach (var name in names)
        {
            if (name.Contains('\\') || name.Contains('/')) continue;
            string full = System.IO.Path.Combine(_path, name);
            FileSystemInfo? info = null;
            try
            {
                var di = new DirectoryInfo(full);
                if (di.Exists) info = di;
                else { var fi = new FileInfo(full); if (fi.Exists) info = fi; }
            }
            catch { }
            _byName.TryGetValue(name, out var existing);
            if (existing != null && existing.Name != name && info != null) { RemoveItem(existing); existing.Rename(name); InsertItem(existing); }
            if (info == null)
            {
                if (existing != null) RemoveItem(existing);
                continue;
            }
            if (!showHidden && (info.Attributes & FileAttributes.Hidden) != 0)
            {
                if (existing != null) RemoveItem(existing);
                continue;
            }
            bool isDir = info is DirectoryInfo;
            if (existing != null && existing.IsDir == isDir)
            {
                // Downloads: a file downloaded again over the old one has just arrived, it goes back to the top
                // Sorted by date or size: a file that has changed goes to its new place too. A selected one does not move under the mouse.
                long size = info is FileInfo f ? f.Length : -1;
                bool changed = existing.Modified != info.LastWriteTime || existing.Size != size;
                bool again = changed && (SortColumn is "date" or "size" or "created") && !_list.SelectedItems.Contains(existing);
                existing.Attributes = info.Attributes;
                existing.Modified = info.LastWriteTime;
                existing.Created = info.CreationTime;
                existing.Size = size;
                if (changed && !isDir)
                {
                    existing.Dimensions = null;
                    if (existing.Visual is FileVisual v && ReferenceEquals(v.DataContext, existing)) v.ReloadPicture(); else existing.Thumb = null;
                }
                existing.Touch();
                if (again)
                {
                    var order = Sorting.Comparer(OrderOf(_path, SortColumn), SortDescending, Group);
                    int at = _all.IndexOf(existing);
                    if ((at > 0 && order(_all[at - 1], existing) > 0) || (at < _all.Count - 1 && order(existing, _all[at + 1]) > 0)) { RemoveItem(existing); InsertItem(existing); }
                }
            }
            else
            {
                if (existing != null) RemoveItem(existing);
                InsertItem(MakeItem(info));
            }
        }
        // the row of the keyboard is gone (deleted, renamed elsewhere): the next one takes its place
        if (place >= 0 && _items.Count > 0 && !_items.Contains(_current!)) MoveTo(_items[Math.Min(place, _items.Count - 1)]);
        UpdateMessage();
        StateChanged?.Invoke();
        ScanCloud(true);
    }

    public void Detach()
    {
        _cts?.Cancel();
        _cloudCts?.Cancel(); _cloudTimer.Stop();
        // these two last as long as Wander: each Open or Save window stayed in memory with its whole list (1.1 MB each)
        IconCache.ExtWarmed -= OnExtWarmed;
        AppSettings.Changed -= OnSettingsChanged;
        _driveTimer.Stop(); _loadingTimer.Stop(); _watchTimer.Stop();
        if (_watcher != null) { _watcher.EnableRaisingEvents = false; _watcher.Dispose(); _watcher = null; }
    }
}
