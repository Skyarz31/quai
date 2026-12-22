using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// The companion's own question before it uses administrator rights. It belongs to the elevated process: Windows does not let a normal program
/// click or type in it, so only the user can answer. "Refuse" is the default, and the answer after one minute.
/// </summary>
public sealed class AdminConfirm : Window
{
    private bool _allowed;

    public static bool Ask(AdminRequest request, uint asker)
    {
        var w = new AdminConfirm(request, asker);
        w.ShowDialog();
        return w._allowed;
    }

    private AdminConfirm(AdminRequest r, uint asker)
    {
        Title = "Wander";
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; Topmost = true;
        ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight; WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -20000; Top = -20000;   // placed once its size is known
        var ink = AdminNotice.OnYellow;
        TextBlock Line(string text, double size, FontWeight weight, double top) =>
            new() { Text = text, Foreground = ink, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Margin = new Thickness(0, top, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };

        var stack = new StackPanel();
        var head = new DockPanel();
        head.Children.Add(new TextBlock { Text = "\uE83D", FontFamily = Skin.Icons, FontSize = 22, Foreground = ink, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(Line(Tr("Use administrator rights?"), 18, FontWeights.SemiBold, 0));
        stack.Children.Add(head);
        stack.Children.Add(Line(AdminNotice.Describe(r), 14, FontWeights.SemiBold, 12));
        foreach (var place in Places(r)) stack.Children.Add(Line(place, 13, FontWeights.Normal, 4));
        stack.Children.Add(Line(Tr("Refuse if you did not just ask for this in Wander."), 13, FontWeights.Normal, 12));

        var refuse = Choice(Tr("Refuse"), false);
        var allow = Choice(Tr("Allow for {0} minutes", AdminCompanion.AgreedMinutes), true);
        refuse.IsCancel = true;
        refuse.Click += (_, _) => Close();
        allow.Click += (_, _) => { _allowed = true; Close(); };
        allow.IsEnabled = false; allow.Opacity = 0.55;    // a click meant for the window below must not land here
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(refuse); buttons.Children.Add(allow);
        stack.Children.Add(buttons);
        Content = new Border
        {
            Background = AdminNotice.Yellow, CornerRadius = new CornerRadius(14), Padding = new Thickness(22, 18, 22, 18), Margin = new Thickness(18), Child = stack, MinWidth = 380,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.4 },
        };
        AutomationProperties.SetName(this, Tr("Use administrator rights?"));

        var ready = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        ready.Tick += (_, _) => { ready.Stop(); allow.IsEnabled = true; allow.Opacity = 1; };
        var late = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        late.Tick += (_, _) => Close();
        Loaded += (_, _) =>
        {
            AdminNotice.PlaceOver(this, asker, true);
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            refuse.Focus();
            ready.Start(); late.Start();
        };
        Closed += (_, _) => { ready.Stop(); late.Stop(); };
    }

    /// <summary>Where it happens, in full: a name alone could hide the place.</summary>
    private static IEnumerable<string> Places(AdminRequest r)
    {
        foreach (var d in r.Paths.Select(p => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(p)) ?? p).Distinct(StringComparer.OrdinalIgnoreCase).Take(3)) yield return Tr("In: {0}", d);
        if (r.Kind == "rename") yield return Tr("New name: {0}", r.Name);
        else if (r.Dest.Length > 0) yield return Tr("To: {0}", r.Dest);
    }

    private static Button Choice(string text, bool strong)
    {
        var face = new FrameworkElementFactory(typeof(Border));
        face.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        face.SetValue(Border.PaddingProperty, new Thickness(16, 8, 16, 8));
        face.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
        face.SetValue(Border.BorderBrushProperty, AdminNotice.OnYellow);
        face.SetValue(Border.BackgroundProperty, strong ? AdminNotice.OnYellow : Brushes.Transparent);
        face.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        return new Button
        {
            Content = new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = strong ? AdminNotice.Yellow : AdminNotice.OnYellow },
            Template = new ControlTemplate(typeof(Button)) { VisualTree = face }, Cursor = Cursors.Hand, Margin = new Thickness(10, 0, 0, 0),
        };
    }
}
