using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

/// <summary>Fenêtre principale : rail latéral, onglets, barre d'outils, liste, barre d'état. Les commandes sont dans MainWindow.Commands.cs.</summary>
public sealed partial class MainWindow : Window
{
    private readonly TabBar _tabs = new();
    private readonly Sidebar _side = new();
    // Double volet : deux vues, deux fils d'Ariane, deux historiques ; « _view », « _crumb », « _tab » désignent toujours le volet actif.
    private readonly FolderView _viewL = new(), _viewR = new();
    private readonly Breadcrumb _crumbL = new(), _crumbR = new();
    private int _active;            // 0 = gauche, 1 = droite
    private bool _dual;
    private readonly Grid _panes = new();
    private readonly UndoStack _undo = new();
    private Border _cardL = null!, _cardR = null!, _cardP = null!;
    private GridSplitter _split1 = null!, _split2 = null!;

    private static Border MakeCard()
    {
        var card = new Border { Style = (Style)Application.Current.Resources["Card"], ClipToBounds = true };
        // clip arrondi : l'en-tête et les lignes ne dépassent pas des coins
        card.SizeChanged += (_, e) => card.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 13, 13);
        return card;
    }
    private FolderView _view => _active == 0 ? _viewL : _viewR;
    private Breadcrumb _crumb => _active == 0 ? _crumbL : _crumbR;
    private readonly OperationQueue _queue = new();
    private readonly TextBox _filter = new() { Width = 190, Height = 34, MinHeight = 34 };
    private readonly TextBlock _status = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _statusRight = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Button _back = IconBtn("", "Précédent (Alt+←)");
    private readonly Button _forward = IconBtn("", "Suivant (Alt+→)");
    private readonly Button _up = IconBtn("", "Dossier parent (Alt+↑)");
    private readonly Button _refresh = IconBtn("", "Actualiser (F5)");
    private readonly ToggleButton _hiddenBtn = new() { Content = "", Style = (Style)Application.Current.Resources["IconToggle"], ToolTip = "Fichiers cachés (Ctrl+H)" };
    private readonly ToggleButton _extBtn = new() { Content = "", Style = (Style)Application.Current.Resources["IconToggle"], ToolTip = "Extensions de fichiers" };
    private readonly ToggleButton[] _viewBtns = new ToggleButton[3];
    private TabState _tabL = new(), _tabR = new();
    private TabState _tab { get => _active == 0 ? _tabL : _tabR; set { if (_active == 0) _tabL = value; else _tabR = value; } }
    private string? _pendingSelect;

    private static Button IconBtn(string glyph, string tip) =>
        new() { Content = glyph, ToolTip = tip, Style = (Style)Application.Current.Resources["IconButton"] };

    public MainWindow()
    {
        App.Mark("win-ctor"); Style = (Style)Application.Current.Resources["QuaiWindow"];
        Title = "Quai";
        if (App.Secondary) ShowActivated = false;
        MinWidth = 860; MinHeight = 520;
        RestoreBounds0();
        App.Mark("bounds"); Content = BuildLayout(); App.Mark("layout");
        WireEvents();
        App.Mark("wired"); RestoreSession(); App.Mark("session");
        SourceInitialized += (_, _) => { if (App.Secondary) MoveToSecondaryMonitor(); };
        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    // ============================================================================================
    //  Construction de l'interface
    // ============================================================================================

    private UIElement BuildLayout()
    {
        var root = new Grid();
        _overlayRoot = root;
        Toast.Attach(root);
        var main = new Grid();
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(228) });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(main);
        _railCol = main.ColumnDefinitions[0];

        // ----- Rail -----
        var rail = new Border { BorderThickness = new Thickness(0, 0, 1, 0) };
        _rail = rail;
        rail.SetResourceReference(Border.BackgroundProperty, "TPanelBrush");
        rail.SetResourceReference(Border.BorderBrushProperty, "TLineBrush");
        var railGrid = new Grid();
        railGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(56) });
        railGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        railGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        var pill = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(8) };
        pill.SetResourceReference(Border.BackgroundProperty, "TAccentGradBrush");
        var q = new TextBlock { Text = "Q", FontSize = 17, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        q.SetResourceReference(TextBlock.ForegroundProperty, "TOnAccentBrush");
        pill.Child = q;
        var name = new TextBlock { Text = "Quai", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(pill); brand.Children.Add(name);
        railGrid.Children.Add(brand);

        Grid.SetRow(_side, 1);
        railGrid.Children.Add(_side);

        var settings = new Button { Style = (Style)Application.Current.Resources["QuaiButton"], Margin = new Thickness(12, 6, 12, 14), HorizontalContentAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent };
        var srow = new StackPanel { Orientation = Orientation.Horizontal };
        srow.Children.Add(new TextBlock { Text = "", FontFamily = Skin.Icons, FontSize = 15, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        srow.Children.Add(new TextBlock { Text = "Réglages", VerticalAlignment = VerticalAlignment.Center });
        settings.Content = srow;
        settings.Click += (_, _) => SettingsDialog.Show(this);
        Grid.SetRow(settings, 2);
        railGrid.Children.Add(settings);
        rail.Child = railGrid;
        main.Children.Add(rail);

        // ----- Contenu -----
        var content = new Grid();
        Grid.SetColumn(content, 1);
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        main.Children.Add(content);

        content.Children.Add(_tabs);

        // Barre d'outils
        var tools = new Grid { Margin = new Thickness(14, 0, 14, 6) };
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var nav = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        nav.Children.Add(_back); nav.Children.Add(_forward); nav.Children.Add(_up); nav.Children.Add(_refresh);
        tools.Children.Add(nav);
        Grid.SetColumn(_crumbL, 1);
        _crumbL.VerticalAlignment = VerticalAlignment.Center;
        tools.Children.Add(_crumbL);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        Grid.SetColumn(right, 2);
        _filter.Tag = "filter";
        _filter.ToolTip = "Filtrer ce dossier (Ctrl+F)";
        var filterBox = new Grid { Margin = new Thickness(0, 0, 10, 0) };
        filterBox.Children.Add(_filter);
        var hint = new TextBlock { Text = "Filtrer…", Margin = new Thickness(12, 0, 0, 0), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
        filterBox.Children.Add(hint);
        _filter.TextChanged += (_, _) => { hint.Visibility = _filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; _view.SetFilter(_filter.Text); };
        var searchBtn = IconBtn("\uE721", "Rechercher dans les sous-dossiers (Ctrl+E)");
        searchBtn.Click += (_, _) => ShowSearch(_filter.Text);
        right.Children.Add(filterBox);
        right.Children.Add(searchBtn);

        var seg = new Border { Style = (Style)Application.Current.Resources["SegTrack"], Margin = new Thickness(0, 0, 8, 0) };
        var segRow = new StackPanel { Orientation = Orientation.Horizontal };
        string[] ids = { "details", "list", "icons" };
        string[] glyphs = { "\uE80A", "\uE8FD", "\uE8A9" };
        string[] tips = { "Détails (Ctrl+1)", "Liste (Ctrl+2)", "Icônes (Ctrl+3)" };
        for (int i = 0; i < 3; i++)
        {
            var b = new ToggleButton { Content = glyphs[i], Style = (Style)Application.Current.Resources["Segment"], ToolTip = tips[i], Tag = ids[i] };
            b.Click += (_, _) => SetView((string)b.Tag);
            _viewBtns[i] = b; segRow.Children.Add(b);
        }
        seg.Child = segRow;
        right.Children.Add(seg);
        right.Children.Add(_hiddenBtn); right.Children.Add(_extBtn);
        tools.Children.Add(right);
        Grid.SetRow(tools, 1);
        content.Children.Add(tools);

        // Volets : gauche | droite (double volet) | aperçu — chacun dans une carte arrondie
        _panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        _panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0), MinWidth = 0 });
        _panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        _panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0), MinWidth = 0 });
        _cardL = MakeCard(); _cardL.Child = _viewL;
        _cardL.Margin = new Thickness(14, 0, 0, 0);
        _panes.Children.Add(_cardL);

        var rightGrid = new Grid();
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _crumbR.Margin = new Thickness(8, 5, 8, 3);
        rightGrid.Children.Add(_crumbR);
        Grid.SetRow(_viewR, 1);
        rightGrid.Children.Add(_viewR);
        _cardR = MakeCard(); _cardR.Child = rightGrid;
        Grid.SetColumn(_cardR, 2);
        _panes.Children.Add(_cardR);

        _split1 = new GridSplitter { Width = 8, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Visibility = Visibility.Collapsed };
        Grid.SetColumn(_split1, 1);
        _panes.Children.Add(_split1);

        _cardP = MakeCard();
        Grid.SetColumn(_cardP, 4);
        _panes.Children.Add(_cardP);
        _split2 = new GridSplitter { Width = 8, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Visibility = Visibility.Collapsed };
        Grid.SetColumn(_split2, 3);
        _panes.Children.Add(_split2);
        _cardP.Margin = new Thickness(0, 0, 14, 0);
        _cardR.Margin = new Thickness(0);
        _cardL.AddHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => SetActivePane(0)), true);
        _cardR.AddHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => SetActivePane(1)), true);
        _cardL.GotKeyboardFocus += (_, _) => SetActivePane(0);
        _cardR.GotKeyboardFocus += (_, _) => SetActivePane(1);
        Grid.SetRow(_panes, 2);
        content.Children.Add(_panes);

        // Barre d'état
        var statusBar = new Grid { Margin = new Thickness(26, 0, 26, 0) };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        _statusRight.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
        statusBar.Children.Add(_status); statusBar.Children.Add(_statusRight);
        Grid.SetRow(statusBar, 3);
        content.Children.Add(statusBar);

        // Opérations (en surimpression)
        root.Children.Add(new OperationsPanel(_queue));
        return root;
    }

    private void WireView(FolderView v, int pane)
    {
        v.NavigateRequested += p => { SetActivePane(pane); Navigate(p); };
        v.OpenInNewTabRequested += p => OpenInNewTab(p);
        v.StateChanged += () => { if (_active == pane) { UpdateStatus(); UpdatePreview(); } };
        v.ContextMenuRequested += (item, _) => { SetActivePane(pane); ShowContextMenu(item); };
        v.DropRequested += OnDropped;
        v.RenameRequested += (it, name) => { SetActivePane(pane); OnRenameRequested(it, name); };
        v.SortChanged += _ => v.Resort();
        v.LoadCompleted += () => { if (AppSettings.Current.FolderSizes) StartFolderSizes(v); };
    }

    private void WireEvents()
    {
        _back.Click += (_, _) => GoBack();
        _forward.Click += (_, _) => GoForward();
        _up.Click += (_, _) => GoUp();
        _refresh.Click += (_, _) => _view.Refresh();
        _hiddenBtn.Click += (_, _) => ToggleHidden();
        _extBtn.Click += (_, _) => ToggleExtensions();

        _crumbL.PathSubmitted += spec => { SetActivePane(0); Navigate(spec); };
        _crumbL.EditEnded += () => _viewL.FocusList();
        _crumbR.PathSubmitted += spec => { SetActivePane(1); Navigate(spec); };
        _crumbR.EditEnded += () => _viewR.FocusList();

        _side.NavigateRequested += p => Navigate(p);
        _side.OpenInNewTabRequested += p => OpenInNewTab(p);
        _side.DropRequested += OnDropped;

        WireView(_viewL, 0);
        WireView(_viewR, 1);

        _tabs.NewTabRequested += () => OpenInNewTab(_tabL.Path.Length > 0 ? _tabL.Path : Known.Home);
        _tabs.TabSelected += SwitchTo;
        _tabs.TabCloseRequested += CloseTab;
        _tabs.TabDuplicateRequested += t => OpenInNewTab(t.Path);
        _tabs.OrderChanged += SaveTabs;

        AppSettings.Changed += OnSettingsChanged;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewMouseDown += OnMouseNav;
        StateChanged += (_, _) => { };
    }

    private void OnSettingsChanged()
    {
        _hiddenBtn.IsChecked = AppSettings.Current.ShowHidden;
        _extBtn.IsChecked = AppSettings.Current.ShowExtensions;
        ApplyFolderSizesSetting();
        foreach (var b in _viewBtns) b.IsChecked = (string)b.Tag == AppSettings.Current.View;
        UpdateStatus();
    }

    private static string ViewName(string id) => id switch { "list" => "Liste", "icons" => "Icônes", _ => "Détails" };

    private void SetView(string id)
    {
        AppSettings.Current.View = id;
        AppSettings.Notify();
    }

    private void ToggleHidden() { AppSettings.Current.ShowHidden = !AppSettings.Current.ShowHidden; AppSettings.Notify(); }
    private void ToggleExtensions() { AppSettings.Current.ShowExtensions = !AppSettings.Current.ShowExtensions; AppSettings.Notify(); }

    // ============================================================================================
    //  Fenêtre : position et session
    // ============================================================================================

    private void RestoreBounds0()
    {
        var s = AppSettings.Current;
        double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
        Width = Math.Max(MinWidth, Math.Min(s.Width, vw));
        Height = Math.Max(MinHeight, Math.Min(s.Height, vh));
        bool valid = !double.IsNaN(s.Left) && !double.IsNaN(s.Top)
                     && s.Left > SystemParameters.VirtualScreenLeft - Width + 100 && s.Left < SystemParameters.VirtualScreenLeft + vw - 100
                     && s.Top > SystemParameters.VirtualScreenTop - 10 && s.Top < SystemParameters.VirtualScreenTop + vh - 60;
        if (valid) { WindowStartupLocation = WindowStartupLocation.Manual; Left = s.Left; Top = s.Top; }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (s.Maximized) WindowState = WindowState.Maximized;
    }

    private void RestoreSession()
    {
        var s = AppSettings.Current;
        var paths = s.Tabs.Where(p => p == FolderReader.ThisPc || Directory.Exists(p)).ToList();
        if (paths.Count == 0) paths.Add(Known.Home);
        foreach (var p in paths) _tabs.Tabs.Add(new TabState { Path = p });
        _tabL = _tabs.Tabs[Math.Max(0, Math.Min(s.ActiveTab, _tabs.Tabs.Count - 1))];
        _tabs.SetActive(_tabL);
    }

    private void SaveTabs()
    {
        var s = AppSettings.Current;
        s.Tabs = _tabs.Tabs.Select(t => t.Path).ToList();
        s.ActiveTab = Math.Max(0, _tabs.Tabs.IndexOf(_tabL));
        AppSettings.Notify(raise: false);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.Mark("loaded");
        ApplySidebar();
        if (App.StartPath is { } sp0)
        {
            string d0 = sp0.Contains('|') ? sp0.Substring(0, sp0.IndexOf('|')) : sp0;
            if (Directory.Exists(d0))
            {
                var nt = new TabState { Path = d0 };
                _tabs.Tabs.Insert(Math.Max(0, _tabs.Tabs.IndexOf(_tabL)) + 1, nt);
                _tabL = nt; _tabs.SetActive(nt);
                _pendingSelect = sp0.Contains('|') ? sp0.Substring(sp0.IndexOf('|') + 1) : null;
            }
        }
        ApplyPaneLayout();
        OnSettingsChanged();
        _viewL.ApplyView(AppSettings.Current.View);
        LoadTab(_tabL, _pendingSelect);
        if (AppSettings.Current.DualPane) { _dual = false; ToggleDualPane(); }
        if (AppSettings.Current.ShowPreview) { AppSettings.Current.ShowPreview = false; TogglePreview(); }
        Bench.Run(this, _viewL);
        if (App.Secondary) ShowForTest(); // --show palette|run|settings : pour les captures d'écran de test
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var s = AppSettings.Current;
        s.Maximized = WindowState == WindowState.Maximized;
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        s.Left = b.Left; s.Top = b.Top; s.Width = b.Width; s.Height = b.Height;
        SaveTabs();
        _viewL.Detach(); _viewR.Detach();
        s.DualPane = _dual; s.RightPath = _tabR.Path;
        AppSettings.Save();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorProc cb, IntPtr data);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    private delegate bool MonitorProc(IntPtr mon, IntPtr hdc, IntPtr rect, IntPtr data);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MONITORINFO { public int cbSize, L, T, R, B, wL, wT, wR, wB; public uint flags; }

    /// <summary>Mode test : place la fenêtre sur le premier écran qui n'est pas l'écran principal (jamais sur l'écran principal si un autre existe).</summary>
    private void MoveToSecondaryMonitor()
    {
        MONITORINFO? found = null;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) =>
        {
            var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(m, ref mi) && (mi.flags & 1) == 0 && found == null) found = mi;
            return true;
        }, IntPtr.Zero);
        if (found is { } f) SetWindowPos(Handle, IntPtr.Zero, f.L + 80, f.T + 80, 0, 0, 0x0001 | 0x0004 | 0x0010); // NOSIZE | NOZORDER | NOACTIVATE
        else { Left = -10000; Top = -10000; } // pas de 2e écran : hors écran plutôt que sur l'écran principal
    }

    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    // ============================================================================================
    //  Navigation
    // ============================================================================================

    /// <summary>Va vers un dossier (« dossier|fichier » sélectionne aussi le fichier). Retourne faux si impossible.</summary>
    public bool Navigate(string spec, bool record = true)
    {
        string? select = null;
        string path = spec;
        int bar = spec.IndexOf('|');
        if (bar > 0) { path = spec.Substring(0, bar); select = spec.Substring(bar + 1); }
        if (path != FolderReader.ThisPc)
        {
            if (path.Length == 2 && path[1] == ':') path += "\\";
            if (!Directory.Exists(path))
            {
                // Comme la barre d'adresse de l'Explorateur : une commande (notepad, shell:startup, https://…) est lancée.
                var rt = RunCommand.Resolve(spec, _view.Path);
                if (rt.Kind == RunKind.Folder) return Navigate(rt.Target, record);
                if (rt.Kind is RunKind.Url or RunKind.Shell or RunKind.Program or RunKind.File && !LooksLikePath(spec))
                {
                    RunText(spec);
                    return false;
                }
                Toast.Show($"Ce dossier est introuvable : {path}", true);
                return false;
            }
        }
        if (record) _tab.Navigate(path); else _tab.Path = path;
        LoadTab(_tab, select);
        SaveTabs();
        return true;
    }

    private static bool LooksLikePath(string s) => s.Length > 2 && (s[1] == ':' && (s[2] == '\\' || s[2] == '/') || s.StartsWith("\\\\"));

    private void LoadTab(TabState tab, string? select)
    {
        _filter.Text = "";
        _view.Load(tab.Path, select);
        _crumb.SetPath(tab.Path);
        _side.SetCurrent(tab.Path);
        _tabs.UpdateVisuals();
        UpdateNavButtons();
        UpdateStatus();
    }

    private void GoBack()
    {
        string from = _tab.Path;
        var p = _tab.GoBack();
        if (p != null) { LoadTab(_tab, ChildName(p, from)); SaveTabs(); }
    }

    private void GoForward()
    {
        var p = _tab.GoForward();
        if (p != null) { LoadTab(_tab, null); SaveTabs(); }
    }

    private void GoUp()
    {
        string cur = _tab.Path;
        if (cur == FolderReader.ThisPc) return;
        string? parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(cur))?.FullName;
        string target = parent ?? FolderReader.ThisPc;
        _tab.Navigate(target);
        LoadTab(_tab, parent == null ? cur : Path.GetFileName(Path.TrimEndingDirectorySeparator(cur)));
        SaveTabs();
    }

    private static string? ChildName(string parent, string child)
    {
        if (parent == FolderReader.ThisPc) return child;
        return string.Equals(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(child)), Path.TrimEndingDirectorySeparator(parent), StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileName(Path.TrimEndingDirectorySeparator(child)) : null;
    }

    // ============================================================================================
    //  Onglets
    // ============================================================================================

    private void SwitchTo(TabState tab)
    {
        SetActivePane(0);
        _tab = tab;
        _tabs.SetActive(tab);
        LoadTab(tab, null);
        SaveTabs();
    }

    public void OpenInNewTab(string path)
    {
        if (path != FolderReader.ThisPc && !Directory.Exists(path)) return;
        var t = new TabState { Path = path };
        int at = Math.Max(0, _tabs.Tabs.IndexOf(_tabL)) + 1;
        _tabs.Tabs.Insert(at, t);
        SwitchTo(t);
    }

    private void CloseTab(TabState tab)
    {
        if (_tabs.Tabs.Count <= 1) { Close(); return; }
        int i = _tabs.Tabs.IndexOf(tab);
        bool wasActive = ReferenceEquals(tab, _tabL);
        _tabs.Tabs.Remove(tab);
        if (wasActive) SwitchTo(_tabs.Tabs[Math.Min(i, _tabs.Tabs.Count - 1)]);
        else SaveTabs();
    }

    private void CycleTab(int delta)
    {
        int n = _tabs.Tabs.Count;
        if (n < 2) return;
        int i = (_tabs.Tabs.IndexOf(_tabL) + delta + n) % n;
        SwitchTo(_tabs.Tabs[i]);
    }

    // ============================================================================================
    //  Barre d'état
    // ============================================================================================

    private void UpdateStatus()
    {
        var sel = _view.Selected;
        string text;
        if (_view.LastError != null) text = _view.LastError;
        else if (!_view.ListLoaded) text = "Chargement…";
        else if (sel.Count == 0)
        {
            text = Format.Count(_view.ShownCount, "élément", "éléments");
            if (_view.Filter.Length > 0) text += $" (sur {_view.TotalCount})";
        }
        else
        {
            long size = sel.Where(s => !s.IsDir).Sum(s => s.Size);
            text = $"{Format.Count(sel.Count, "élément sélectionné", "éléments sélectionnés")}" + (size > 0 ? $"  ·  {Format.Size(size)}" : "");
        }
        _status.Text = text;
        _statusRight.Text = ViewName(AppSettings.Current.View);
    }
}
