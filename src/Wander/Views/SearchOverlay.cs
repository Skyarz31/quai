using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// Search in subfolders (Ctrl+E). The name index is built in the background while typing;
/// results update live. "This drive" searches the whole disk.
/// </summary>
public sealed class SearchOverlay : Grid
{
    private readonly TextBox _box = new() { Height = 44, FontSize = 16, Padding = new Thickness(14, 0, 14, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ListBox _list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, MaxHeight = 420 };
    private readonly ProgressBar _busy = new() { Style = (Style)Application.Current.Resources["Gauge"], IsIndeterminate = true, Height = 3, Margin = new Thickness(14, 0, 14, 6), Visibility = Visibility.Collapsed };
    private readonly EmptyState _none = new();
    private readonly TextBlock _status = new() { FontSize = 12, Margin = new Thickness(16, 2, 16, 10) };
    private readonly Button _scope = new() { MinWidth = 120, Margin = new Thickness(0, 0, 8, 0), Height = 32 };
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private readonly DispatcherTimer _release = new() { Interval = TimeSpan.FromMinutes(2) };
    private readonly Func<string> _currentFolder;
    private readonly Action<SearchHit, bool> _open;
    private readonly Action _closed;
    private readonly Border _card;
    private readonly WrapPanel _saved = new() { Margin = new Thickness(12, 0, 12, 4), Visibility = Visibility.Collapsed };
    private readonly Button _keep = new() { Content = "\uE734", Width = 32, Height = 32, Margin = new Thickness(4, 0, 0, 0) };
    private SearchIndex? _index;
    private CancellationTokenSource? _buildCts, _searchCts;
    private bool _wholeDrive;
    /// <summary>Opened from This PC or another place that is not a folder: every drive is searched. The choice made with the button is for the next folder.</summary>
    private bool _everywhere;
    /// <summary>The drives of the PC itself; those of the network and the discs are left out.</summary>
    internal static Func<string[]> Drives = () => DriveInfo.GetDrives().Where(d => { try { return d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady; } catch { return false; } }).Select(d => d.Name).ToArray();
    private string _folder = "", _indexed = "";

    public SearchOverlay(Func<string> currentFolder, Action<SearchHit, bool> open, Action closed)
    {
        _currentFolder = currentFolder; _open = open; _closed = closed;
        SetResourceReference(BackgroundProperty, "TSmokeBrush");
        MouseDown += (_, e) => { if (e.OriginalSource == this) Close(); };

        var card = _card = new Border { Style = (Style)Application.Current.Resources["Card"], Width = 700, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 70, 0, 0), Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["SoftShadow"] };
        var stack = new StackPanel();
        var top = new Grid { Margin = new Thickness(8) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        System.Windows.Automation.AutomationProperties.SetName(_box, Tr("Search in subfolders"));
        top.Children.Add(_box);
        _scope.Style = (Style)Application.Current.Resources["WanderButton"];
        _scope.Margin = new Thickness(8, 0, 4, 0);
        Grid.SetColumn(_scope, 1);
        top.Children.Add(_scope);
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _keep.Style = (Style)Application.Current.Resources["IconButton"];
        _keep.ToolTip = Tr("Save this search");
        System.Windows.Automation.AutomationProperties.SetName(_keep, Tr("Save this search"));
        _keep.Click += (_, _) => { ToggleSaved(); _box.Focus(); };
        Grid.SetColumn(_keep, 2);
        top.Children.Add(_keep);
        stack.Children.Add(top);
        stack.Children.Add(new QuickFilters(_box) { Margin = new Thickness(12, 0, 12, 8) });
        stack.Children.Add(_saved);
        stack.Children.Add(_busy);
        _list.Style = (Style)Application.Current.Resources["WanderList"];
        _list.ItemContainerStyle = (Style)Application.Current.Resources["WanderRow"];
        _list.Margin = new Thickness(6, 0, 6, 0);
        _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        _list.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(HitRow)) };
        stack.Children.Add(_list);
        _none.Margin = new Thickness(20, 26, 20, 26);
        stack.Children.Add(_none);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        stack.Children.Add(_status);
        card.Child = stack;
        Children.Add(card);

