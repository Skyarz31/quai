using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace Wander.Views;

/// <summary>
/// The accent color chosen by the user (Settings, Appearance), laid over any theme. Buttons, links, selection and focus take it. Every tone is
/// moved lighter or darker until its text can be read, so no choice gives an unreadable button. Vice City, which is a blue world, turns as a whole.
/// </summary>
public static class Accents
{
    /// <summary>Stored value ("" = the color of the theme) and name.</summary>
    public static readonly (string Hex, string Name)[] All =
    {
        ("", TrLater("Theme color")), ("2F6FED", TrLater("Blue")), ("0E8C9B", TrLater("Turquoise")), ("2C9A4B", TrLater("Green")), ("D98A00", TrLater("Amber")),
        ("E0611F", TrLater("Orange")), ("D93A4A", TrLater("Red")), ("D6408F", TrLater("Pink")), ("8250DF", TrLater("Purple")), ("6B7280", TrLater("Graphite")),
    };

    public static Color? Parse(string? hex)
    {
        if (hex is not { Length: 6 } || !hex.All(Uri.IsHexDigit)) return null;
        return (Color)ColorConverter.ConvertFromString("#" + hex);
    }

    public static Palette Over(Palette p, string? hex)
    {
        if (Parse(hex) is not { } c) return p;
        if (p.Name.StartsWith("vice", StringComparison.Ordinal)) return OverVice(p, c);
        Color fill = Until(c, Colors.White, 4.5, darker: true);
        Color accent = p.Dark ? Until(c, Colors.White, 3.2, darker: true) : fill;
        Color link = p.Dark ? Until(c, p.Hover, 5, darker: false) : Until(c, p.Panel, 5, darker: true);
        return p with { Accent = accent, Accent2 = accent, Fill = fill, Link = link };
    }

    /// <summary>Every blue of the theme turns to the chosen hue; its pink becomes a light tone of the same color.</summary>
    private static Palette OverVice(Palette p, Color c)
    {
        var (hue, sat, _) = ToHsl(c);
        double strength = Math.Min(1, sat / 0.6);      // graphite: a gray world, not a blue one
        Color T(Color x) { var (_, s, l) = ToHsl(x); return FromHsl(hue, s * strength, l); }
        Color accent = Until(c, Colors.White, 5.6, darker: true);
        var (_, asat, _) = ToHsl(accent);
        Color soft = FromHsl(hue, Math.Min(1, asat), 0.80);
        return p with
        {
            Bg = T(p.Bg), Panel = T(p.Panel), Hover = T(p.Hover), Line = T(p.Line), LineStrong = T(p.LineStrong),
            Text = Until(T(p.Text), T(p.Bg), 12, darker: true), Muted = Until(T(p.Muted), T(p.Bg), 5.5, darker: true), Faint = Until(T(p.Faint), T(p.Bg), 4, darker: true),
            Accent = accent, Accent2 = soft, Fill = accent, Link = Until(accent, T(p.Panel), 4.5, darker: true),
            Thumb = accent, Select = Color.FromArgb(46, accent.R, accent.G, accent.B),
        };
    }

    // ---------------------------------------------------------------- color arithmetic

    /// <summary>WCAG contrast between two opaque colors (1 to 21).</summary>
    public static double Contrast(Color a, Color b)
    {
        static double Lum(Color c)
        {
            static double F(byte v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B);
        }
        double x = Lum(a), y = Lum(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary>The nearest tone of a color that can be read as text on every surface of the theme, a row under the mouse included (WCAG AA: 4.5).</summary>
    public static Color Readable(Color c, Palette p)
    {
        foreach (var under in new[] { p.Bg, p.Panel, p.Raised, p.Hover }) c = Until(c, under, 4.5, darker: !p.Dark);
        return c;
    }

    /// <summary>The nearest tone of a color, darker or lighter, that has this contrast with another one.</summary>
    internal static Color Until(Color c, Color against, double contrast, bool darker)
    {
        var (h, s, l) = ToHsl(c);
        while (Contrast(c, against) < contrast && l is > 0.02 and < 0.98)
        {
            l += darker ? -0.01 : 0.01;
            c = FromHsl(h, s, l);
        }
        return c;
    }

    internal static (double H, double S, double L) ToHsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min, l = (max + min) / 2;
        if (d < 1e-6) return (0, 0, l);
        double h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60, d / (1 - Math.Abs(2 * l - 1)), l);
    }

    internal static Color FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = h switch { < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x), < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x) };
        static byte B(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return Color.FromRgb(B(r + m), B(g + m), B(b + m));
    }
}
