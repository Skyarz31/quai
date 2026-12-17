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
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

/// <summary>
/// Recherche dans les sous-dossiers (Ctrl+E). L'index des noms est construit en arrière-plan pendant la saisie ;
/// les résultats se mettent à jour en direct. « Ce lecteur » cherche sur tout le disque.
/// </summary>
public sealed class SearchOverlay : Grid
{
    private readonly TextBox _box = new() { Height = 44, FontSize = 16, Padding = new Thickness(14, 0, 14, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ListBox _list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, MaxHeight = 420 };
    private readonly TextBlock _status = new() { FontSize = 12, Margin = new Thickness(16, 2, 16, 10) };
    private readonly Button _scope = new() { MinWidth = 120, Margin = new Thickness(0, 0, 8, 0), Height = 32 };
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private readonly DispatcherTimer _release = new() { Interval = TimeSpan.FromMinutes(2) };
    private readonly Func<string> _currentFolder;
    private readonly Action<SearchHit, bool> _open;
    private readonly Action _closed;
    private SearchIndex? _index;
    private CancellationTokenSource? _buildCts, _searchCts;
    private bool _wholeDrive;
    private string _folder = "";

    public SearchOverlay(Func<string> currentFolder, Action<SearchHit, bool> open, Action closed)
    {
        _currentFolder = currentFolder; _open = open; _closed = closed;
        Background = (Brush)Application.Current.Resources["TSmokeBrush"];
        MouseDown += (_, e) => { if (e.OriginalSource == this) Close(); };

        var card = new Border { Style = (Style)Application.Current.Resources["Card"], Width = 700, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 70, 0, 0), Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["SoftShadow"] };
        var stack = new StackPanel();
        var top = new Grid { Margin = new Thickness(8) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(_box);
        _scope.Style = (Style)Application.Current.Resources["QuaiButton"];
        _scope.Margin = new Thickness(8, 0, 4, 0);
        Grid.SetColumn(_scope, 1);
        top.Children.Add(_scope);
        stack.Children.Add(top);
        _list.Style = (Style)Application.Current.Resources["QuaiList"];
        _list.ItemContainerStyle = (Style)Application.Current.Resources["QuaiRow"];
        _list.Margin = new Thickness(6, 0, 6, 0);
        _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        _list.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(HitRow)) };
        stack.Children.Add(_list);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        stack.Children.Add(_status);
        card.Child = stack;
        Children.Add(card);

        _scope.Click += (_, _) => { _wholeDrive = !_wholeDrive; StartIndex(); };
        _box.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Run(); };
        _box.PreviewKeyDown += OnKey;
        _list.PreviewMouseDoubleClick += (_, e) => { if (ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) is ListBoxItem) Accept(false); };
        _release.Tick += (_, _) => { _release.Stop(); Release(); };
    }

    public void Open(string initial = "")
    {
        _release.Stop();
        _folder = _currentFolder();
        Visibility = Visibility.Visible;
        if (_folder == FolderReader.ThisPc || !Directory.Exists(_folder)) _wholeDrive = true;
        _box.Text = initial;
        StartIndex();
        _box.Focus(); Keyboard.Focus(_box);
        _box.SelectAll();
    }

    public void Close()
    {
        if (Visibility != Visibility.Visible) return;
        Visibility = Visibility.Collapsed;
        _searchCts?.Cancel();
        _release.Start();     // l'index reste 2 minutes (rouvrir la recherche est alors instantané), puis la mémoire est rendue
        _closed();
    }

    private void Release()
    {
        _buildCts?.Cancel(); _searchCts?.Cancel();
        _index = null;
        GC.Collect(2, GCCollectionMode.Forced, true, true);
    }

    private string RootForScope()
    {
        if (_wholeDrive || _folder == FolderReader.ThisPc)
        {
            string r = Path.GetPathRoot(_folder.Length > 0 && _folder != FolderReader.ThisPc ? _folder : Known.Home) ?? "C:\\";
            return r;
        }
        return _folder;
    }

    private void StartIndex()
    {
        string root = RootForScope();
        _scope.Content = _wholeDrive ? "Ce lecteur" : "Ce dossier";
        _scope.ToolTip = "Cliquez pour chercher " + (_wholeDrive ? "dans le dossier actuel" : "sur tout le lecteur");
        if (_index != null && string.Equals(_index.Root, root, StringComparison.OrdinalIgnoreCase) && (_index.Complete || _buildCts is { IsCancellationRequested: false }))
        {
            Run();
            return;
        }
        _buildCts?.Cancel();
        var cts = _buildCts = new CancellationTokenSource();
        var idx = _index = new SearchIndex(root);
        _status.Text = "Indexation de " + root + "…";
        var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        poll.Tick += (_, _) =>
        {
            if (cts.IsCancellationRequested || idx != _index) { poll.Stop(); return; }
            if (idx.Complete) { poll.Stop(); Run(); return; }
            Run(live: true);
        };
        poll.Start();
        _ = idx.BuildAsync(cts.Token).ContinueWith(t => { /* annulé ou erreur : le suivi par poll s'arrête tout seul */ }, TaskScheduler.Default);
    }

    private async void Run(bool live = false)
    {
        var idx = _index;
        string q = _box.Text.Trim();
        if (idx == null) return;
        if (q.Length < 2)
        {
            _list.ItemsSource = null;
            _status.Text = idx.Complete ? $"{idx.Count:N0} éléments indexés. Tapez au moins 2 caractères." : $"Indexation… {idx.Count:N0} éléments. Tapez au moins 2 caractères.";
            return;
        }
        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        try
        {
            var hits = await Task.Run(() => idx.Search(q, 300, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            int sel = _list.SelectedIndex;
            _list.ItemsSource = hits;
            if (hits.Count > 0) _list.SelectedIndex = live && sel >= 0 && sel < hits.Count ? sel : 0;
            string state = idx.Complete ? $"{idx.Count:N0} éléments indexés" : $"Indexation en cours… {idx.Count:N0}";
            _status.Text = $"{Format.Count(hits.Count, "résultat", "résultats")}{(hits.Count == 300 ? " (300 premiers)" : "")} · {state} · Entrée : afficher · Ctrl+Entrée : ouvrir";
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
                _name.Text = h.Name; _dir.Text = h.Dir;
                var it = new FileItem(h.Dir, h.Name, h.IsDir);
                _icon.Source = IconCache.GetFast(it);
            };
        }
    }
}
