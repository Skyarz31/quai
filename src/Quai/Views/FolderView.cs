using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

/// <summary>
/// Le contenu d'un dossier : en-tête de colonnes, liste virtualisée (Détails / Liste / Icônes), sélection au rectangle,
/// glisser-déposer, renommage en place et suivi des changements du dossier. Tout le disque est lu hors du thread d'interface.
/// </summary>
public sealed class FolderView : Grid
{
    private readonly ListBox _list = new();
    private readonly FileHeader _header = new();
    private readonly BulkCollection _items = new();
    private readonly List<FileItem> _all = new();
    private readonly Dictionary<string, FileItem> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextBlock _message = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Border _band = new() { BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed };

    private CancellationTokenSource? _cts;
    private FileSystemWatcher? _watcher;
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _pendingLock = new();
    private readonly DispatcherTimer _watchTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly DispatcherTimer _loadingTimer = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private string _path = "";
    private string? _selectName;
    private HashSet<string>? _keepSelection;
    private string _filter = "";
    private bool _loaded;
    private string _view = "";

    public string Path => _path;
    public string Filter => _filter;
    public bool IsThisPc => _path == FolderReader.ThisPc;
    public int TotalCount => _all.Count;
    public int ShownCount => _items.Count;
    public bool ListLoaded => _loaded;
    public string? LastError { get; private set; }

    /// <summary>Mesures de la dernière ouverture (voir docs/PERF.md).</summary>
    public double LastFirstPaintMs { get; private set; }
    public double LastCompleteMs { get; private set; }
    private Stopwatch _loadClock = new();

    public event Action<string>? NavigateRequested;
    public event Action<string>? OpenInNewTabRequested;
    public event Action? StateChanged;
    public event Action<FileItem?, Point>? ContextMenuRequested;
    public event Action<string[], string, DragDropEffects>? DropRequested;
    public event Action<string>? SortChanged;
    public event Action<FileItem, string>? RenameRequested;
    public event Action? LoadCompleted;

    public FolderView()
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        SetRow(_header, 0);
        Children.Add(_header);
        _header.SortRequested += OnSortRequested;

        _list.Style = (Style)Application.Current.Resources["QuaiList"];
        _list.ItemsSource = _items;
        _list.AllowDrop = true;
        _list.SelectionMode = SelectionMode.Extended;
        _list.SetValue(TextSearch.TextPathProperty, "Name");
        _list.IsTextSearchEnabled = true; // taper les premières lettres d'un nom pour s'y rendre, comme dans l'Explorateur
        _list.SelectionChanged += (_, _) => StateChanged?.Invoke();
        _list.PreviewMouseLeftButtonDown += OnPreviewMouseDown;
        _list.PreviewMouseMove += OnPreviewMouseMove;
        _list.PreviewMouseLeftButtonUp += OnPreviewMouseUp;
        _list.PreviewMouseRightButtonDown += OnPreviewRightDown;
        _list.PreviewMouseRightButtonUp += OnRightUp;
        _list.MouseDoubleClick += OnDoubleClick;
        _list.PreviewKeyDown += OnListKeyDown;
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
        _message.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        _message.FontSize = 14;
        host.Children.Add(_message);
        SetRow(host, 1);
        Children.Add(host);

