using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

/// <summary>Settings: deliberately short. Everything applies immediately, except the language (next start); after any change a "Restart Quai" button appears.</summary>
public static class SettingsDialog
{
    /// <summary>Called after any change made in the dialog (shows the "Restart Quai" bar).</summary>
    private static Action? _changed;
    private static bool _needsRestart;

    public static void Show(Window owner)
    {
        var s = AppSettings.Current;
        var w = Dialogs.Create(owner, Tr("Settings"), 560);
        _needsRestart = false;
        var root = new StackPanel { Margin = new Thickness(24, 18, 24, 22) };

        root.Children.Add(Section(Tr("Appearance")));
        root.Children.Add(Row(Tr("Theme"), Segmented(new[] { ("vice", "Vice City"), ("system", Tr("System")), ("light", Tr("Light")), ("dark", Tr("Dark")) }, s.Theme,
            v => { s.Theme = v; Skin.ApplyFromSettings(); AppSettings.Notify(raise: false); }), Tr("Colors of the whole app. Vice City is the blue and pink of the GTA VI logo, System follows the Windows light/dark mode. Applies at once.")));
        root.Children.Add(Row(Tr("Density"), Segmented(new[] { ("comfortable", Tr("Comfortable")), ("compact", Tr("Compact")) }, s.Density,
            v => { s.Density = v; AppSettings.Notify(); }), Tr("Height of the rows in file lists. Compact fits more files on screen.")));
        root.Children.Add(Row(Tr("Interface size"), Segmented(new[] { ("100", "100 %"), ("115", "115 %"), ("130", "130 %"), ("150", "150 %") }, s.UiScale.ToString(),
            v => { s.UiScale = int.Parse(v); AppSettings.Notify(); }), Tr("Scales every text and control of Quai (100 to 150 %). Applies at once.")));
        var langs = new List<(string, string)> { ("auto", Tr("System")) };
        langs.AddRange(Loc.Languages.Select(l => (l.Code, l.Name)));
        root.Children.Add(Row(Tr("Language"), Choice(langs.ToArray(), s.Language,
            v => { s.Language = v; AppSettings.Notify(raise: false); _needsRestart = true; }), Tr("Language of menus and messages. System follows the Windows display language. Applies after restarting Quai.")));

        root.Children.Add(Section(Tr("Files")));
        root.Children.Add(Row(Tr("Show hidden files"), Switch(s.ShowHidden, on => { s.ShowHidden = on; AppSettings.Notify(); }), Tr("Shows files and folders marked as hidden. Same as Ctrl+H in any folder.")));
        root.Children.Add(Row(Tr("Show file extensions"), Switch(s.ShowExtensions, on => { s.ShowExtensions = on; AppSettings.Notify(); }), Tr("Shows .txt, .jpg… at the end of file names. Same as the View menu.")));
        root.Children.Add(Row(Tr("Open items with a single click"), Switch(s.SingleClick, on => { s.SingleClick = on; AppSettings.Notify(raise: false); }), Tr("One click opens a file or folder instead of two. To select without opening, use the arrow keys or Ctrl+click.")));
        root.Children.Add(Row(Tr("Ask before moving to the Recycle Bin"), Switch(s.ConfirmRecycle, on => { s.ConfirmRecycle = on; AppSettings.Notify(raise: false); }), Tr("Shows a confirmation each time you delete to the Recycle Bin. Off by default because the Recycle Bin can be undone with Ctrl+Z.")));
        root.Children.Add(Row(Tr("Calculate folder sizes"), Switch(s.FolderSizes, on => { s.FolderSizes = on; AppSettings.Notify(); }), Tr("Fills the Size column of folders with their total size. It is computed in the background when you open a folder, reads the folder's content from disk (slower on huge folders) and is cached until the folder changes.")));
        root.Children.Add(Row(Tr("Verify copies with a checksum"), Switch(s.VerifyCopies, on => { s.VerifyCopies = on; AppSettings.Notify(raise: false); }), Tr("Slower, but a copy that differs from the original is never accepted. Moves between drives are verified before the original is deleted.")));

        root.Children.Add(Section("Windows"));
        var startup = Switch(StartupRegistration.IsEnabled(), on =>
        {
            if (!StartupRegistration.Set(on)) Toast.Show(Tr("Could not change the startup setting."), true);
        });
        root.Children.Add(Row(Tr("Start Quai with Windows"), startup, Tr("Off by default. When on, Quai adds a single entry to your session (HKCU\\…\\Run), without administrator rights; turn it off here to remove it.")));

        var dh = new Quai.Services.DefaultHandler();
        var defaultFolders = Switch(dh.IsEnabled(), on =>
        {
            string? exe = Environment.ProcessPath;
            bool ok = exe != null && (on ? dh.Enable(exe) : dh.Disable());
            if (!ok) Toast.Show(Tr("Could not change the folder association."), true);
            else { s.DefaultHandler = on; AppSettings.Notify(raise: false); }
        });
        root.Children.Add(Row(Tr("Open folders with Quai"), defaultFolders, Tr("Off by default. When on, Quai becomes the default action for folders and drives for programs that open them (keys HKCU\\Software\\Classes\\Directory and Drive, no administrator rights). Turn it off here to restore everything exactly as before. Win+E, the desktop and the taskbar stay with Windows Explorer.")));

        root.Children.Add(Row(Tr("Open and Save windows in Quai"), Switch(s.QuaiFileDialogs, on => { s.QuaiFileDialogs = on; AppSettings.Notify(raise: false); if (on) DialogCatcher.Start(); else DialogCatcher.Stop(); }),
            Tr("On by default, while Quai runs. When a program (Chrome, Word…) opens the Windows Open, Save as or Select folder window, Quai shows its own in its place and hands your choice back to it. Nothing is installed in the programs and nothing is written to Windows. Programs running as administrator keep the Windows window.")));

        root.Children.Add(Section(Tr("Updates")));
        root.Children.Add(Row(Tr("Check for new versions automatically"), Switch(s.CheckUpdates, on => { s.CheckUpdates = on; AppSettings.Notify(raise: false); }), Tr("One anonymous request to api.github.com at most every 12 hours, to see whether a newer release exists. Nothing is installed without your click.")));
        var versions = Dialogs.MakeButton(Tr("Versions and updates…"), (Style)Application.Current.Resources["QuaiButton"]);
        versions.Margin = new Thickness(0, 4, 0, 0); versions.HorizontalAlignment = HorizontalAlignment.Left;
        versions.Click += (_, _) => { w.Close(); (owner as MainWindow)?.ShowVersionsFromSettings(); };
        root.Children.Add(versions);

        root.Children.Add(Section(Tr("About")));
        root.Children.Add(Note(Tr("Quai {0} · no telemetry, no account.", Updater.Current) + "\n" + Tr("Settings: {0}", AppSettings.FilePath)));

        // Footer, always visible: the "Restart Quai" offer (after a change) and Close.
        var close = Dialogs.MakeButton(Tr("Close"), (Style)Application.Current.Resources["AccentButton"], true, true);
        close.Click += (_, _) => w.Close();
        var restartText = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 13, Margin = new Thickness(0, 0, 12, 0) };
        var restart = Dialogs.MakeButton(Tr("Restart Quai"), (Style)Application.Current.Resources["QuaiButton"]);
        restart.Click += (_, _) =>
        {
            w.Close();
            owner.Dispatcher.BeginInvoke(new Action(() => { if (!AppRestart.Now()) Toast.Show(Tr("Could not restart Quai."), true); }));
        };
        var bar = new Grid { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 12, 0) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(restart, 1);
        bar.Children.Add(restartText); bar.Children.Add(restart);
        _changed = () =>
        {
            restartText.Text = _needsRestart ? Tr("Restart Quai to apply the language.") : Tr("Changes are saved and applied. Restart Quai to start fresh with them.");
            bar.Visibility = Visibility.Visible;
        };
        var footer = new Grid { Margin = new Thickness(24, 10, 24, 18) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(close, 1);
        footer.Children.Add(bar); footer.Children.Add(close);
        root.Margin = new Thickness(24, 18, 24, 4);
        var footerBox = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = footer };
        footerBox.SetResourceReference(Border.BorderBrushProperty, "TLineBrush");
        var layout = new DockPanel();
        DockPanel.SetDock(footerBox, Dock.Bottom);
        layout.Children.Add(footerBox);
        layout.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root, MaxHeight = Math.Max(360, owner.ActualHeight - 130) });
        w.Content = layout;
        w.Closed += (_, _) => _changed = null;
        if (Environment.GetCommandLineArgs().Contains("--show-restart")) w.Loaded += (_, _) => _changed?.Invoke();
        w.ShowDialog();
    }

    private static UIElement Section(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        return t;
    }

    private static UIElement Note(string text)
    {
        var t = Dialogs.Muted(text, 12);
        t.Margin = new Thickness(0, 2, 0, 4);
        t.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
        return t;
    }

    private static UIElement Row(string label, UIElement control, string? help = null)
    {
        var g = new Grid { MinHeight = 36, Margin = new Thickness(0, 2, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        Grid.SetColumn((FrameworkElement)control, 1);
        ((FrameworkElement)control).VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(t); g.Children.Add(control);
        if (help != null)
        {
            g.Background = Brushes.Transparent;   // so the whole row, not only its text, shows the tip
            g.ToolTip = new ToolTip { Content = new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, MaxWidth = 340 } };
            ToolTipService.SetInitialShowDelay(g, 250);
            ToolTipService.SetShowDuration(g, 30000);
        }
        return g;
    }

    private static UIElement Segmented((string Value, string Label)[] options, string current, Action<string> onChange)
    {
        var track = new Border { Style = (Style)Application.Current.Resources["SegTrack"] };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var buttons = new List<ToggleButton>();
        foreach (var (value, label) in options)
        {
            var b = new ToggleButton
            {
                Content = label, IsChecked = value == current, Style = (Style)Application.Current.Resources["Segment"],
                FontFamily = Skin.Font, Width = double.NaN, MinWidth = 70, Padding = new Thickness(12, 0, 12, 0), FontSize = 13,
            };
            string v = value;
            b.Click += (_, _) => { foreach (var o in buttons) o.IsChecked = ReferenceEquals(o, b); onChange(v); _changed?.Invoke(); };
            buttons.Add(b); sp.Children.Add(b);
        }
        track.Child = sp;
        return track;
    }

    /// <summary>A button showing the current choice and opening a menu with all of them (for long lists).</summary>
    private static UIElement Choice((string Value, string Label)[] options, string current, Action<string> onChange)
    {
        string Label(string v) => options.FirstOrDefault(o => o.Value == v).Label ?? options[0].Label;
        var button = Dialogs.MakeButton(Label(current) + "  ▾", (Style)Application.Current.Resources["QuaiButton"]);
        button.MinWidth = 150;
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

    /// <summary>Switch: 32 × 18 track, 12 × 12 thumb (like Terminus).</summary>
    private static ToggleButton Switch(bool on, Action<bool> onChange)
    {
        var t = new ToggleButton { IsChecked = on, Cursor = System.Windows.Input.Cursors.Hand, Focusable = true };
        var track = new FrameworkElementFactory(typeof(Border), "Track");
        track.SetValue(Border.WidthProperty, 36.0); track.SetValue(Border.HeightProperty, 20.0);
        track.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        track.SetResourceReference(Border.BackgroundProperty, "TLineStrongBrush");
        var knob = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse), "Knob");
        knob.SetValue(FrameworkElement.WidthProperty, 14.0); knob.SetValue(FrameworkElement.HeightProperty, 14.0);
        knob.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        knob.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 0, 0, 0));
        knob.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TThumbBrush");
        track.AppendChild(knob);
        var tpl = new ControlTemplate(typeof(ToggleButton)) { VisualTree = track };
        var chk = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        chk.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("TAccentBrush"), "Track"));
        chk.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "Knob"));
        chk.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 3, 0), "Knob"));
        chk.Setters.Add(new Setter(System.Windows.Shapes.Shape.FillProperty, new DynamicResourceExtension("TOnAccentBrush"), "Knob"));
        tpl.Triggers.Add(chk);
        t.Template = tpl;
        t.Click += (_, _) => { onChange(t.IsChecked == true); _changed?.Invoke(); };
        return t;
    }
}
