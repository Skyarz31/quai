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
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>Main window: side rail, tabs, toolbar, list, status bar. The commands are in MainWindow.Commands.cs.</summary>
public sealed partial class MainWindow : Window
{
    private readonly TabBar _tabs = new();
    private readonly Sidebar _side = new();
    // Dual pane: two views, two breadcrumbs, two histories; "_view", "_crumb", "_tab" always refer to the active pane.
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
        var card = new Border { Style = (Style)Application.Current.Resources["Card"], ClipToBounds = true, CornerRadius = new CornerRadius(20) };
        // rounded clip: the header and rows do not stick out of the corners
        card.SizeChanged += (_, e) => card.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 19, 19);
        return card;
    }
    private FolderView _view => _active == 0 ? _viewL : _viewR;
    private Breadcrumb _crumb => _active == 0 ? _crumbL : _crumbR;
    private readonly OperationQueue _queue = new();
    private readonly TextBox _filter = new() { Width = 190, Height = 34, MinHeight = 34 };
    private readonly TextBlock _status = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _cloudGlyph = new() { FontFamily = Skin.Icons, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
    private readonly TextBlock _cloudText = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly ProgressBar _cloudGauge = new() { Style = (Style)Application.Current.Resources["Gauge"], IsIndeterminate = true, Width = 64, Height = 3, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly StackPanel _cloudBar = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly TextBlock _statusRight = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Button _versionBtn = new();
    private readonly Button _back = IconBtn("", Tr("Back (Alt+←) · right-click: history"));
    private readonly Button _forward = IconBtn("", Tr("Forward (Alt+→) · right-click: history"));
    private readonly Button _up = IconBtn("", Tr("Parent folder (Alt+↑)"));
    private readonly Button _refresh = IconBtn("", Tr("Refresh (F5)"));
    private readonly ToggleButton _hiddenBtn = new() { Content = "", Style = (Style)Application.Current.Resources["IconToggle"], ToolTip = Tr("Hidden files (Ctrl+H)") };
    private readonly ToggleButton _extBtn = new() { Content = "", Style = (Style)Application.Current.Resources["IconToggle"], ToolTip = Tr("File extensions") };
    private readonly ToggleButton[] _viewBtns = new ToggleButton[3];
    private TabState _tabL = new(), _tabR = new();
    private TabState _tab { get => _active == 0 ? _tabL : _tabR; set { if (_active == 0) _tabL = value; else _tabR = value; } }
    private string? _pendingSelect;

    private static Button IconBtn(string glyph, string tip) =>
        new() { Content = glyph, ToolTip = tip, Style = (Style)Application.Current.Resources["IconButton"] };

    public MainWindow()
    {
        App.Mark("win-ctor"); Style = (Style)Application.Current.Resources["WanderWindow"];
        Title = "Wander";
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
    //  Building the interface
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
        var rail = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(22), Margin = new Thickness(12, 12, 12, 12) };
        _rail = rail;
        rail.SetResourceReference(Border.BackgroundProperty, "TPanelBrush");
        rail.SetResourceReference(Border.BorderBrushProperty, "TLineBrush");
        void SkinRail()
        {
            rail.Resources = Skin.BlueRail ? Skin.RailResources() : new ResourceDictionary();
            if (Skin.BlueRail) { rail.Background = new SolidColorBrush(Skin.Current.Accent); rail.BorderBrush = Brushes.Transparent; }
            else { rail.SetResourceReference(Border.BackgroundProperty, "TRaisedBrush"); rail.SetResourceReference(Border.BorderBrushProperty, "TLineBrush"); }
        }
        Skin.Applied += SkinRail; Closed += (_, _) => Skin.Applied -= SkinRail;
        SkinRail();
        var railGrid = new Grid();
        railGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(56) });
        railGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        railGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        var pill = new Image { Width = 32, Height = 32, Source = AppIcon.Image };
        RenderOptions.SetBitmapScalingMode(pill, BitmapScalingMode.HighQuality);
        var name = new TextBlock { Text = "Wander", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TTextBrush");      // white on the blue rail
        brand.Children.Add(pill); brand.Children.Add(name);
        railGrid.Children.Add(brand);

        Grid.SetRow(_side, 1);
        railGrid.Children.Add(_side);

        var settings = new Button { Style = (Style)Application.Current.Resources["WanderButton"], Margin = new Thickness(12, 6, 12, 14), HorizontalContentAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent };
        var srow = new StackPanel { Orientation = Orientation.Horizontal };
        srow.Children.Add(new TextBlock { Text = "", FontFamily = Skin.Icons, FontSize = 15, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        srow.Children.Add(new TextBlock { Text = Tr("Settings"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.None });
        settings.Content = srow;
        System.Windows.Automation.AutomationProperties.SetName(settings, Tr("Settings"));
        settings.Click += (_, _) => SettingsDialog.Show(this);
        var footer = new Grid();
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        settings.Margin = new Thickness(10, 6, 2, 14);
        settings.Padding = new Thickness(10, 6, 6, 6);
        footer.Children.Add(settings);
        _versionBtn.Style = (Style)Application.Current.Resources["WanderButton"];
        _versionBtn.Margin = new Thickness(0, 6, 10, 14);
        _versionBtn.Padding = new Thickness(6, 6, 6, 6);
        _versionBtn.Background = Brushes.Transparent; _versionBtn.BorderBrush = Brushes.Transparent;
        _versionBtn.Click += (_, _) => ShowVersions();
        VersionsWindow.AvailabilityChanged += () => Dispatcher.BeginInvoke(() => { UpdateVersionBadge(); AnnounceUpdate(); });
        UpdateVersionBadge();
        // Wander often stays open for days: look again every hour (the check itself still asks GitHub at most every 12 hours)
        var updateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        updateTimer.Tick += (_, _) => VersionsWindow.CheckInBackground();
        updateTimer.Start();
        Grid.SetColumn(_versionBtn, 1);
        footer.Children.Add(_versionBtn);
        Grid.SetRow(footer, 2);
        railGrid.Children.Add(footer);
        rail.Child = railGrid;
        main.Children.Add(rail);

        // ----- Contenu -----
        var content = new Grid();
        Grid.SetColumn(content, 1);
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(66) });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        main.Children.Add(content);

        content.Children.Add(_tabs);

        // Barre d'outils
        var tools = new Grid { Margin = new Thickness(8, 0, 8, 0) };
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
        _filter.ToolTip = Tr("Filter this folder (Ctrl+F)");
        System.Windows.Automation.AutomationProperties.SetName(_filter, Tr("Filter this folder (Ctrl+F)"));
        var filterBox = new Grid { Margin = new Thickness(0, 0, 10, 0) };
        filterBox.Children.Add(_filter);
        var hint = new TextBlock { Text = Tr("Filter…"), Margin = new Thickness(12, 0, 0, 0), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
        filterBox.Children.Add(hint);
        var kinds = new Button { Content = "\uE71C", FontFamily = Skin.Icons, FontSize = 12, Width = 28, Height = 28, Style = (Style)Application.Current.Resources["IconButton"], HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0), ToolTip = Tr("Show only images, videos, recent files…"), Focusable = false };
        System.Windows.Automation.AutomationProperties.SetName(kinds, Tr("Show only images, videos, recent files…"));
        kinds.Click += (_, _) => QuickFilters.Menu(_filter, kinds).IsOpen = true;
        _filter.Padding = new Thickness(_filter.Padding.Left, _filter.Padding.Top, 32, _filter.Padding.Bottom);
        filterBox.Children.Add(kinds);
        _filter.TextChanged += (_, _) => { hint.Visibility = _filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; _view.SetFilter(_filter.Text); };
        var searchBtn = IconBtn("\uE721", Tr("Search in subfolders (Ctrl+E)"));
        searchBtn.Click += (_, _) => ShowSearch(_filter.Text);
        right.Children.Add(filterBox);
        right.Children.Add(searchBtn);

        var seg = new Border { Style = (Style)Application.Current.Resources["SegTrack"], Margin = new Thickness(0, 0, 8, 0) };
        var segRow = new StackPanel { Orientation = Orientation.Horizontal };
        string[] ids = { "details", "list", "icons" };
        string[] glyphs = { "\uE80A", "\uE8FD", "\uE8A9" };
        string[] tips = { Tr("Details (Ctrl+1)"), Tr("List (Ctrl+2)"), Tr("Icons (Ctrl+3)") };
        for (int i = 0; i < 3; i++)
        {
            var b = new ToggleButton { Content = glyphs[i], Style = (Style)Application.Current.Resources["Segment"], ToolTip = tips[i], Tag = ids[i] };
            b.Click += (_, _) => SetView((string)b.Tag);
            _viewBtns[i] = b; segRow.Children.Add(b);
        }
        seg.Child = segRow;
        right.Children.Add(seg);
        right.Children.Add(_hiddenBtn); right.Children.Add(_extBtn); right.Children.Add(_more);
        var gear = IconBtn("\uE713", Tr("Settings (Ctrl+,)"));
        gear.Margin = new Thickness(6, 0, 0, 0);
        gear.Click += (_, _) => SettingsDialog.Show(this);
        right.Children.Add(gear);
        WireToolbar(tools, nav, filterBox, seg);
        tools.Children.Add(right);

        // The toolbar is one floating rounded card; the fields inside it take the window's tone so they read as inset, not as more white boxes.
        var toolsCard = new Border { Style = (Style)Application.Current.Resources["Card"], CornerRadius = new CornerRadius(18), Margin = new Thickness(0, 0, 12, 10), Child = tools };
        Grid.SetRow(toolsCard, 1);
        content.Children.Add(toolsCard);
        void SkinTools() => tools.Resources = Skin.FieldResources();
        Skin.Applied += SkinTools; Closed += (_, _) => Skin.Applied -= SkinTools;
        SkinTools();

        // Panes: left | right (dual pane) | preview — each in a rounded card
        _panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        _panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0), MinWidth = 0 });
        _panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        _panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0), MinWidth = 0 });
        _cardL = MakeCard(); _cardL.Child = _viewL;
        _cardL.Margin = new Thickness(0);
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
        _cardP.Margin = new Thickness(0);
        _cardR.Margin = new Thickness(0);
        _cardL.AddHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => SetActivePane(0)), true);
        _cardR.AddHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => SetActivePane(1)), true);
        _cardL.GotKeyboardFocus += (_, _) => SetActivePane(0);
        _cardR.GotKeyboardFocus += (_, _) => SetActivePane(1);
        _panes.Margin = new Thickness(0, 0, 12, 4);
        Grid.SetRow(_panes, 2);
        content.Children.Add(_panes);

        // Status bar
        var statusBar = new Grid { Margin = new Thickness(14, 0, 28, 0) };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        _statusRight.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
        _cloudText.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        _cloudBar.Children.Add(_cloudGlyph); _cloudBar.Children.Add(_cloudText); _cloudBar.Children.Add(_cloudGauge);
        statusBar.Children.Add(_status); statusBar.Children.Add(_cloudBar); statusBar.Children.Add(_statusRight);
        Grid.SetRow(statusBar, 3);
        content.Children.Add(statusBar);

        // Operations (overlay)
        root.Children.Add(new OperationsPanel(_queue));
        return root;
    }

    private void WireView(FolderView v, int pane)
    {
        v.NavigateRequested += p => { SetActivePane(pane); Navigate(p); };
        v.OpenInNewTabRequested += p => OpenInNewTab(p);
        v.StateChanged += () => { if (_active == pane) { UpdateStatus(); UpdatePreview(); } };
        v.CloudStateChanged += () => { if (_active == pane) UpdateCloudBar(); };
        v.ContextMenuRequested += (item, _) => { SetActivePane(pane); ShowContextMenu(item); };
        v.RightPressed += item => PrefetchNativeMenu(v, item);
        v.DropRequested += OnDropped;
        WireRecycleBin(v);
        WireZip(v);
        v.RenameRequested += (it, name) => { SetActivePane(pane); OnRenameRequested(it, name); };
        v.SortChanged += _ => v.Resort();
        v.LoadCompleted += () => { if (AppSettings.Current.FolderSizes) StartFolderSizes(v); };
    }

    private void WireEvents()
    {
        _back.Click += (_, _) => GoBack();
        _back.MouseRightButtonUp += (_, e) => { ShowHistoryMenu(_back, back: true); e.Handled = true; };
        _forward.MouseRightButtonUp += (_, e) => { ShowHistoryMenu(_forward, back: false); e.Handled = true; };
        _forward.Click += (_, _) => GoForward();
        _up.Click += (_, _) => GoUp();
        _refresh.Click += (_, _) => _view.Refresh();
        _hiddenBtn.Click += (_, _) => ToggleHidden();
        _extBtn.Click += (_, _) => ToggleExtensions();

        _crumbL.PathSubmitted += spec => { SetActivePane(0); Navigate(spec); };
        _crumbL.CommandSubmitted += text => RunText(text);
        _crumbR.CommandSubmitted += text => { SetActivePane(1); RunText(text); };
        _crumbL.EditEnded += () => _viewL.FocusList();
        _crumbR.PathSubmitted += spec => { SetActivePane(1); Navigate(spec); };
        _crumbR.EditEnded += () => _viewR.FocusList();

        _side.NavigateRequested += p => Navigate(p);
        _side.DrivesChanged += () => { _viewL.UpdateDrives(); _viewR.UpdateDrives(); };
        _side.OpenInNewTabRequested += p => OpenInNewTab(p);
        _side.DropRequested += OnDropped;

        WireView(_viewL, 0);
        WireView(_viewR, 1);

        _tabs.NewTabRequested += () => OpenInNewTab(_tabL.Path.Length > 0 ? _tabL.Path : Known.Home);
        _tabs.TabSelected += t => SwitchTo(t);
        _tabs.TabCloseRequested += CloseTab;
        _tabs.TabDuplicateRequested += t => OpenInNewTab(t.Path);
        _tabs.OrderChanged += SaveTabs;
        _tabs.ReopenRequested += ReopenTab;
        _tabs.CanReopen = () => CanReopenTab;

        AppSettings.Changed += OnSettingsChanged;
        PreviewKeyDown += OnPreviewKeyDown;
        // The buttons of the bar can be reached with Tab, but a click never takes the keyboard away from the files.
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Tab) Skin.KeyNav(true); };
        PreviewMouseDown += (_, _) => Skin.KeyNav(false);
        PreviewTextInput += OnQuestionMark;
        PreviewMouseDown += OnMouseNav;
        StateChanged += (_, _) => { };
        Activated += (_, _) => { _viewL.CheckStillThere(); if (_dual) _viewR.CheckStillThere(); };
    }

    private void OnSettingsChanged()
    {
        _hiddenBtn.IsChecked = AppSettings.Current.ShowHidden;
        _extBtn.IsChecked = AppSettings.Current.ShowExtensions;
        ApplyFolderSizesSetting();
        ApplyUiScale();
        foreach (var b in _viewBtns) b.IsChecked = (string)b.Tag == AppSettings.Current.View;
        UpdateStatus();
    }

    private static string ViewName(string id) => id switch { "list" => Tr("List"), "icons" => Tr("Icons"), _ => Tr("Details") };

    private void SetView(string id)
    {
        AppSettings.Current.View = id;
        AppSettings.Notify();
    }

    private void ToggleHidden() { AppSettings.Current.ShowHidden = !AppSettings.Current.ShowHidden; AppSettings.Notify(); }
    private void ToggleExtensions() { AppSettings.Current.ShowExtensions = !AppSettings.Current.ShowExtensions; AppSettings.Notify(); }

    // ============================================================================================
    //  Window: position and session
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
        // a tab on a drive that is not connected stays: it is there again with the drive
        int before = 0;
        for (int i = 0; i < s.Tabs.Count; i++)
        {
            if (!Reach.MayExist(s.Tabs[i]) && !Reach.DriveGone(s.Tabs[i])) continue;
            if (i < s.ActiveTab) before++;
            _tabs.Tabs.Add(new TabState { Path = s.Tabs[i] });
        }
        if (_tabs.Tabs.Count == 0) _tabs.Tabs.Add(new TabState { Path = Known.Home });
        _tabL = _tabs.Tabs[Math.Min(before, _tabs.Tabs.Count - 1)];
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
        _queue.Journal.Enabled = KeepsJournal;
        if (KeepsJournal)
        {
            KeptOriginals.Enabled = true;
            KeptOriginals.PutBack += p => Dispatcher.BeginInvoke(() => Toast.Show(Tr("The copy of {0} was not finished: the original is back in its place.", System.IO.Path.GetFileName(p)), true));
            KeptOriginals.Resume();
            string? settings = AppSettings.LoadResult switch
            {
                SafeFile.Result.FromBackup => Tr("Your settings file was damaged or missing: the previous version was put back."),
                SafeFile.Result.Damaged => Tr("Your settings file was damaged and could not be recovered. It is kept as settings.json.damaged."),
                SafeFile.Result.Locked => Tr("Your settings file is in use by another program. Nothing will be saved this time: restart Wander."),
                _ => null,
            };
            if (settings != null) Dispatcher.BeginInvoke(new Action(() => Toast.Show(settings, true)), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        Dispatcher.BeginInvoke(new Action(RecoverInterruptedOperations), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Dispatcher.BeginInvoke(new Action(() =>
        {
            CrashGuard.TellAfterRestart(this);
            WhatsNew.ShowIfNeeded(this, ShowVersions);
            SetupWindow.ShowIfNeeded(this);
            VersionsWindow.CheckInBackground();
            WarmUpShellMenuSoon();
            RemindCompanionSoon();
            if (!App.Secondary) Updater.CleanupOld(Environment.ProcessPath ?? "");
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        ApplySidebar();
        if (App.StartPath is { } sp0)
        {
            string d0 = sp0.Contains('|') ? sp0.Substring(0, sp0.IndexOf('|')) : sp0;
            if (d0.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) d0 = ShellFolders.Resolve(d0) ?? d0;   // "Wander.exe shell:RecycleBinFolder"
            if (Reach.MayExist(d0))
            {
                var nt = new TabState { Path = PathUtil.Tidy(d0) };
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
        if (App.Secondary) ShowForTest(); // --show palette|run|settings: for test screenshots
    }

    /// <summary>The administrator companion is a copy in Program Files, which only the Windows prompt can replace: says once per version that it is old.</summary>
    private void RemindCompanionSoon()
    {
        if (App.Secondary || !AdminCompanion.Outdated) return;
        string mine = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "";
        if (AppSettings.Current.CompanionReminder == mine) return;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        t.Tick += (_, _) =>
        {
            if (!IsVisible) return;      // started near the clock: when the window is opened
            t.Stop();
            AppSettings.Current.CompanionReminder = mine;
            AppSettings.Notify(raise: false);
            Toast.Show(Tr("The administrator companion is still version {0}. Click here to update it: Windows will ask for your authorization.", AdminCompanion.InstalledVersion!), warn: true, seconds: 15, onClick: () => _ = SetupWindow.TurnAdminOn());
        };
        t.Start();
    }

    /// <summary>A copy or a move is not over, paused or not: Wander must not be removed now.</summary>
    internal bool HasUnfinishedWork => _queue.Jobs.Any(j => !j.IsFinished);

    /// <summary>An operation runs or waits for its turn (a paused one is offered again at the next start).</summary>
    private bool Working => _queue.Jobs.Any(j => !j.IsFinished) && !_queue.Jobs.Any(j => j.State == JobState.Paused);

    private void QuitWhenDone()
    {
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) =>
        {
            if (IsVisible) { t.Stop(); return; }
            if (Working) return;
            t.Stop();
            App.Quit();
        };
        t.Start();
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var s = AppSettings.Current;
        s.Maximized = WindowState == WindowState.Maximized;
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        s.Left = b.Left; s.Top = b.Top; s.Width = b.Width; s.Height = b.Height;
        SaveTabs();
        s.DualPane = _dual; s.RightPath = _tabR.Path;
        AppSettings.Save();
        if (App.StaysReady) { e.Cancel = true; Hide(); App.Trim(); return; }   // stays near the clock
        if (!App.Quitting && Working) { e.Cancel = true; Hide(); QuitWhenDone(); return; }   // a copy under way is finished first
        _viewL.Detach(); _viewR.Detach();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorProc cb, IntPtr data);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    private delegate bool MonitorProc(IntPtr mon, IntPtr hdc, IntPtr rect, IntPtr data);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MONITORINFO { public int cbSize, L, T, R, B, wL, wT, wR, wB; public uint flags; }

    /// <summary>Test mode: puts the window on the first screen that is not the primary one (never on the primary screen if another exists).</summary>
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
        else { Left = -10000; Top = -10000; } // no 2nd screen: off-screen rather than on the primary screen
    }

    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    // ============================================================================================
    //  Navigation
    // ============================================================================================

    /// <summary>Navigates to a folder ("folder|file" also selects the file). Returns false if impossible.</summary>
    public bool Navigate(string spec, bool record = true)
    {
        string? select = null;
        string path = spec;
        int bar = spec.IndexOf('|');
        if (bar > 0) { path = spec.Substring(0, bar); select = spec.Substring(bar + 1); }
        if (!FolderReader.IsVirtual(path))
        {
            if (path.Length == 2 && path[1] == ':') path += "\\";
            if (!Reach.MayExist(path))
            {
                // Like the Explorer address bar: a command (notepad, shell:startup, https://…) is launched.
                var rt = RunCommand.Resolve(spec, _view.Path);
                if (rt.Kind == RunKind.Folder) return Navigate(rt.Target, record);
                if (rt.Kind is RunKind.Url or RunKind.Shell or RunKind.Program or RunKind.File or RunKind.Unsupported && !LooksLikePath(spec))
                {
                    RunText(spec);
                    return false;
                }
                Toast.Show(Tr("This folder cannot be found: {0}", path), true);
                return false;
            }
        }
        path = PathUtil.Tidy(path);
        if (record) _tab.Navigate(path); else _tab.Path = path;
        LoadTab(_tab, select);
        SaveTabs();
        QuickFolders.Visited(path);
        return true;
    }

    private static bool LooksLikePath(string s) => s.Length > 2 && (s[1] == ':' && (s[2] == '\\' || s[2] == '/') || s.StartsWith("\\\\"));

    private void LoadTab(TabState tab, string? select)
    {
        var state = select == null && tab.View?.Path == tab.Path ? tab.View : null;
        tab.View = null;
        _view.Load(tab.Path, select, state: state);
        _filter.Text = state?.Filter ?? "";      // after Load: the folder being left is not filtered for an instant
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

    /// <summary>Right-click on Back / Forward: the list of visited folders, nearest first (like the Windows 10 Explorer dropdown).</summary>
    private void ShowHistoryMenu(Button anchor, bool back)
    {
        var list = back ? _tab.Back : _tab.Forward;
        if (list.Count == 0) return;
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        for (int steps = 1; steps <= Math.Min(list.Count, 15); steps++)
        {
            string path = list[^steps];
            int n = steps;
            menu.Items.Add(Item(PathUtil.DisplayTitle(path), path == FolderReader.ThisPc ? "\uE770" : "\uE8B7", () =>
            {
                string from = _tab.Path;
                var p = _tab.Jump(back, n);
                if (p != null) { LoadTab(_tab, back ? ChildName(p, from) : null); SaveTabs(); }
            }));
        }
        menu.IsOpen = true;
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
        string? parent;
        if (cur == FolderReader.RecycleBin || cur == FolderReader.Network) parent = null;          // up = This PC
        else if (FolderReader.IsServer(cur)) parent = FolderReader.Network;
        else
        {
            parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(cur))?.FullName;
            if (parent == null && cur.StartsWith(@"\\", StringComparison.Ordinal) && Path.GetPathRoot(cur) is { } unc && unc.IndexOf('\\', 2) > 0)
                parent = unc.Substring(0, unc.IndexOf('\\', 2));                                    // a share goes up to its computer
        }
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

    private void SwitchTo(TabState tab, string? select = null)
    {
        SetActivePane(0);
        if (!ReferenceEquals(tab, _tabL)) _tabL.View = _viewL.Capture();
        _tab = tab;
        _tabs.SetActive(tab);
        LoadTab(tab, select);
        SaveTabs();
    }

    /// <param name="select">The name of an item to select once the folder is read.</param>
    public void OpenInNewTab(string path, string? select = null)
    {
        if (!Reach.MayExist(path)) return;
        var t = new TabState { Path = PathUtil.Tidy(path) };
        int at = Math.Max(0, _tabs.Tabs.IndexOf(_tabL)) + 1;
        _tabs.Tabs.Insert(at, t);
        SwitchTo(t, select);
    }

    private void CloseTab(TabState tab)
    {
        if (_tabs.Tabs.Count <= 1) { Close(); return; }
        int i = _tabs.Tabs.IndexOf(tab);
        bool wasActive = ReferenceEquals(tab, _tabL);
        if (wasActive) tab.View = _viewL.Capture();
        _tabs.Tabs.Remove(tab);
        if (i >= 0) { _closedTabs.Add((tab, i)); if (_closedTabs.Count > 25) _closedTabs.RemoveAt(0); }
        if (wasActive) SwitchTo(_tabs.Tabs[Math.Min(i, _tabs.Tabs.Count - 1)]);
        else SaveTabs();
    }

    private readonly List<(TabState Tab, int At)> _closedTabs = new();
    internal bool CanReopenTab => _closedTabs.Count > 0;

    /// <summary>Ctrl+Shift+T: the tab closed last comes back at its place, with its history. Folders deleted since are passed over.</summary>
    internal void ReopenTab()
    {
        while (_closedTabs.Count > 0)
        {
            var (tab, at) = _closedTabs[^1];
            _closedTabs.RemoveAt(_closedTabs.Count - 1);
            if (!FolderReader.IsVirtual(tab.Path) && !Reach.MayExist(tab.Path)) continue;
            _tabs.Tabs.Insert(Math.Min(at, _tabs.Tabs.Count), tab);
            SwitchTo(tab);
            return;
        }
        Toast.Show(Tr("No closed tab to reopen."));
    }

    private void CycleTab(int delta)
    {
        int n = _tabs.Tabs.Count;
        if (n < 2) return;
        int i = (_tabs.Tabs.IndexOf(_tabL) + delta + n) % n;
        SwitchTo(_tabs.Tabs[i]);
    }

    // ============================================================================================
    //  Status bar
    // ============================================================================================

    private void UpdateStatus()
    {
        var sel = _view.Selected;
        string text;
        if (_view.LastError != null) text = _view.LastError;
        else if (!_view.ListLoaded) text = Tr("Loading…");
        else if (sel.Count == 0)
        {
            text = Format.Count(_view.ShownCount, "item", "items");
            if (_view.Filter.Length > 0) text += " " + Tr("(of {0})", _view.TotalCount);
        }
        else
        {
            long size = sel.Sum(s => s.IsDir ? Math.Max(0, s.FolderSize) : s.Size);
            text = Tr("{0} selected of {1}", sel.Count, _view.ShownCount) + (size > 0 ? $"  ·  {Format.Size(size)}" : "");
        }
        _status.Text = text;
        _statusRight.Text = ViewName(AppSettings.Current.View);
        UpdateCloudBar();
    }

    /// <summary>OneDrive: whether the open folder is up to date, and a thin non-blocking gauge while it syncs.</summary>
    private void UpdateCloudBar()
    {
        var v = _view;
        if (v.CloudRoot == null || !v.ListLoaded && !v.CloudBusy) { _cloudBar.Visibility = Visibility.Collapsed; return; }
        bool syncing = v.CloudPending > 0;
        _cloudGlyph.Text = syncing || v.CloudBusy ? "\uE895" : "\uE73E";
        _cloudGlyph.SetResourceReference(TextBlock.ForegroundProperty, syncing || v.CloudBusy ? "TLinkBrush" : "TOkBrush");
        _cloudText.Text = syncing ? Tr("OneDrive: syncing {0}", Format.Count(v.CloudPending, "item", "items"))
            : v.CloudBusy ? Tr("OneDrive: checking…")
            : Tr("OneDrive: everything is up to date");
        _cloudGauge.Visibility = syncing || v.CloudBusy ? Visibility.Visible : Visibility.Collapsed;
        _cloudBar.Visibility = Visibility.Visible;
    }
}