        _watchTimer.Tick += (_, _) => { _watchTimer.Stop(); ApplyPendingChanges(); };
        _loadingTimer.Tick += (_, _) => { _loadingTimer.Stop(); if (!_loaded) ShowMessage("Chargement…"); };
        _slowTimer.Tick += OnSlowClick;
        AppSettings.Changed += OnSettingsChanged;
        ApplyView(AppSettings.Current.View);
    }

    // =====================================================================================================
    //  Chargement
    // =====================================================================================================

    public void Load(string path, string? selectName = null, bool keepSelection = false)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        if (keepSelection && path == _path) _keepSelection = Selected.Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        else _keepSelection = null;
        bool sameFolder = path == _path;
        _path = path;
        _selectName = selectName;
        _loaded = false;
        LastError = null;
        ConfigureWatcher(path);
        _loadClock.Restart();
        LastFirstPaintMs = 0;
        _loadingTimer.Stop();
        _loadingTimer.Start();
        _header.Visibility = IsThisPc && false ? Visibility.Collapsed : _view == "details" ? Visibility.Visible : Visibility.Collapsed;

        var s = AppSettings.Current;
        _ = Task.Run(() =>
        {
            try
            {
                FolderReader.Read(path, s.ShowHidden, s.SortColumn, s.SortDescending, cts.Token, (items, final) =>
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

    public void Refresh() => Load(_path, null, keepSelection: true);

    private void OnBatch(IReadOnlyList<FileItem> items, bool final)
    {
        _loadingTimer.Stop();
        if (LastFirstPaintMs == 0) LastFirstPaintMs = _loadClock.Elapsed.TotalMilliseconds;
        if (!final)
        {
            _message.Visibility = Visibility.Collapsed;
            _items.ReplaceAll(items);
            StateChanged?.Invoke();
            return;
        }
        _all.Clear();
        _all.AddRange(items);
        RebuildIndex();
        ReplaceShown();
        _loaded = true;
        LastCompleteMs = _loadClock.Elapsed.TotalMilliseconds;
        RestoreSelection();
        UpdateMessage();
        StateChanged?.Invoke();
        LoadCompleted?.Invoke();
    }

    private void OnLoadError(Exception ex)
    {
        _loadingTimer.Stop();
        _all.Clear(); _byName.Clear(); _items.ReplaceAll(Array.Empty<FileItem>());
        _loaded = true;
        LastError = ex switch
        {
            UnauthorizedAccessException => "Accès refusé à ce dossier.",
            DirectoryNotFoundException => "Ce dossier est introuvable.",
            FileNotFoundException => "Ce dossier est introuvable.",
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
        if (_filter.Length == 0) _items.ReplaceAll(_all);
        else _items.ReplaceAll(_all.Where(i => i.Name.Contains(_filter, StringComparison.CurrentCultureIgnoreCase)));
    }

    private void UpdateMessage()
    {
        if (_items.Count > 0) { _message.Visibility = Visibility.Collapsed; return; }
        ShowMessage(_filter.Length > 0 ? "Aucun élément ne correspond au filtre." : "Ce dossier est vide.");
    }

    private void ShowMessage(string text)
    {
        _message.Text = text;
        _message.Visibility = Visibility.Visible;
    }

    private void RestoreSelection()
    {
        if (_selectName != null && _byName.TryGetValue(_selectName, out var one) && _items.Contains(one))
        {
            _list.SelectedItem = one;
            ScrollTo(one);
        }
        else if (_keepSelection != null && _keepSelection.Count > 0)
        {
            foreach (var it in _items) if (_keepSelection.Contains(it.Name)) _list.SelectedItems.Add(it);
        }
        _selectName = null; _keepSelection = null;
    }

    public void ScrollTo(FileItem item)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { try { _list.ScrollIntoView(item); } catch { } });
    }

    // =====================================================================================================
    //  Filtre, tri, vue
    // =====================================================================================================

    public void SetFilter(string text)
    {
        text = text.Trim();
        if (text == _filter) return;
        _filter = text;
        if (!_loaded) return;
        ReplaceShown();
        UpdateMessage();
        StateChanged?.Invoke();
    }

    private void OnSortRequested(string column)
    {
        var s = AppSettings.Current;
        if (s.SortColumn == column) s.SortDescending = !s.SortDescending;
        else { s.SortColumn = column; s.SortDescending = false; }
        AppSettings.Notify();
        SortChanged?.Invoke(column);
    }

    public void Resort()
    {
        if (!_loaded) return;
        var s = AppSettings.Current;
        var keep = Selected.Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Sorting.Sort(_all, s.SortColumn, s.SortDescending);
        ReplaceShown();
        foreach (var it in _items) if (keep.Contains(it.Name)) _list.SelectedItems.Add(it);
        _header.Update();
    }

    private void OnSettingsChanged()
    {
        if (AppSettings.Current.View != _view) ApplyView(AppSettings.Current.View);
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

    public void ApplyView(string view)
    {
        if (view == _view) return;
        _view = view;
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
                _list.ItemContainerStyle = (Style)Application.Current.Resources["QuaiTile"];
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
                _list.ItemContainerStyle = (Style)Application.Current.Resources["QuaiTile"];
                _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
                _list.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
                _list.Padding = new Thickness(8, 6, 8, 6);
                break;
            default:
                visual = typeof(FileRow);
                panel = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
                panel.SetValue(VirtualizingPanel.IsVirtualizingProperty, true);
                panel.SetValue(VirtualizingPanel.VirtualizationModeProperty, VirtualizationMode.Recycling);
                _list.ItemContainerStyle = (Style)Application.Current.Resources["QuaiRow"];
                _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
                _list.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
                _list.Padding = new Thickness(0);
                break;
        }
        template.VisualTree = new FrameworkElementFactory(visual);
        _list.ItemTemplate = template;
        _list.ItemsPanel = new ItemsPanelTemplate(panel);
        _header.Update();
    }

    // =====================================================================================================
    //  Sélection
    // =====================================================================================================

    public List<FileItem> Selected => _list.SelectedItems.Cast<FileItem>().ToList();
    public int SelectedCount => _list.SelectedItems.Count;
    public IEnumerable<FileItem> AllShown => _items;

    public void SelectAll() => _list.SelectAll();
    public void SelectNone() => _list.UnselectAll();

    public void InvertSelection()
    {
        var sel = new HashSet<FileItem>(Selected);
        _list.UnselectAll();
        foreach (var i in _items) if (!sel.Contains(i)) _list.SelectedItems.Add(i);
    }

    public void SelectByName(string name)
    {
        if (_byName.TryGetValue(name, out var it) && _items.Contains(it))
        {
            _list.SelectedItem = it;
            ScrollTo(it);
        }
    }

    public void FocusList()
    {
        if (_list.SelectedItem != null && _list.ItemContainerGenerator.ContainerFromItem(_list.SelectedItem) is ListBoxItem c) c.Focus();
        else _list.Focus();
    }

    // =====================================================================================================
    //  Souris : ouvrir, menu contextuel, clic lent = renommer, rectangle de sélection
    // =====================================================================================================

    private FileItem? ItemAt(DependencyObject? source)
    {
        if (source == null) return null;
        var c = ItemsControl.ContainerFromElement(_list, source) as ListBoxItem;
        return c?.DataContext as FileItem ?? c?.Content as FileItem;
    }

    public void OpenItem(FileItem it)
    {
        if (it.IsDir) NavigateRequested?.Invoke(it.FullPath);
        else
        {
            string? err = FileLauncher.Open(it.FullPath);
            if (err != null) Toast.Show("Impossible d'ouvrir ce fichier : " + err, true);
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
        var it = ItemAt(e.OriginalSource as DependencyObject);
        if (it != null && e.ChangedButton == MouseButton.Left) OpenItem(it);
    }

    private void OnPreviewRightDown(object sender, MouseButtonEventArgs e)
    {
        var it = ItemAt(e.OriginalSource as DependencyObject);
        if (it == null) { _list.UnselectAll(); return; }
        if (!_list.SelectedItems.Contains(it))
        {
            _list.UnselectAll();
            _list.SelectedItem = it;
        }
        e.Handled = true; // garde la sélection multiple
    }

    private void OnRightUp(object sender, MouseButtonEventArgs e)
    {
        var it = ItemAt(e.OriginalSource as DependencyObject);
        ContextMenuRequested?.Invoke(it, PointToScreen(e.GetPosition(this)));
        e.Handled = true;
    }

    // --- clic lent sur un nom déjà sélectionné : renommer ---
    private readonly DispatcherTimer _slowTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private FileItem? _slowCandidate;
    private Point _downPoint;
    private bool _dragArmed;
    private FileItem? _dragItem;

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _slowTimer.Stop();
        _downPoint = e.GetPosition(_list);
        var it = ItemAt(e.OriginalSource as DependencyObject);
        _dragArmed = false; _dragItem = null;
        if (it == null)
        {
            if (Keyboard.Modifiers == ModifierKeys.None) _list.UnselectAll();
            StartBand(e);
            return;
        }
        _dragItem = it;
        _dragArmed = true;
        bool onName = e.OriginalSource is TextBlock { Tag: "name" };
        _slowCandidate = onName && e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None
                         && _list.SelectedItems.Count == 1 && ReferenceEquals(_list.SelectedItem, it) && !it.IsDrive
            ? it : null;
        // Un élément déjà sélectionné qu'on commence à tirer ne doit pas perdre le reste de la sélection.
        if (_list.SelectedItems.Contains(it) && _list.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None)
            e.Handled = true;
    }

    private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_band.Visibility == Visibility.Visible || _bandActive) { EndBand(); return; }
        var it = ItemAt(e.OriginalSource as DependencyObject);
        if (it != null && _list.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None && _dragArmed && _list.SelectedItems.Contains(it))
        {
            // relâché sans avoir tiré : la sélection se réduit à l'élément cliqué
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

    // --- rectangle de sélection ---
    private bool _bandActive;
    private Point _bandStart;
    private HashSet<FileItem> _bandBase = new();

    private void StartBand(MouseButtonEventArgs e)
    {
        if (_items.Count == 0) return;
        _bandActive = true;
        _bandStart = e.GetPosition(_list);
        _bandBase = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? new HashSet<FileItem>(Selected) : new HashSet<FileItem>();
        _list.CaptureMouse();
    }

    private void EndBand()
    {
        _bandActive = false;
        _band.Visibility = Visibility.Collapsed;
        if (_list.IsMouseCaptured) _list.ReleaseMouseCapture();
    }

    private void UpdateBand(Point p)
    {
        double x = Math.Min(_bandStart.X, p.X), y = Math.Min(_bandStart.Y, p.Y);
        double w = Math.Abs(p.X - _bandStart.X), h = Math.Abs(p.Y - _bandStart.Y);
        if (w < 3 && h < 3 && _band.Visibility != Visibility.Visible) return;
        Canvas.SetLeft(_band, x); Canvas.SetTop(_band, y);
        _band.Width = w; _band.Height = h;
        _band.Visibility = Visibility.Visible;
        var rect = new Rect(x, y, w, h);
        var hit = new HashSet<FileItem>(_bandBase);
        foreach (var it in _items)
        {
            if (_list.ItemContainerGenerator.ContainerFromItem(it) is not ListBoxItem c) continue;
            Point origin;
            try { origin = c.TranslatePoint(new Point(0, 0), _list); } catch { continue; }
            if (new Rect(origin, new Size(c.ActualWidth, c.ActualHeight)).IntersectsWith(rect)) hit.Add(it);
        }
        var current = new HashSet<FileItem>(Selected);
        foreach (var it in current) if (!hit.Contains(it)) _list.SelectedItems.Remove(it);
        foreach (var it in hit) if (!current.Contains(it)) _list.SelectedItems.Add(it);
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_bandActive && e.LeftButton == MouseButtonState.Pressed) { UpdateBand(e.GetPosition(_list)); return; }
        if (_dragArmed && e.LeftButton == MouseButtonState.Pressed && _dragItem != null)
        {
            var p = e.GetPosition(_list);
            if (Math.Abs(p.X - _downPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(p.Y - _downPoint.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragArmed = false;
            _slowCandidate = null; _slowTimer.Stop();
            if (!_list.SelectedItems.Contains(_dragItem)) { _list.UnselectAll(); _list.SelectedItem = _dragItem; }
            var paths = Selected.Where(i => !i.IsDrive).Select(i => i.FullPath).ToArray();
            if (paths.Length == 0) return;
            var data = new DataObject(DataFormats.FileDrop, paths);
            DragDrop.DoDragDrop(_list, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            ClearDropHighlight();
        }
    }

    // =====================================================================================================
    //  Glisser-déposer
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
        return IsThisPc ? "" : _path;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        ClearDropHighlight();
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        string target = DropTarget(e, out var folder);
        if (target.Length == 0) return;
        var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
        e.Effects = ChooseEffect(paths, target, e.KeyStates, e.AllowedEffects);
        if (e.Effects != DragDropEffects.None && folder?.Visual is FileVisual v) { _dropVisual = v; v.SetDropHighlight(true); }
    }

    public static DragDropEffects ChooseEffect(string[] paths, string target, DragDropKeyStates keys, DragDropEffects allowed)
    {
        if (paths.Length == 0) return DragDropEffects.None;
        // jamais dans soi-même ni dans un de ses sous-dossiers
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
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        string target = DropTarget(e, out _);
        if (target.Length == 0) return;
        var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
        var fx = ChooseEffect(paths, target, e.KeyStates, e.AllowedEffects);
        if (fx == DragDropEffects.None) return;
        e.Effects = fx;
        DropRequested?.Invoke(paths, target, fx);
    }

    // =====================================================================================================
    //  Clavier propre à la liste (vues Liste / Icônes)
    // =====================================================================================================

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;
        if (_view == "details") return;
        var panel = FindPanel();
        if (panel == null || _items.Count == 0) return;
        int per = panel.ItemsPerLine;
        int cur = _list.SelectedItem is FileItem f ? _items.IndexOf(f) : -1;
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
            int a = Math.Min(cur, next), b = Math.Max(cur, next);
            _list.UnselectAll();
            for (int i = a; i <= b; i++) _list.SelectedItems.Add(_items[i]);
        }
        else
        {
            _list.UnselectAll();
            _list.SelectedItem = target;
        }
        ScrollTo(target);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_list.ItemContainerGenerator.ContainerFromItem(target) is ListBoxItem c) c.Focus();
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
    //  Renommage et ajout d'éléments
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

    /// <summary>Applique un renommage réussi : le tri est conservé en repositionnant l'élément.</summary>
    public void ApplyRename(FileItem item, string newName)
    {
        _byName.Remove(item.Name);
        _all.Remove(item);
        bool shown = _items.Remove(item);
        item.Rename(newName);
        _byName[newName] = item;
        item.Icon = null;
        var cmp = Sorting.Comparer(AppSettings.Current.SortColumn, AppSettings.Current.SortDescending);
        _all.Insert(Sorting.InsertIndex(_all, item, cmp), item);
        if (shown || (_filter.Length > 0 && newName.Contains(_filter, StringComparison.CurrentCultureIgnoreCase)))
            _items.Insert(Sorting.InsertIndex(_items, item, cmp), item);
        _list.SelectedItem = item;
        ScrollTo(item);
        StateChanged?.Invoke();
    }

    /// <summary>Ajoute un élément créé par l'application (nouveau dossier…) et le sélectionne.</summary>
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
        return it;
    }

    private FileItem MakeItem(FileSystemInfo info)
    {
        var it = new FileItem(_path, info.Name, info is DirectoryInfo)
        {
            Attributes = info.Attributes,
            Modified = info.LastWriteTime,
            Size = info is FileInfo fi ? fi.Length : -1,
        };
        return it;
    }

    private void InsertItem(FileItem it)
    {
        var cmp = Sorting.Comparer(AppSettings.Current.SortColumn, AppSettings.Current.SortDescending);
        _byName[it.Name] = it;
        _all.Insert(Sorting.InsertIndex(_all, it, cmp), it);
        if (_filter.Length == 0 || it.Name.Contains(_filter, StringComparison.CurrentCultureIgnoreCase))
            _items.Insert(Sorting.InsertIndex(_items, it, cmp), it);
    }

    private void RemoveItem(FileItem it)
    {
        _byName.Remove(it.Name);
        _all.Remove(it);
        _items.Remove(it);
    }

    // =====================================================================================================
    //  Suivi du dossier (FileSystemWatcher) : mises à jour incrémentales
    // =====================================================================================================

    private void ConfigureWatcher(string path)
    {
        if (_watcher != null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
        lock (_pendingLock) _pending.Clear();
        if (path == FolderReader.ThisPc || !Directory.Exists(path)) return;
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
            w.Renamed += (_, e) => { Enqueue(e.OldName); Enqueue(e.Name); };
            w.Error += (_, _) => Dispatcher.BeginInvoke(() => { if (_loaded) Refresh(); });
            w.EnableRaisingEvents = true;
            _watcher = w;
        }
        catch { /* dossier réseau ou droits insuffisants : pas de suivi, l'actualisation manuelle reste possible */ }
    }

    private void Enqueue(string? name)
    {
        if (string.IsNullOrEmpty(name)) return;
        lock (_pendingLock) _pending.Add(name);
        Dispatcher.BeginInvoke(() => { if (!_watchTimer.IsEnabled) _watchTimer.Start(); });
    }

    private void ApplyPendingChanges()
    {
        string[] names;
        lock (_pendingLock) { names = _pending.ToArray(); _pending.Clear(); }
        if (!_loaded || names.Length == 0) return;
        if (names.Length > 300) { Refresh(); return; }
        bool showHidden = AppSettings.Current.ShowHidden;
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
                existing.Attributes = info.Attributes;
                existing.Modified = info.LastWriteTime;
                existing.Size = info is FileInfo f ? f.Length : -1;
                existing.Touch();
            }
            else
            {
                if (existing != null) RemoveItem(existing);
                InsertItem(MakeItem(info));
            }
        }
        UpdateMessage();
        StateChanged?.Invoke();
    }

    public void Detach()
    {
        _cts?.Cancel();
        if (_watcher != null) { _watcher.EnableRaisingEvents = false; _watcher.Dispose(); _watcher = null; }
    }
}
