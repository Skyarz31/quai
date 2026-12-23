using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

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
