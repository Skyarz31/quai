using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Wander.Views;

/// <summary>Brief message at the bottom of the window (errors and discreet confirmations). Never blocking.</summary>
public static class Toast
{
    private static Panel? _host;
    private static Border? _current;
    private static DispatcherTimer? _timer;

    public static void Attach(Panel host) => _host = host;

    /// <param name="seconds">How long it stays (0: 3 s, 6 s for an error).</param>
    /// <param name="warn">Yellow: administrator rights were used.</param>
    /// <param name="onClick">When set, a click on the message runs it (and closes the message).</param>
    public static void Show(string message, bool error = false, double seconds = 0, Action? onClick = null, bool warn = false)
    {
        if (_host == null) return;
        void Do()
        {
            var host = _host!;
            if (_current != null) host.Children.Remove(_current);
            var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 520, FontSize = 13 };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TTextBrush");
            var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 10, 0) };
            bar.SetResourceReference(Border.BackgroundProperty, error ? "TDangerBrush" : "TAccentBrush");
            var row = new DockPanel();
            DockPanel.SetDock(bar, Dock.Left);
            row.Children.Add(bar);
            row.Children.Add(text);
            var b = new Border
            {
                Child = row, Padding = new Thickness(14, 10, 16, 10), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 44),
                Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["SoftShadow"],
            };
            b.SetResourceReference(Border.BackgroundProperty, "TRaisedBrush");
            b.SetResourceReference(Border.BorderBrushProperty, "TLineStrongBrush");
            if (warn) { b.Background = b.BorderBrush = AdminNotice.Yellow; text.Foreground = bar.Background = AdminNotice.OnYellow; }
            Panel.SetZIndex(b, 100);
            if (onClick != null)
            {
                b.Cursor = System.Windows.Input.Cursors.Hand;
                b.MouseLeftButtonUp += (_, _) => { host.Children.Remove(b); if (_current == b) _current = null; onClick(); };
            }
            host.Children.Add(b);
            _current = b;
            _timer?.Stop();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds > 0 ? seconds : error ? 6 : 3) };
            _timer.Tick += (_, _) => { _timer.Stop(); if (_current == b) { host.Children.Remove(b); _current = null; } };
            _timer.Start();
        }
        if (Application.Current.Dispatcher.CheckAccess()) Do();
        else Application.Current.Dispatcher.BeginInvoke(Do);
    }
}
