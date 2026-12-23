using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// What is waiting for the user, at the bottom of the sidebar until it is done or hidden: a new version of Wander, and the administrator companion, a copy
/// in Program Files that only the Windows prompt can replace. One button each. A hidden card comes back with the next version.
/// </summary>
internal sealed class UpdateCards : StackPanel
{
    private readonly Action _update;
    private bool _asking;

    public UpdateCards(Action update)
    {
        _update = update;
        Margin = new Thickness(12, 0, 12, 0);
        VersionsWindow.AvailabilityChanged += Later;
        AdminCompanion.Changed += Later;
        Skin.Applied += Later;
        Later();
    }

    private void Later() => Dispatcher.BeginInvoke(Fill);

    /// <summary>The version of the companion to replace, or null when there is nothing to do. Tests: a pretended one.</summary>
    private static Version? OldCompanion() => App.Secondary
        ? Version.TryParse(Environment.GetEnvironmentVariable("WANDER_FAKE_COMPANION"), out var fake) ? fake : null
        : AdminCompanion.NeedsUpdate ? AdminCompanion.InstalledVersion ?? new Version(0, 0, 0) : null;

    private void Fill()
    {
        Children.Clear();
        var s = Core.AppSettings.Current;
        string mine = Updater.Current.ToString(3);
        if (VersionsWindow.Available is { } v && s.HiddenUpdate != v.ToString())
        {
            bool blue = Skin.BlueRail;      // there, the accent is the color of the sidebar itself
            Add(Tr("Update available"), Tr("Version {0}. Wander restarts by itself.", v), "\uE896", blue ? "TSelectBrush" : "TAccentBrush", blue ? new SolidColorBrush(Skin.Current.Text) : (Brush)Application.Current.Resources["TOnAccentBrush"],
                _ => _update(), () => s.HiddenUpdate = v.ToString());
        }
        if (OldCompanion() is { } old && s.CompanionReminder != mine)
            Add(Tr("Administrator companion to update"), old < Updater.Current ? Tr("Version {0} is installed. Windows will ask for your authorization.", old) : Tr("It does not know this copy of Wander. Windows will ask for your authorization."), "\uE83D", null, AdminNotice.OnYellow,
                async button =>
                {
                    if (_asking || App.Secondary) return;      // a test window never asks Windows
                    _asking = true; button.IsEnabled = false;
                    await SetupWindow.TurnAdminOn();
                    _asking = false;
                    Fill();
                }, () => s.CompanionReminder = mine);
    }

    private void Add(string title, string text, string glyph, string? back, Brush ink, Action<Button> go, Action hide)
    {
        var card = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 10, 12, 12), Margin = new Thickness(0, 6, 0, 2) };
        if (back != null) card.SetResourceReference(Border.BackgroundProperty, back); else card.Background = AdminNotice.Yellow;
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition());
        var icon = new TextBlock { Text = glyph, FontFamily = Skin.Icons, FontSize = 15, Foreground = ink, Margin = new Thickness(0, 2, 8, 0) };
        var name = new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = ink, TextWrapping = TextWrapping.Wrap };
        var close = new Button { Content = new TextBlock { Text = "\uE711", FontFamily = Skin.Icons, FontSize = 10, Foreground = ink }, Style = (Style)Application.Current.Resources["WanderButton"], Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Padding = new Thickness(5), Margin = new Thickness(4, -4, -6, 0), VerticalAlignment = VerticalAlignment.Top, ToolTip = Tr("Hide until the next version") };
        AutomationProperties.SetName(close, (string)close.ToolTip);
        close.Click += (_, _) => { hide(); Core.AppSettings.Notify(raise: false); Fill(); };
        var more = new TextBlock { Text = text, FontSize = 12, Foreground = ink, Opacity = 0.9, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 9) };
        var button = new Button { Content = new TextBlock { Text = Tr("Update"), FontWeight = FontWeights.SemiBold, Foreground = AdminNotice.OnYellow }, Style = (Style)Application.Current.Resources["WanderButton"], Background = Brushes.White, BorderBrush = Brushes.Transparent, Height = 32, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(button, title + ": " + Tr("Update"));
        button.Click += (_, _) => go(button);
        Grid.SetColumn(name, 1); Grid.SetColumn(close, 2);
        Grid.SetRow(more, 1); Grid.SetColumnSpan(more, 3);
        Grid.SetRow(button, 2); Grid.SetColumnSpan(button, 3);
        g.Children.Add(icon); g.Children.Add(name); g.Children.Add(close); g.Children.Add(more); g.Children.Add(button);
        card.Child = g;
        Children.Add(card);
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
    }
}
