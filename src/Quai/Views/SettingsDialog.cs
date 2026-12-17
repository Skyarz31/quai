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

/// <summary>Settings: deliberately short. Everything applies immediately, except the language (next start).</summary>
public static class SettingsDialog
{
    public static void Show(Window owner)
    {
        var s = AppSettings.Current;
        var w = Dialogs.Create(owner, Tr("Settings"), 560);
        var root = new StackPanel { Margin = new Thickness(24, 18, 24, 22) };

        root.Children.Add(Section(Tr("Appearance")));
        root.Children.Add(Row(Tr("Theme"), Segmented(new[] { ("vice", "Vice City"), ("system", Tr("System")), ("light", Tr("Light")), ("dark", Tr("Dark")) }, s.Theme,
            v => { s.Theme = v; Skin.ApplyFromSettings(); AppSettings.Notify(raise: false); })));
        root.Children.Add(Row(Tr("Density"), Segmented(new[] { ("comfortable", Tr("Comfortable")), ("compact", Tr("Compact")) }, s.Density,
            v => { s.Density = v; AppSettings.Notify(); })));
        root.Children.Add(Row(Tr("Interface size"), Segmented(new[] { ("100", "100 %"), ("115", "115 %"), ("130", "130 %"), ("150", "150 %") }, s.UiScale.ToString(),
            v => { s.UiScale = int.Parse(v); AppSettings.Notify(); })));
        var langs = new List<(string, string)> { ("auto", Tr("Auto")) };
        langs.AddRange(Loc.Languages.Select(l => (l.Code, l.Name)));
        root.Children.Add(Row(Tr("Language"), Segmented(langs.ToArray(), s.Language,
            v => { s.Language = v; AppSettings.Notify(raise: false); Toast.Show(Tr("Restart Quai to apply the language.")); })));

        root.Children.Add(Section(Tr("Files")));
        root.Children.Add(Row(Tr("Show hidden files"), Switch(s.ShowHidden, on => { s.ShowHidden = on; AppSettings.Notify(); })));
        root.Children.Add(Row(Tr("Show file extensions"), Switch(s.ShowExtensions, on => { s.ShowExtensions = on; AppSettings.Notify(); })));
        root.Children.Add(Row(Tr("Calculate folder sizes"), Switch(s.FolderSizes, on => { s.FolderSizes = on; AppSettings.Notify(); })));
        root.Children.Add(Row(Tr("Verify copies with a checksum"), Switch(s.VerifyCopies, on => { s.VerifyCopies = on; AppSettings.Notify(raise: false); })));
        root.Children.Add(Note(Tr("Slower, but a copy that differs from the original is never accepted. Moves between drives are verified before the original is deleted.")));

        root.Children.Add(Section("Windows"));
        var startup = Switch(StartupRegistration.IsEnabled(), on =>
        {
            if (!StartupRegistration.Set(on)) Toast.Show(Tr("Could not change the startup setting."), true);
        });
        root.Children.Add(Row(Tr("Start Quai with Windows"), startup));
        root.Children.Add(Note(Tr("Off by default. When on, Quai adds a single entry to your session (HKCU\\…\\Run), without administrator rights; turn it off here to remove it.")));

        var dh = new Quai.Services.DefaultHandler();
        var defaultFolders = Switch(dh.IsEnabled(), on =>
        {
            string? exe = Environment.ProcessPath;
            bool ok = exe != null && (on ? dh.Enable(exe) : dh.Disable());
            if (!ok) Toast.Show(Tr("Could not change the folder association."), true);
            else { s.DefaultHandler = on; AppSettings.Notify(raise: false); }
        });
        root.Children.Add(Row(Tr("Open folders with Quai"), defaultFolders));
        root.Children.Add(Note(Tr("Off by default. When on, Quai becomes the default action for folders and drives for programs that open them (keys HKCU\\Software\\Classes\\Directory and Drive, no administrator rights). Turn it off here to restore everything exactly as before. Win+E, the desktop and the taskbar stay with Windows Explorer.")));

        root.Children.Add(Section(Tr("Updates")));
        root.Children.Add(Row(Tr("Check for new versions automatically"), Switch(s.CheckUpdates, on => { s.CheckUpdates = on; AppSettings.Notify(raise: false); })));
        root.Children.Add(Note(Tr("One anonymous request to api.github.com at most every 12 hours, to see whether a newer release exists. Nothing is installed without your click.")));
        var versions = Dialogs.MakeButton(Tr("Versions and updates…"), (Style)Application.Current.Resources["QuaiButton"]);
        versions.Margin = new Thickness(0, 4, 0, 0); versions.HorizontalAlignment = HorizontalAlignment.Left;
        versions.Click += (_, _) => { w.Close(); (owner as MainWindow)?.ShowVersionsFromSettings(); };
        root.Children.Add(versions);

        root.Children.Add(Section(Tr("About")));
        root.Children.Add(Note(Tr("Quai {0} · no telemetry, no account.", Updater.Current) + "\n" + Tr("Settings: {0}", AppSettings.FilePath)));

        var close = Dialogs.MakeButton(Tr("Close"), (Style)Application.Current.Resources["AccentButton"], true, true);
        close.HorizontalAlignment = HorizontalAlignment.Right; close.Margin = new Thickness(0, 18, 0, 0);
        close.Click += (_, _) => w.Close();
        root.Children.Add(close);
        w.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root, MaxHeight = Math.Max(420, owner.ActualHeight - 60) };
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

    private static UIElement Row(string label, UIElement control)
    {
        var g = new Grid { MinHeight = 36, Margin = new Thickness(0, 2, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        Grid.SetColumn((FrameworkElement)control, 1);
        ((FrameworkElement)control).VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(t); g.Children.Add(control);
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
            b.Click += (_, _) => { foreach (var o in buttons) o.IsChecked = ReferenceEquals(o, b); onChange(v); };
            buttons.Add(b); sp.Children.Add(b);
        }
        track.Child = sp;
        return track;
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
        t.Click += (_, _) => onChange(t.IsChecked == true);
        return t;
    }
}
