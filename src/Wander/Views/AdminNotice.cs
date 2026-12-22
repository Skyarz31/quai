using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// The yellow message shown by the administrator companion itself each time it uses its rights, at the bottom of the window that asked.
/// It never takes the keyboard. Because the companion shows it, an action cannot be asked in silence.
/// </summary>
public sealed class AdminNotice : Window
{
    /// <summary>The same yellow in every theme: administrator rights must be noticed.</summary>
    internal static readonly Brush Yellow = Frozen(0xFF, 0xD6, 0x0A), PaleYellow = Frozen(0xFF, 0xEF, 0xA8), OnYellow = Frozen(0x2B, 0x22, 0x00);
    private static Brush Frozen(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

    private static AdminNotice? _current;
    private readonly TextBlock _text;
    private readonly DispatcherTimer _timer = new();
    private uint _asker;

    public static void Show(AdminRequest request, AdminAnswer? answer, uint asker)
    {
        string what = Describe(request);
        string message = answer == null ? Tr("Using administrator rights: {0}", what)
            : answer.Ok ? Tr("Done with administrator rights: {0}", what)
            : Tr("Not done, even with administrator rights: {0}", what) + "\n" + answer.Error;
        if (_current == null) { _current = new AdminNotice(asker); _current.Closed += (_, _) => _current = null; _current._text.Text = message; _current.Show(); }
        _current._asker = asker;   // the message on screen may be about another window
        _current._text.Text = message;
        _current.Place();
        _current.StayFor(answer == null ? 60 : answer.Ok ? 5 : 9);
    }

    internal static string Describe(AdminRequest r)
    {
        string action = r.Kind switch
        {
            "recycle" => Tr("Moving to Recycle Bin"), "delete" => Tr("Delete"), "copy" => Tr("Copy"), "move" => Tr("Move"), "rename" => Tr("Rename"),
            "folder" => Tr("New folder"), _ => Tr("New file"),
        };
        var names = r.Paths.Count > 0 ? r.Paths.Select(p => Path.GetFileName(Path.TrimEndingDirectorySeparator(p))).ToList() : new() { r.Name };
        return action + " · " + string.Join(", ", names.Take(3)) + (names.Count > 3 ? " " + Tr("(+{0} more)", names.Count - 3) : "");
    }

    private AdminNotice(uint asker)
    {
        _asker = asker;
        Title = "Wander";
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight; WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -20000; Top = -20000;   // placed once its size is known
        var dark = OnYellow;
        _text = new TextBlock { Foreground = dark, FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 520, VerticalAlignment = VerticalAlignment.Center };
        var shield = new TextBlock { Text = "\uE83D", FontFamily = Skin.Icons, FontSize = 20, Foreground = dark, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        var row = new DockPanel();
        row.Children.Add(shield); row.Children.Add(_text);
                Content = new Border
        {
            Background = Yellow, CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 13, 20, 13), Margin = new Thickness(16), Child = row,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.35 },
        };
        _timer.Tick += (_, _) => { _timer.Stop(); var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)); fade.Completed += (_, _) => Close(); BeginAnimation(OpacityProperty, fade); };
        SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; SetWindowLongW(h, -20, GetWindowLongW(h, -20) | 0x08000000 /* NOACTIVATE */ | 0x80 /* TOOLWINDOW */); };
        Loaded += (_, _) => { Place(); BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))); };
    }

    private void StayFor(double seconds)
    {
        _timer.Stop(); BeginAnimation(OpacityProperty, null); Opacity = 1;
        _timer.Interval = TimeSpan.FromSeconds(seconds); _timer.Start();
    }

    /// <summary>Bottom centre of the asking window, in screen pixels (the work area of the main screen when it has none).</summary>
    private void Place() => PlaceOver(this, _asker, false);

    internal static void PlaceOver(Window window, uint asker, bool centre)
    {
        var h = new WindowInteropHelper(window).Handle;
        if (h == IntPtr.Zero || !window.IsLoaded) return;
        window.UpdateLayout();
        RECT r = default;
        try { using var p = Process.GetProcessById((int)asker); if (p.MainWindowHandle != IntPtr.Zero) GetWindowRect(p.MainWindowHandle, out r); } catch { }
        GetWindowRect(h, out var me);
        int w = me.R - me.L, t = me.B - me.T;
        if (r.R <= r.L || r.L <= -30000) SystemParametersInfoW(0x30 /* GETWORKAREA */, 0, ref r, 0);
        SetWindowPos(h, new IntPtr(-1), r.L + (r.R - r.L - w) / 2, centre ? r.T + (r.B - r.T - t) / 2 : r.B - t - 36, 0, 0, 0x1 | 0x10 /* NOSIZE | NOACTIVATE */);
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint a, ref RECT r, uint f);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(IntPtr h, int i, int v);
}
