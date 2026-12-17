using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Quai.Core;

namespace Quai.Views;

/// <summary>The colors of a theme (exact values from Terminus: see docs/DESIGN.md).</summary>
public sealed record Palette(
    string Name, bool Dark,
    Color Bg, Color Panel, Color Raised, Color Hover, Color Line, Color LineStrong,
    Color Text, Color Muted, Color Faint, Color Accent, Color OnAccent,
    Color Danger, Color Warn, Color Ok, Color Thumb, Color Accent2);

public static class Skin
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Microsoft JhengHei UI, Malgun Gothic");
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static readonly Palette Snow = new("snow", false,
        C("F6F6F9"), C("ECECF1"), C("FFFFFF"), C("E5E5EB"), C("E0E0E7"), C("C6C6CE"),
        C("1D1D1F"), C("6C6C72"), C("9B9BA3"), C("0071E3"), C("FFFFFF"),
        C("E5372E"), C("B38600"), C("248A3D"), C("FFFFFF"), C("0071E3"));

    public static readonly Palette Midnight = new("midnight", true,
        C("1C1C1E"), C("252527"), C("2C2C2E"), C("3A3A3C"), C("38383B"), C("545458"),
        C("F5F5F7"), C("9A9AA1"), C("68686E"), C("0A84FF"), C("FFFFFF"),
        C("FF453A"), C("FFD60A"), C("30D158"), C("636366"), C("0A84FF"));

    // Vice City = the two colors of the GTA VI logo, blue #395FCE and pink #FF8395, on a deep navy (night) or a pale blue-white (day).
    // Flat and muted: no neon, no glow, no purple. The accent is the pink at night and the blue by day (the pink is too light for text on white).
    public static readonly Palette ViceDay = new("vice-day", false,
        C("F6F8FF"), C("ECF0FC"), C("FFFFFF"), C("E3E9FA"), C("DDE3F5"), C("C3CCE8"),
        C("14193A"), C("566090"), C("8791BA"), C("395FCE"), C("FFFFFF"),
        C("C23A2E"), C("B26A00"), C("1E8A6E"), C("FFFFFF"), C("FF8395"));

    public static readonly Palette ViceNight = new("vice-night", true,
        C("0D1128"), C("141A3D"), C("1B2350"), C("28336B"), C("2A3466"), C("44509A"),
        C("F6F7FF"), C("A9B2DC"), C("7882B5"), C("FF8395"), C("2A0A14"),
        C("F0614F"), C("F2B35E"), C("5CC8A8"), C("5B67B0"), C("395FCE"));

    public static Palette Current { get; private set; } = ViceNight;
    public static bool Dark => Current.Dark;

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString("#" + hex);
    private static Color A(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>True if Windows is in dark theme for applications.</summary>
    public static bool SystemIsDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return true; }
    }

    /// <summary>Quai has no animation at all (the owner's rule): the loading skeleton and the gauges are static, whatever Windows says.</summary>
    public static bool AnimationsOn => false;

    /// <summary>
    /// The gauge's sheen (determinate) and glide (indeterminate) are started here rather than by a template trigger: they are loading
    /// indicators, the only animations the app keeps, and they follow the system's "animation effects" switch.
    /// </summary>
    public static void RegisterGauge() =>
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ProgressBar), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (!AnimationsOn || s is not System.Windows.Controls.ProgressBar pb || pb.Template == null) return;
            void Run(string part, double seconds, bool ease)
            {
                if (pb.Template.FindName(part, pb) is not System.Windows.Controls.Border b || b.Background is not LinearGradientBrush brush) return;
                var move = new TranslateTransform(-1, 0);
                var live = brush.Clone();   // brushes of a template are frozen: animate a copy
                live.RelativeTransform = move;
                b.Background = live;
                var anim = new System.Windows.Media.Animation.DoubleAnimation(-1, 1, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
                if (ease) anim.EasingFunction = new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut };
                move.BeginAnimation(TranslateTransform.XProperty, anim);
            }
            Run("Sheen", 1.8, false);
            Run("Glide", 1.3, true);
        }));

    public static void ApplyFromSettings()
    {
        Apply(PaletteFor(AppSettings.Current.Theme));
    }

    /// <summary>
    /// The 4 themes:
    ///   vice   = Vice City, the Terminus identity (blue #395FCE and pink #FF8395 on navy);
    ///   system = follows Windows (neutral Dark or Light);
    ///   light  = neutral Light; dark = neutral Dark (gray/black, no Vice City tint).
    /// </summary>
    public static Palette PaletteFor(string theme) => theme switch
    {
        "vice" => ViceNight,
        "light" => Snow,
        "dark" => Midnight,
        _ => SystemIsDark() ? Midnight : Snow,
    };

    public static void Apply(Palette p)
    {
        bool dark = p.Dark;
        Current = p;
        var res = Application.Current.Resources;
        void Set(string key, Color color)
        {
            res[key + "Brush"] = Freeze(color);
            res[key + "Color"] = color;
        }
        Set("TBg", p.Bg); Set("TPanel", p.Panel); Set("TRaised", p.Raised); Set("THover", p.Hover);
        Set("TLine", p.Line); Set("TLineStrong", p.LineStrong);
        Set("TText", p.Text); Set("TMuted", p.Muted); Set("TFaint", p.Faint);
        Set("TAccent", p.Accent); Set("TOnAccent", p.OnAccent);
        Set("TDanger", p.Danger); Set("TWarn", p.Warn); Set("TOk", p.Ok);
        Set("TThumb", p.Thumb); Set("TAccent2", p.Accent2);
        var grad = new LinearGradientBrush(p.Accent, p.Accent2, 0);
        grad.Freeze();
        res["TAccentGradBrush"] = grad;
        Set("TSelect", A(p.Accent, dark ? (byte)46 : (byte)26));
        Set("TSection", A(p.Accent, dark ? (byte)26 : (byte)16));
        Set("TOverlay", A(p.Text, dark ? (byte)14 : (byte)9));
        Set("TWarnSoft", A(p.Warn, 46)); Set("TOkSoft", A(p.Ok, 40)); Set("TDangerSoft", A(p.Danger, 34));
        Set("TSmoke", A(Colors.Black, dark ? (byte)160 : (byte)90));
        Set("TSelection", A(p.Accent, 120));
        res["TFont"] = Font;
        res["TIcons"] = Icons;
    }

    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key + "Brush"];
}
