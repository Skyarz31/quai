using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// Settings: four short pages, chosen in a rail like the one of the main window. Everything applies immediately, except the language (next start);
/// after any change a bar offers to restart Wander. The page layout and the theme tiles are those of SZ Uninstaller (same author).
/// </summary>
public static class SettingsDialog
{
    /// <summary>Called after any change made in the dialog (shows the "Restart Wander" bar).</summary>
    private static Action? _changed;
    private static bool _needsRestart;

    public static void Show(Window owner, string open = "")
    {
        var w = Dialogs.Create(owner, Tr("Settings"), 880);
        w.Style = (Style)Application.Current.Resources["WanderPanel"];
        w.SizeToContent = SizeToContent.Manual;
        _needsRestart = false;

        var pages = new (string Id, string Glyph, string Title, string Subtitle, Func<UIElement> Build)[]
        {
            ("appearance", "\uE790", Tr("Appearance"), Tr("Colors, language and size of the whole app."), () => Appearance(w)),
            ("files", "\uE8B7", Tr("Files"), Tr("What the lists show, and how files are opened, copied and deleted."), Files),
            ("windows", "\uE770", "Windows", Tr("How much of the Windows explorer Wander replaces."), WindowsPage),
            ("checkup", "\uE95E", Tr("Check-up"), Tr("What does not work as it should, in plain words, and how to repair it."), () => CheckUpPage.Build(w, owner)),
            ("about", "\uE946", Tr("About"), Tr("Free, no telemetry, no account."), () => About(w, owner)),
        };

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(212) });
        layout.ColumnDefinitions.Add(new ColumnDefinition());

        // ----- Rail: the same floating card as in the main window -----
        var rail = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Margin = new Thickness(12, 12, 0, 12) };
        void SkinRail()
        {
            rail.Resources = Skin.BlueRail ? Skin.RailResources() : new ResourceDictionary();
            if (Skin.BlueRail) { rail.Background = new SolidColorBrush(Skin.Current.Accent); rail.BorderBrush = Brushes.Transparent; }
            else { rail.SetResourceReference(Border.BackgroundProperty, "TRaisedBrush"); rail.SetResourceReference(Border.BorderBrushProperty, "TLineBrush"); }
        }
        SkinRail();
        Skin.Applied += SkinRail;
        var entries = new StackPanel();
        var head = Text(Tr("Settings"), 18, "TTextBrush", true);
        head.Margin = new Thickness(20, 17, 12, 15);
        entries.Children.Add(head);
        rail.Child = entries;
        layout.Children.Add(rail);

        // ----- Page -----
        var title = Text("", 24, "TTextBrush", true);
        var subtitle = Text("", 13, "TMutedBrush");
        subtitle.Margin = new Thickness(0, 3, 0, 0);
        var header = new StackPanel { Margin = new Thickness(28, 22, 60, 16) };
        header.Children.Add(title); header.Children.Add(subtitle);
        var body = new ContentControl { Focusable = false, Margin = new Thickness(28, 0, 24, 22) };
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = body };
        var bar = RestartBar(w, owner);
        var page = new DockPanel();
        DockPanel.SetDock(header, Dock.Top); DockPanel.SetDock(bar, Dock.Bottom);
        page.Children.Add(header); page.Children.Add(bar); page.Children.Add(scroll);
        Grid.SetColumn(page, 1);
        layout.Children.Add(page);

        void Open(int i)
        {
            title.Text = pages[i].Title; subtitle.Text = pages[i].Subtitle;
            body.Content = pages[i].Build();
            scroll.ScrollToTop();
            Enter(body, 10);
        }
        string wanted = App.Secondary ? Environment.GetEnvironmentVariable("WANDER_SETTINGS_PAGE") ?? open : open;
        int first = Math.Max(0, Array.FindIndex(pages, p => p.Id == wanted));
        for (int i = 0; i < pages.Length; i++)
        {
            int n = i;
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new TextBlock { Text = pages[i].Glyph, FontFamily = Skin.Icons, FontSize = 15, Width = 28, VerticalAlignment = VerticalAlignment.Center });
            line.Children.Add(new TextBlock { Text = pages[i].Title, VerticalAlignment = VerticalAlignment.Center });
            var b = new RadioButton { Style = (Style)Application.Current.Resources["PageItem"], Content = line, GroupName = "SettingsPages", IsChecked = i == first };
            AutomationProperties.SetName(b, pages[i].Title);
            b.Checked += (_, _) => Open(n);
            entries.Children.Add(b);
        }
        Open(first);

        _fit = () =>
        {
            double s = Math.Clamp(AppSettings.Current.UiScale, 80, 200) / 100.0;
            layout.LayoutTransform = Math.Abs(s - 1) < 0.001 ? Transform.Identity : new ScaleTransform(s, s);
            double width = Math.Min(880 * s, Math.Max(720, owner.ActualWidth - 20)), height = Math.Min(660 * s, Math.Max(480, owner.ActualHeight - 20));
            if (w.IsLoaded) { w.Left -= (width - w.ActualWidth) / 2; w.Top -= (height - w.ActualHeight) / 2; }   // grows from its center: stays over Wander
            w.Width = width; w.Height = height;
        };
        _fit();
        w.Content = layout;
        w.Closed += (_, _) => { _changed = null; _fit = null; Skin.Applied -= SkinRail; };
        if (Environment.GetCommandLineArgs().Contains("--show-restart")) w.Loaded += (_, _) => _changed?.Invoke();
        w.ShowDialog();
    }

    private static Action? _fit;

    // ================================================================ Pages

    private static UIElement Appearance(Window w)
    {
        var s = AppSettings.Current;
        var root = new StackPanel();

        var themes = new UniformGrid { Rows = 1, Margin = new Thickness(0, 12, -10, 18) };
        foreach (var (id, name) in new[] { ("system", Tr("System")), ("light", Tr("Light")), ("dark", Tr("Dark")), ("vice", "Vice City") })
        {
            string v = id;
            var tile = new StackPanel();
            tile.Children.Add(ThemeArt(v));
            tile.Children.Add(new TextBlock { Text = name, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 9, 0, 0) });
            var b = new RadioButton { Style = (Style)Application.Current.Resources["ThemeTile"], Content = tile, GroupName = "Themes", IsChecked = s.Theme == v, Margin = new Thickness(0, 0, 10, 0) };
            AutomationProperties.SetName(b, name);
            b.Checked += (_, _) => { s.Theme = v; Motion.CrossFade(Skin.ApplyFromSettings); AppSettings.Notify(raise: false); _changed?.Invoke(); };
            themes.Children.Add(b);
        }
        var themeBox = new StackPanel();
        var themeTitle = Text(Tr("Theme"), 14, "TTextBrush");
        themeTitle.Margin = new Thickness(0, 15, 0, 0);
        themeBox.Children.Add(themeTitle);
        themeBox.Children.Add(themes);
        root.Children.Add(Card(null, themeBox));

        var langs = new List<(string, string)> { ("auto", Tr("System")) };
        langs.AddRange(Loc.Languages.Select(l => (l.Code, l.Name)));
        root.Children.Add(Card(null,
            Row(Tr("Accent color"), Tr("Buttons, links and selection."), AccentDots(s)),
            Row(Tr("Language"), Tr("Applies after a restart of Wander."), Choice(langs.ToArray(), s.Language,
                v => { s.Language = v; AppSettings.Notify(raise: false); _needsRestart = true; })),
            Row(Tr("Interface size"), Tr("Enlarges every text and button."), Segmented(new[] { ("100", "100 %"), ("115", "115 %"), ("130", "130 %"), ("150", "150 %") }, s.UiScale.ToString(),
                v => { s.UiScale = int.Parse(v); AppSettings.Notify(); _fit?.Invoke(); })),
            Row(Tr("Density"), Tr("Compact fits more files on the screen."), Segmented(new[] { ("comfortable", Tr("Comfortable")), ("compact", Tr("Compact")) }, s.Density,
                v => { s.Density = v; AppSettings.Notify(); }))));
        return root;
    }

    /// <summary>One dot per accent color; the first gives the theme its own color back.</summary>
    private static FrameworkElement AccentDots(AppSettings s)
    {
        var dots = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (hex, name) in Accents.All)
        {
            string v = hex, label = Tr(name);
            var b = new RadioButton { Style = (Style)Application.Current.Resources["ColorDot"], GroupName = "Accent", IsChecked = string.Equals(s.Accent, v, StringComparison.OrdinalIgnoreCase), ToolTip = label };
            void Paint() => b.Background = new SolidColorBrush(Accents.Parse(v) ?? Skin.PaletteFor(s.Theme).Accent);
            Paint();
            if (v.Length == 0)
            {
                b.Content = "A";      // "automatic"
                Skin.Applied += Paint;
                b.Unloaded += (_, _) => Skin.Applied -= Paint;
            }
            AutomationProperties.SetName(b, label);
            b.Checked += (_, _) => { s.Accent = v; Motion.CrossFade(Skin.ApplyFromSettings); AppSettings.Notify(raise: false); _changed?.Invoke(); };
            dots.Children.Add(b);
        }
        return dots;
    }

    private static UIElement Files()
    {
        var s = AppSettings.Current;
        var root = new StackPanel();
        root.Children.Add(Card(Tr("In the lists"),
            Row(Tr("Show hidden files"), Tr("Same as Ctrl+H in a folder."), Switch(s.ShowHidden, on => { s.ShowHidden = on; AppSettings.Notify(); })),
            Row(Tr("Show file extensions"), Tr("The .txt or .jpg at the end of the names."), Switch(s.ShowExtensions, on => { s.ShowExtensions = on; AppSettings.Notify(); })),
            Row(Tr("Calculate folder sizes"), Tr("Fills the Size column of folders, in the background. Slower on huge folders."), Switch(s.FolderSizes, on => { s.FolderSizes = on; AppSettings.Notify(); }))));
        root.Children.Add(Card(Tr("Actions"),
            Row(Tr("Open items with a single click"), Tr("To select without opening, use Ctrl+click or the arrow keys."), Switch(s.SingleClick, on => { s.SingleClick = on; AppSettings.Notify(raise: false); })),
            Row(Tr("Ask before moving to the Recycle Bin"), Tr("Without it, Ctrl+Z still brings the files back."), Switch(s.ConfirmRecycle, on => { s.ConfirmRecycle = on; AppSettings.Notify(raise: false); })),
            Row(Tr("Verify copies byte by byte"), Tr("Slower: every copy is read again and compared with the original."), Switch(s.VerifyCopies, on => { s.VerifyCopies = on; AppSettings.Notify(raise: false); }))));
        return root;
    }

    private static UIElement WindowsPage()
    {
        var s = AppSettings.Current;
        var root = new StackPanel();
        var dh = new DefaultHandler();
        root.Children.Add(Card(Tr("In place of the Windows explorer"),
            Row(Tr("Open folders with Wander"), Tr("Folders, drives, Win+E, This PC and the Recycle Bin."), Switch(dh.IsEnabled(), on =>
                {
                    string? exe = Environment.ProcessPath;
                    bool ok = exe != null && (on ? dh.Enable(exe) : dh.Disable());
                    if (!ok) Toast.Show(Tr("Could not change the folder association."), true);
                    else { s.DefaultHandler = on; AppSettings.Notify(raise: false); }
                }), Tr("Off by default. When on, Wander becomes the default action for folders and drives for programs that open them, without administrator rights. Win+E, This PC and the Recycle Bin open in Wander too. Turn it off here to restore everything exactly as before. The desktop, the taskbar and the Control Panel stay with Windows.")),
            Row(Tr("Wander's menu on the desktop"), Tr("When you right-click a file, a folder or a shortcut there."), Switch(s.DesktopMenu, on => { s.DesktopMenu = on; AppSettings.Notify(); }),
                Tr("On by default, while Wander runs and opens your folders. The desktop itself stays the one of Windows. The empty desktop, This PC and the Recycle Bin keep the Windows menu, and Shift + right-click always opens it.")),
            Row(Tr("Open and Save windows in Wander"), Tr("When Chrome, Word or another program asks for a file."), Switch(s.WanderFileDialogs, on => { s.WanderFileDialogs = on; AppSettings.Notify(raise: false); if (on && SystemWatch.Leading) DialogCatcher.Start(); else DialogCatcher.Stop(); }),
                Tr("On by default, while Wander runs. When a program (Chrome, Word…) opens the Windows Open, Save as or Select folder window, Wander shows its own in its place and hands your choice back to it. Nothing is installed in the programs and nothing is written to Windows. Programs running as administrator keep the Windows window, unless the option below is on."))));
        root.Children.Add(Card(Tr("In the background"),
            Row(Tr("Start Wander with Windows"), Tr("One entry in your session, removed when you turn this off."), Switch(StartupRegistration.IsEnabled(), on =>
                {
                    if (!StartupRegistration.Set(on)) Toast.Show(Tr("Could not change the startup setting."), true);
                }), Tr("Off by default. When on, Wander starts with your session, without administrator rights; turn it off here to remove it.")),
            Row(Tr("Stay ready in the background"), Tr("Closing the window keeps Wander near the clock. Right-click its icon to quit."), Switch(s.StayReady, on => { s.StayReady = on; AppSettings.Notify(raise: false); App.SyncBackground(); }),
                Tr("When on, closing the window keeps Wander near the clock, so folders and the Open and Save windows always come up in Wander. With “Start Wander with Windows”, it starts there without opening a window. Right-click its icon to quit."))));
        if (AdminCompanion.AccountCanElevate())
        {
            ToggleButton? admin = null;
            admin = Switch(AdminCompanion.IsInstalled, async on =>
            {
                if (on == AdminCompanion.IsInstalled) return;     // the switch going back after a refusal
                admin!.IsEnabled = false;
                if (on) await SetupWindow.TurnAdminOn(); else if (!await AdminCompanion.RemoveAsync()) Toast.Show(Tr("Not turned off: Windows did not get your authorization."), true);
                admin.IsChecked = AdminCompanion.IsInstalled; admin.IsEnabled = true;
            });
            root.Children.Add(Card(Tr("Administrator rights"),
                Row(Tr("Use administrator rights without asking again"), Tr("For protected files and administrator programs. The companion asks for one click, good for ten minutes, and a yellow message appears each time. A malicious program already on this PC could try to use it: leave it off to be asked by Windows each time."), admin,
                    Tr("Off by default. When on, a small companion with administrator rights (a copy of Wander in Program Files and one scheduled task) changes protected files for Wander and replaces the Open and Save windows of administrator programs. Before changing files it asks for one click in its own window, good for ten minutes, and a yellow message appears each time. It always refuses the Windows folder, whole drives and your profile folders. A malicious program already on this PC could try to use it: leave it off to be asked by Windows each time. Windows asks for your authorization once to turn it on, and once to turn it off."))));
            if (AdminCompanion.NeedsUpdate)
            {
                var update = Dialogs.MakeButton(Tr("Update"), (Style)Application.Current.Resources["AccentButton"]);
                update.Click += async (_, _) => { update.IsEnabled = false; update.IsEnabled = !await SetupWindow.TurnAdminOn(); };
                root.Children.Add(Card(Tr("Administrator companion"), Row(Tr("Version {0} is installed", AdminCompanion.InstalledVersion!), Tr("It does not follow the updates of Wander by itself: Windows asks for your authorization."), update, null)));
            }
        }
        return root;
    }

    private static UIElement About(Window w, Window owner)
    {
        var s = AppSettings.Current;
        var root = new StackPanel();
        var id = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 16) };
        var icon = new Image { Width = 52, Height = 52, Source = AppIcon.Image };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        var names = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Text("Wander", 18, "TTextBrush", true));
        names.Children.Add(Text(Tr("Version {0}", Updater.Current), 13, "TMutedBrush"));
        id.Children.Add(icon); id.Children.Add(names);
        root.Children.Add(Card(null, id));
        root.Children.Add(Card(Tr("Updates"),
            Row(Tr("Check for new versions automatically"), Tr("An anonymous request to GitHub. Nothing is installed without your click."), Switch(s.CheckUpdates, on => { s.CheckUpdates = on; AppSettings.Notify(raise: false); })),
            Row(Tr("Versions"), Tr("See what is new, update, or go back to an earlier version."), Button(Tr("Open"), () => { w.Close(); (owner as MainWindow)?.ShowVersionsFromSettings(); }))));
        string dir = Path.GetDirectoryName(AppSettings.FilePath) ?? "";
        root.Children.Add(Card(Tr("More"),
            Row(Tr("Settings file"), AppSettings.FilePath, Button(Tr("Show"), () => { w.Close(); (owner as MainWindow)?.OpenFromOutside(dir + "|" + AppSettings.FilePath); })),
            Row(Tr("Source code"), "github.com/" + Updater.Repo, Button(Tr("Open"), () =>
            {
                try { Process.Start(new ProcessStartInfo("https://github.com/" + Updater.Repo) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { Toast.Show(ex.Message, true); }
            }))));
        // last, alone and red: nobody clicks it by accident, and nobody has to look for it
        var uninstall = Dialogs.MakeButton(Tr("Uninstall…"), (Style)Application.Current.Resources["DangerButton"]);
        uninstall.Margin = new Thickness(0);
        uninstall.Click += (_, _) => { w.Close(); owner.Dispatcher.BeginInvoke(new Action(() => UninstallWindow.Show(owner))); };
        root.Children.Add(Card(null, Row(Tr("Uninstall Wander"), Tr("Gives Windows its explorer back and deletes Wander. Your files are not touched."), uninstall)));
        return root;
    }

    // ================================================================ Theme tiles (from SZ Uninstaller)

    /// <summary>A miniature window drawn with the real colors of a theme; "System" shows light and dark, cut diagonally.</summary>
    private static UIElement ThemeArt(string theme)
    {
        var art = new Grid { Height = 78 };
        if (theme == "system")
        {
            art.Children.Add(Preview(Skin.Snow));
            var dark = Preview(Skin.Midnight);
            art.Children.Add(dark);
            art.SizeChanged += (_, _) =>
            {
                double w = art.ActualWidth, h = art.ActualHeight;
                var g = new StreamGeometry();
                using (var c = g.Open()) { c.BeginFigure(new Point(w * 0.62, 0), true, true); c.LineTo(new Point(w, 0), false, false); c.LineTo(new Point(w, h), false, false); c.LineTo(new Point(w * 0.38, h), false, false); }
                dark.Clip = g;
            };
        }
        else art.Children.Add(Preview(Skin.PaletteFor(theme)));
        art.SizeChanged += (_, _) => art.Clip = new RectangleGeometry(new Rect(0, 0, art.ActualWidth, art.ActualHeight), 8, 8);
        return art;
    }

    private static FrameworkElement Preview(Palette p)
    {
        static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        bool vice = ReferenceEquals(p, Skin.ViceDay);
        var g = new Grid { Background = B(p.Bg) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var bars = new StackPanel { Margin = new Thickness(4, 7, 4, 0) };
        for (int i = 0; i < 3; i++)
            bars.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 0, 3), Background = B(i == 0 ? p.Accent2 : vice ? Color.FromArgb(110, 255, 255, 255) : p.LineStrong) });
        g.Children.Add(new Border { CornerRadius = new CornerRadius(5), Margin = new Thickness(5, 5, 0, 5), Background = B(vice ? p.Accent : p.Raised), Child = bars });
        var lines = new StackPanel { Margin = new Thickness(8, 9, 8, 0) };
        foreach (int w in new[] { 34, 60, 48 })
            lines.Children.Add(new Border { Height = 4, Width = w, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6), Background = B(w == 34 ? p.Text : p.Muted) });
        lines.Children.Add(new Border { Height = 8, Width = 30, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Background = B(p.Accent) });
        var card = new Border { CornerRadius = new CornerRadius(5), Margin = new Thickness(5), Background = B(p.Raised), Child = lines };
        Grid.SetColumn(card, 1);
        g.Children.Add(card);
        return g;
    }

    // ================================================================ Building blocks

    private static TextBlock Text(string text, double size, string brush, bool strong = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    /// <summary>A white card with an optional title above it; a thin line separates its rows.</summary>
    internal static UIElement Card(string? title, params UIElement[] rows)
    {
        var box = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        if (title != null)
        {
            var t = Text(title, 12.5, "TMutedBrush", true);
            t.Margin = new Thickness(4, 2, 0, 8);
            box.Children.Add(t);
        }
        var stack = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0)
            {
                var line = new Border { Height = 1 };
                line.SetResourceReference(Border.BackgroundProperty, "TLineBrush");
                stack.Children.Add(line);
            }
            stack.Children.Add(rows[i]);
        }
        box.Children.Add(new Border { Style = (Style)Application.Current.Resources["Card"], CornerRadius = new CornerRadius(18), Padding = new Thickness(20, 0, 18, 0), Child = stack });
        return box;
    }

    /// <summary>Label, a visible line of help, and the control. <paramref name="details"/> = the full story, when hovering the row.</summary>
    internal static UIElement Row(string label, string help, FrameworkElement control, string? details = null)
    {
        var g = new Grid { MinHeight = 58, Background = Brushes.Transparent };   // so the whole row, not only its text, shows the tip
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 9, 24, 9) };
        s.Children.Add(Text(label, 14, "TTextBrush"));
        var h = Text(help, 12.5, "TMutedBrush");
        h.Margin = new Thickness(0, 2, 0, 0);
        s.Children.Add(h);
        Grid.SetColumn(control, 1);
        control.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(control, label);
        g.Children.Add(s); g.Children.Add(control);
        if (details != null)
        {
            g.ToolTip = new ToolTip { Content = new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap, MaxWidth = 340 } };
            ToolTipService.SetInitialShowDelay(g, 500);
            ToolTipService.SetShowDuration(g, 30000);
        }
        return g;
    }

    internal static Button Button(string text, Action click)
    {
        var b = Dialogs.MakeButton(text, (Style)Application.Current.Resources["WanderButton"]);
        b.Margin = new Thickness(0);
        b.Click += (_, _) => click();
        return b;
    }

    private static FrameworkElement Segmented((string Value, string Label)[] options, string current, Action<string> onChange)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        string group = Guid.NewGuid().ToString();
        foreach (var (value, label) in options)
        {
            string v = value;
            var b = new RadioButton { Content = label, IsChecked = value == current, GroupName = group, Style = (Style)Application.Current.Resources["TextSegment"] };
            b.Checked += (_, _) => { onChange(v); _changed?.Invoke(); };
            sp.Children.Add(b);
        }
        return new Border { Style = (Style)Application.Current.Resources["SegTrack"], Child = sp };
    }

    /// <summary>A button showing the current choice and opening a menu with all of them (for long lists).</summary>
    private static FrameworkElement Choice((string Value, string Label)[] options, string current, Action<string> onChange)
    {
        string Label(string v) => options.FirstOrDefault(o => o.Value == v).Label ?? options[0].Label;
        var button = Dialogs.MakeButton(Label(current) + "  ▾", (Style)Application.Current.Resources["WanderButton"]);
        button.MinWidth = 150; button.Margin = new Thickness(0);
        button.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
            foreach (var (value, label) in options)
            {
                string v = value, l = label;
                var item = new MenuItem { Header = label, IsCheckable = false, FontWeight = value == current ? FontWeights.SemiBold : FontWeights.Normal };
                item.Click += (_, _) => { current = v; button.Content = l + "  ▾"; onChange(v); _changed?.Invoke(); };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        };
        return button;
    }

    /// <summary>Switch: 36 × 20 track, its knob slides (at once when Windows' animation effects are off).</summary>
    internal static ToggleButton Switch(bool on, Action<bool> onChange)
    {
        var t = new ToggleButton { IsChecked = on, Style = (Style)Application.Current.Resources["Switch"] };
        TranslateTransform? move = null;
        t.Loaded += (_, _) =>
        {
            if (move != null || t.Template.FindName("Knob", t) is not FrameworkElement knob) return;
            knob.RenderTransform = move = new TranslateTransform(t.IsChecked == true ? 16 : 0, 0);
        };
        void Slide()
        {
            double to = t.IsChecked == true ? 16 : 0;
            if (move == null) return;
            if (!Skin.AnimationsOn) { move.X = to; return; }
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        // Checked and Unchecked, not Click: a screen reader changes the state without a click
        void Changed() { Slide(); onChange(t.IsChecked == true); _changed?.Invoke(); }
        t.Checked += (_, _) => Changed();
        t.Unchecked += (_, _) => Changed();
        return t;
    }

    /// <summary>Fades an element in while it moves up into place.</summary>
    private static void Enter(UIElement e, double from)
    {
        if (!Skin.AnimationsOn) return;
        var move = new TranslateTransform(0, from);
        e.RenderTransform = move;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
    }

    /// <summary>Hidden until a change needs a restart, then offers it.</summary>
    private static UIElement RestartBar(Window w, Window owner)
    {
        var text = Text("", 13, "TTextBrush");
        text.VerticalAlignment = VerticalAlignment.Center; text.Margin = new Thickness(0, 0, 16, 0);
        var restart = Dialogs.MakeButton(Tr("Restart Wander"), (Style)Application.Current.Resources["AccentButton"]);
        restart.Margin = new Thickness(0);
        restart.Click += (_, _) =>
        {
            w.Close();
            owner.Dispatcher.BeginInvoke(new Action(() => { if (!AppRestart.Now()) Toast.Show(Tr("Could not restart Wander."), true); }));
        };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(restart, 1);
        g.Children.Add(text); g.Children.Add(restart);
        var bar = new Border { Style = (Style)Application.Current.Resources["Card"], CornerRadius = new CornerRadius(16), Padding = new Thickness(18, 10, 10, 10), Margin = new Thickness(28, 8, 24, 16), Child = g, Visibility = Visibility.Collapsed };
        _changed = () =>
        {
            if (!_needsRestart) return;      // everything else applies at once: nothing to ask
            text.Text = Tr("Restart Wander to apply the language.");
            if (bar.Visibility == Visibility.Visible) return;
            bar.Visibility = Visibility.Visible;
            Enter(bar, 14);
        };
        return bar;
    }
}
