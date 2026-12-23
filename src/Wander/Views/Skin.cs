using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Wander.Core;

namespace Wander.Views;

/// <summary>The colors of a theme (exact values from Terminus: see docs/DESIGN.md).</summary>
public sealed record Palette(
    string Name, bool Dark,
    Color Bg, Color Panel, Color Raised, Color Hover, Color Line, Color LineStrong,
    Color Text, Color Muted, Color Faint, Color Accent, Color OnAccent,
    Color Danger, Color Warn, Color Ok, Color Thumb, Color Accent2,
    Color? Select = null, Color? Fill = null, Color? Link = null);

public static class Skin
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Microsoft JhengHei UI, Malgun Gothic");
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static readonly Palette Snow = new("snow", false,
        C("F6F6F9"), C("ECECF1"), C("FFFFFF"), C("E5E5EB"), C("E0E0E7"), C("C6C6CE"),
        C("1D1D1F"), C("66666C"), C("74747C"), C("0071E3"), C("FFFFFF"),
        C("E5372E"), C("946F00"), C("248A3D"), C("FFFFFF"), C("0071E3"));

    public static readonly Palette Midnight = new("midnight", true,
        C("1C1C1E"), C("252527"), C("2C2C2E"), C("3A3A3C"), C("38383B"), C("545458"),
        C("F5F5F7"), C("A2A2A9"), C("8E8E96"), C("0A84FF"), C("FFFFFF"),
        C("FF453A"), C("FFD60A"), C("30D158"), C("636366"), C("0A84FF"));

    // Vice City = the two colors of the GTA VI logo: blue #395FCE and pink #FF8395. Light and flat (no neon, no glow, no purple, no dark navy):
    // a pale blue window, white cards, blue for everything that is "active" (links, sort arrow, buttons, focus), pink for selection and gradients.
    public static readonly Palette ViceDay = new("vice-day", false,
        C("E4EBFF"), C("D3DEFC"), C("FFFFFF"), C("D9E3FF"), C("C3D1F5"), C("97ACE6"),
        C("101B45"), C("45558F"), C("6071AB"), C("395FCE"), C("FFFFFF"),
        C("C23A2E"), C("A86200"), C("1E8A6E"), C("395FCE"), C("FF8395"),
        Select: Color.FromArgb(66, 0xFF, 0x83, 0x95));

    public static readonly Palette ViceNight = ViceDay;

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

    /// <summary>Animations (loading indicators, popups) follow the Windows "animation effects" switch.</summary>
    public static bool AnimationsOn => SystemParameters.ClientAreaAnimation;

    /// <summary>
    /// The gauge's sheen (determinate) and glide (indeterminate) are started here rather than by a template trigger: they are loading
    /// indicators, and they follow the system's "animation effects" switch.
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

    /// <summary>Whether the buttons of the bars can take the keyboard (styles IconButton, IconToggle and Segment).</summary>
    public static void KeyNav(bool on)
    {
        var r = Application.Current.Resources;
        if (r["TKeyNav"] is not bool now || now != on) r["TKeyNav"] = on;
    }

    public static void ApplyFromSettings()
    {
        Apply(Accents.Over(PaletteFor(AppSettings.Current.Theme), AppSettings.Current.Accent));
    }

    /// <summary>
    /// The 4 themes:
    ///   vice   = Vice City, the Terminus identity (light blue #395FCE and pink #FF8395);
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
        Color Read(Color c) => Accents.Readable(c, p);
        var res = Application.Current.Resources;
        void Set(string key, Color color)
        {
            res[key + "Brush"] = Freeze(color);
            res[key + "Color"] = color;
        }
        Set("TBg", p.Bg); Set("TPanel", p.Panel); Set("TRaised", p.Raised); Set("THover", p.Hover);
        Set("TLine", p.Line); Set("TLineStrong", p.LineStrong);
        Set("TText", p.Text); Set("TMuted", Read(p.Muted)); Set("TFaint", Read(p.Faint));
        Set("TAccent", p.Accent); Set("TOnAccent", p.OnAccent);
        bool vice = p.Name.StartsWith("vice", StringComparison.Ordinal);
        // White text on a filled button, or colored text on a card, needs a contrast of 4.5: the vivid tones are not enough, hence these
        // darker (fills) and lighter (texts) variants. Same values as SZ Uninstaller.
        Set("TFill", p.Fill ?? (dark ? C("0868D2") : p.Accent)); Set("TDangerFill", vice ? p.Danger : C("D32F26"));
        Set("TLink", Read(p.Link ?? (dark ? C("6CB4FF") : vice ? p.Accent : C("0060C2"))));
        Set("TDanger", Read(dark ? C("FF6961") : vice ? p.Danger : C("D32F26"))); Set("TWarn", Read(p.Warn)); Set("TOk", Read(p.Ok));
        Set("TThumb", p.Thumb); Set("TAccent2", p.Accent2);
        var grad = new LinearGradientBrush(p.Accent, p.Accent2, 0);
        grad.Freeze();
        res["TAccentGradBrush"] = grad;
        Set("TSelect", p.Select ?? A(p.Accent, dark ? (byte)46 : (byte)26));
        Set("TSection", A(p.Accent, dark ? (byte)26 : (byte)16));
        Set("TOverlay", A(p.Text, dark ? (byte)14 : (byte)9));
        Set("TWarnSoft", A(p.Warn, 46)); Set("TOkSoft", A(p.Ok, 40)); Set("TDangerSoft", A(p.Danger, 34));
        Set("TSmoke", A(Colors.Black, dark ? (byte)160 : (byte)90));
        Set("TSelection", p.Select != null ? A(p.Accent2, 110) : A(p.Accent, 120));
        res["NameMinimize"] = Tr("Minimize"); res["NameMaximize"] = Tr("Maximize"); res["NameRestore"] = Tr("Restore"); res["NameClose"] = Tr("Close");      // for screen readers
        res["TFont"] = Font;
        res["TIcons"] = Icons;
        Set("TBandFg", Read(p.Muted));
        Set("TBandHoverBg", A(p.Accent, dark ? (byte)46 : (byte)26));
        Set("TBandHoverFg", Read(p.Accent));
        Set("TThumbFg", vice ? Colors.White : p.Text);
        Applied?.Invoke();
    }

    /// <summary>Raised after a palette is applied (the left rail re-skins itself for Vice City).</summary>
    public static event Action? Applied;

    /// <summary>Vice City puts the blue on the left rail itself (white text, pink selection): colors local to the rail, nothing global.</summary>
    public static bool BlueRail => Current.Name.StartsWith("vice", StringComparison.Ordinal);

    /// <summary>Colors of the fields inside the toolbar card: the window's tone, so they look inset in the white card.</summary>
    public static ResourceDictionary FieldResources()
    {
        var p = Current;
        var d = new ResourceDictionary();
        d["TRaisedBrush"] = Freeze(p.Bg); d["TRaisedColor"] = p.Bg;
        d["TLineBrush"] = Freeze(Colors.Transparent); d["TLineColor"] = Colors.Transparent;
        d["THoverBrush"] = Freeze(p.Hover); d["THoverColor"] = p.Hover;
        return d;
    }

    public static ResourceDictionary RailResources()
    {
        var p = Current;
        var white = Colors.White;
        var d = new ResourceDictionary();
        void Set(string key, Color c) { d[key + "Brush"] = Freeze(c); d[key + "Color"] = c; }
        Set("TText", white); Set("TMuted", A(white, 225)); Set("TFaint", A(white, 205));
        Set("TSelect", p.Accent2); Set("TOverlay", A(white, 40)); Set("TLine", A(white, 60)); Set("TLineStrong", A(white, 90));
        Set("TAccent", p.Text); Set("TOnAccent", p.Accent); Set("TLink", p.Text);
        var g = new LinearGradientBrush(white, p.Accent2, 45); g.Freeze(); d["TAccentGradBrush"] = g;
        return d;
    }

    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key + "Brush"];
}
