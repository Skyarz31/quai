using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Wander.Views;

/// <summary>
/// The small movements of the interface: things arrive with a short fade and a slide of a few pixels, and leave faster than they came.
/// Nothing waits for them (the content is there and usable from the first frame), and they follow the Windows "animation effects" switch.
/// </summary>
internal static class Motion
{
    private static readonly IEasingFunction Out = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });
    private static IEasingFunction Frozen(EasingFunctionBase e) { e.Freeze(); return e; }

    private static DoubleAnimation Anim(double from, double to, int ms) =>
        new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Out, FillBehavior = FillBehavior.Stop };

    private static TranslateTransform Shift(UIElement e)
    {
        if (e.RenderTransform is TranslateTransform { IsFrozen: false } t) return t;
        t = new TranslateTransform();
        e.RenderTransform = t;
        return t;
    }

    /// <summary>Fades in from <paramref name="opacity"/>, sliding from (dx, dy) to its place.</summary>
    public static void Enter(UIElement e, double dx = 0, double dy = 0, int ms = 170, double opacity = 0)
    {
        if (!Skin.AnimationsOn) return;
        e.BeginAnimation(UIElement.OpacityProperty, Anim(opacity, 1, ms));
        var t = Shift(e);
        t.BeginAnimation(TranslateTransform.XProperty, dx == 0 ? null : Anim(dx, 0, ms));
        t.BeginAnimation(TranslateTransform.YProperty, dy == 0 ? null : Anim(dy, 0, ms));
    }

    /// <summary>
    /// Changes the colors of the whole application under a picture of what was there, which then fades: a new theme flows in instead of flashing.
    /// </summary>
    public static void CrossFade(Action change)
    {
        var covers = new List<(Panel Host, Image Cover)>();
        if (Skin.AnimationsOn)
            foreach (Window w in Application.Current.Windows)
            {
                if (!w.IsVisible || w.WindowState == WindowState.Minimized || w.Content is not Grid root || root.ActualWidth < 1 || root.ActualHeight < 1) continue;
                try
                {
                    var dpi = VisualTreeHelper.GetDpi(root);
                    var size = new Size(root.ActualWidth, root.ActualHeight);
                    var draw = new DrawingVisual();
                    using (var dc = draw.RenderOpen()) dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.Fill }, null, new Rect(size));
                    var shot = new RenderTargetBitmap((int)Math.Ceiling(size.Width * dpi.DpiScaleX), (int)Math.Ceiling(size.Height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                    shot.Render(draw);
                    shot.Freeze();
                    var cover = new Image { Source = shot, Stretch = Stretch.Fill, IsHitTestVisible = false };
                    Panel.SetZIndex(cover, 1000);
                    Grid.SetColumnSpan(cover, Math.Max(1, root.ColumnDefinitions.Count)); Grid.SetRowSpan(cover, Math.Max(1, root.RowDefinitions.Count));
                    root.Children.Add(cover);
                    covers.Add((root, cover));
                }
                catch { /* no picture (memory): the colors change at once */ }
            }
        change();
        foreach (var (host, cover) in covers) Leave(cover, () => host.Children.Remove(cover), ms: 260);
    }

    /// <summary>Fades out towards (dx, dy), then runs <paramref name="done"/> (at once when animations are off).</summary>
    public static void Leave(UIElement e, Action done, double dx = 0, double dy = 0, int ms = 120)
    {
        if (!Skin.AnimationsOn) { done(); return; }
        var fade = Anim(1, 0, ms);
        fade.Completed += (_, _) => done();
        var t = Shift(e);
        if (dx != 0) t.BeginAnimation(TranslateTransform.XProperty, Anim(0, dx, ms));
        if (dy != 0) t.BeginAnimation(TranslateTransform.YProperty, Anim(0, dy, ms));
        e.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}