        _scope.Click += (_, _) => { _wholeDrive = !_wholeDrive; StartIndex(); };
        // Once the list of names is ready an answer takes a few milliseconds: no reason to wait for the typing to stop. Looking inside files still does.
        _box.TextChanged += (_, _) => { _debounce.Stop(); if (_index is { Complete: true } && SearchQuery.Parse(_box.Text.Trim()).Content == null) Run(); else _debounce.Start(); };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Run(); };
        _box.TextChanged += (_, _) => ShowSaved();
        _box.PreviewKeyDown += OnKey;
        _list.PreviewMouseDoubleClick += (_, e) => { if (ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) is ListBoxItem) Accept(false); };
        _release.Tick += (_, _) => { _release.Stop(); Release(); };
    }

    public void Open(string initial = "")
    {
        _release.Stop();
        _folder = _currentFolder();
        if (ZipFolder.Split(_folder, out var zip, out _)) _folder = Path.GetDirectoryName(zip) ?? _folder;       // from inside an archive: around it
        Visibility = Visibility.Visible;
        _everywhere = FolderReader.IsVirtual(_folder) || !Directory.Exists(_folder);
        _box.Text = initial;
        ShowSaved();
        StartIndex();
        _box.Focus(); Keyboard.Focus(_box);
        _box.SelectAll();
        Motion.Enter(this, ms: 120);
        Motion.Enter(_card, dy: -12);
    }

    public void Close()
    {
        if (Visibility != Visibility.Visible) return;
        Visibility = Visibility.Collapsed;
        _searchCts?.Cancel();
        _release.Start();     // the index stays for 2 minutes (reopening the search is then instant), then the memory is given back
        _closed();
    }

    /// <summary>Where the present search looks: kept with it, so that it finds the same things from anywhere. Empty: the whole PC.</summary>
    private string Where => _everywhere ? "" : RootForScope();

    private void ToggleSaved()
    {
        string text = _box.Text.Trim();
        var all = AppSettings.Current.SavedSearches;
        if (all.RemoveAll(s => Same(s, text)) == 0)
        {
            if (text.Length == 0) { Toast.Show(Tr("Type a search first.")); return; }
            all.Insert(0, new SavedSearch { Text = text, Folder = Where });
        }
        AppSettings.Notify(raise: false);
        ShowSaved();
    }

    private bool Same(SavedSearch s, string text) => s.Text.Equals(text, StringComparison.OrdinalIgnoreCase) && s.Folder.Equals(Where, StringComparison.OrdinalIgnoreCase);

    /// <summary>The star tells whether this search is saved; the saved ones are offered while the box is empty.</summary>
    private void ShowSaved()
    {
        string text = _box.Text.Trim();
        var all = AppSettings.Current.SavedSearches;
        _keep.Content = all.Any(s => Same(s, text)) ? "\uE735" : "\uE734";
        _saved.Children.Clear();
        _saved.Visibility = text.Length == 0 && all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_saved.Visibility != Visibility.Visible) return;
        foreach (var s in all.Take(20))
        {
            var one = s;
            var b = new Button { Style = (Style)Application.Current.Resources["WanderButton"], Height = 28, MinWidth = 0, FontSize = 12, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 6) };
            b.Content = new TextBlock { Text = "★ " + s.Text + "  ·  " + (s.Folder.Length > 0 ? PathUtil.DisplayTitle(s.Folder) : Tr("This PC")), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 280 };
            b.ToolTip = s.Text + "\n" + (s.Folder.Length > 0 ? s.Folder : Tr("This PC")) + "\n" + Tr("Right-click to remove it");
            b.Click += (_, _) => Launch(one);
            b.MouseRightButtonUp += (_, e) => { e.Handled = true; all.Remove(one); AppSettings.Notify(raise: false); ShowSaved(); };
            _saved.Children.Add(b);
        }
    }

    private void Launch(SavedSearch s)
    {
        if (s.Folder.Length > 0 && !Reach.MayExist(s.Folder)) { Toast.Show(Tr("Folder not found: {0}", s.Folder), true); return; }
        _everywhere = s.Folder.Length == 0; _wholeDrive = false;
        if (!_everywhere) _folder = s.Folder;
        _box.Text = s.Text;
        _box.CaretIndex = _box.Text.Length;
        StartIndex();
        _box.Focus();
    }

    private void Release()
    {
        _buildCts?.Cancel(); _searchCts?.Cancel();
        _index = null;
        GC.Collect(2, GCCollectionMode.Forced, true, true);
    }

    private string RootForScope()
    {
        if (_wholeDrive || FolderReader.IsVirtual(_folder))
        {
            string r = Path.GetPathRoot(_folder.Length > 0 && !FolderReader.IsVirtual(_folder) ? _folder : Known.Home) ?? "C:\\";
            return r;
        }
        return _folder;
    }

    private void StartIndex()
    {
        string[] roots = _everywhere ? Drives() : Array.Empty<string>();
        string root = roots.Length > 0 ? string.Join(" ", roots) : RootForScope();
        _scope.Content = _everywhere ? Tr("This PC") : _wholeDrive ? Tr("This drive") : Tr("This folder");
        _scope.IsEnabled = !_everywhere;
        _scope.ToolTip = _wholeDrive ? Tr("Click to search the current folder only") : Tr("Click to search the whole drive");
        if (_index != null && string.Equals(_indexed, root, StringComparison.OrdinalIgnoreCase) && (_index.Complete || _buildCts is { IsCancellationRequested: false }))
        {
            Run();
            if (_index.Complete && DateTime.UtcNow - _index.Built > TimeSpan.FromSeconds(3)) Refresh(Make());
            return;
        }
        SearchIndex Make() => roots.Length > 0 ? new SearchIndex(roots[0], roots.Skip(1).ToArray()) : new SearchIndex(root);
        _buildCts?.Cancel();
        var cts = _buildCts = new CancellationTokenSource();
        var idx = _index = Make();
        _indexed = root;
        _status.Text = Tr("Indexing {0}…", root);
        _busy.Visibility = Visibility.Visible;
        var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        poll.Tick += (_, _) =>
        {
            if (cts.IsCancellationRequested || idx != _index) { poll.Stop(); return; }
            if (idx.Complete) { poll.Stop(); _busy.Visibility = Visibility.Collapsed; Run(); return; }
            Run(live: true);
        };
        poll.Start();
        _ = idx.BuildAsync(cts.Token).ContinueWith(t => { /* canceled or failed: the polling stops by itself */ }, TaskScheduler.Default);
    }

    /// <summary>The list from last time answers at once; a new one is read behind it, so files created or deleted since are right a moment later.</summary>
    private async void Refresh(SearchIndex fresh)
    {
        _buildCts?.Cancel();
        var cts = _buildCts = new CancellationTokenSource();
        try { await fresh.BuildAsync(cts.Token); } catch { return; }
        if (cts.IsCancellationRequested || _index == null) return;
        _index = fresh;
        if (Visibility == Visibility.Visible && SearchQuery.Parse(_box.Text.Trim()).Content == null) Run(live: true);
    }

    private async void Run(bool live = false)
    {
        var idx = _index;
        string text = _box.Text.Trim();
        if (idx == null) return;
        _searchCts?.Cancel();      // first: the answer to the previous words must not come back after they are erased
        _none.Visibility = Visibility.Collapsed;
        var query = SearchQuery.Parse(text);
        bool tooShort = query.Content == null && !query.HasFilters && text.Replace(" ", "").Length < 2;
        if (query.IsEmpty || tooShort)
        {
            _list.ItemsSource = null;
            string state0 = idx.Complete ? Plural(idx.Count, "{0} item indexed", "{0:N0} items indexed") : Tr("Indexing… {0:N0} items", idx.Count);
            _status.Text = state0 + " · " + Tr("Filters: type:image  ext:pdf  size:>10mb  date:week  content:word");
            return;
        }
        var cts = _searchCts = new CancellationTokenSource();
        string state = idx.Complete ? Plural(idx.Count, "{0} item indexed", "{0:N0} items indexed") : Tr("Indexing… {0:N0} items", idx.Count);
        try
        {
            if (query.Content != null)
            {
                _list.ItemsSource = null;
                _status.Text = Tr("Searching inside files…");
                var found = new System.Collections.Concurrent.ConcurrentQueue<SearchHit>();
                var all = new List<SearchHit>();
                var work = Task.Run(() => idx.SearchContent(query, 300, cts.Token, found.Enqueue), cts.Token);
                while (!work.IsCompleted)
                {
                    await Task.WhenAny(work, Task.Delay(150));
                    if (cts.IsCancellationRequested) return;
                    while (found.TryDequeue(out var h)) all.Add(h);
                    _list.ItemsSource = all.ToList();
                    if (_list.SelectedIndex < 0 && all.Count > 0) _list.SelectedIndex = 0;
                    _status.Text = Tr("Searching inside files… {0} found", all.Count);
                }
                await work;
                while (found.TryDequeue(out var h)) all.Add(h);
                _list.ItemsSource = all.ToList();
                if (_list.SelectedIndex < 0 && all.Count > 0) _list.SelectedIndex = 0;
                _status.Text = Format.Count(all.Count, "result", "results") + " · " + Tr("text files up to 5 MB") + " · " + state;
                return;
            }
            var hits = await Task.Run(() => idx.Search(query, 300, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            int sel = _list.SelectedIndex;
            _list.ItemsSource = hits;
            if (hits.Count > 0) _list.SelectedIndex = live && sel >= 0 && sel < hits.Count ? sel : 0;
            void Status(int n)
            {
                if (n == 0 && idx.Complete) _none.Show("\uE721", Tr("Nothing found for “{0}”", text), _wholeDrive ? Tr("Try fewer letters, or another word.") : Tr("Try fewer letters, or search the whole drive with the button above."));
                else _none.Visibility = Visibility.Collapsed;
                StatusLine(n);
            }
            void StatusLine(int n) => _status.Text = $"{Format.Count(n, "result", "results")}{(hits.Count == 300 ? " " + Tr("(first 300)") : "")} · {state} · " + Tr("Enter: show · Ctrl+Enter: open");
            Status(hits.Count);

            // The list of names can be older than the disk: what has been deleted or renamed since is taken out.
            var there = await Task.Run(() => hits.FindAll(h => Path.Exists(PathUtil.ToLong(Path.Combine(h.Dir, h.Name)))), cts.Token);
            if (cts.IsCancellationRequested || there.Count == hits.Count) return;
            var current = _list.SelectedItem;
            _list.ItemsSource = there;
            Status(there.Count);
            _list.SelectedIndex = current is SearchHit kept && there.IndexOf(kept) is var k and >= 0 ? k : there.Count > 0 ? 0 : -1;
        }
        catch (OperationCanceledException) { }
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
            case Key.Enter: Accept(Keyboard.Modifiers.HasFlag(ModifierKeys.Control)); e.Handled = true; break;
        }
    }

    private void Move(int d)
    {
        int n = _list.Items.Count; if (n == 0) return;
        _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + d, 0, n - 1);
        _list.ScrollIntoView(_list.SelectedItem);
    }

    private void Accept(bool openIt)
    {
        if (_list.SelectedItem is not SearchHit h) return;
        Close();
        Dispatcher.BeginInvoke(() => _open(h, openIt), DispatcherPriority.Input);
    }

    private sealed class HitRow : Grid
    {
        private readonly Image _icon = new() { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 10, 0) };
        private readonly TextBlock _name = new() { FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _dir = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        public HitRow()
        {
            Height = 48;
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _dir.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            sp.Children.Add(_name); sp.Children.Add(_dir);
            SetColumn(sp, 1);
            Children.Add(_icon); Children.Add(sp);
            DataContextChanged += (_, e) =>
            {
                if (e.NewValue is not SearchHit h) return;
                _name.Text = h.Name; _dir.Text = h.Snippet ?? h.Dir; _dir.ToolTip = h.Dir;
                var it = new FileItem(h.Dir, h.Name, h.IsDir);
                _icon.Source = IconCache.GetFast(it);
            };
        }
    }
}
