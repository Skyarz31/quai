using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Wander.Views;

/// <summary>
/// Draws one line of 13 px text in a cell, with an ellipsis when it does not fit: what a TextBlock would show, without its cost.
/// A text the main font cannot write alone (Chinese, Arabic, emoji…) goes through WPF's full text engine.
/// </summary>
internal static class CellText
{
    private const double Size = 13;
    private const char Ellipsis = '\u2026';
    private static readonly Typeface Face = new(Skin.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly GlyphTypeface? Glyphs = Face.TryGetGlyphTypeface(out var g) ? g : null;
    private static readonly double Baseline = Skin.Font.Baseline * Size, LineHeight = Skin.Font.LineSpacing * Size;
    /// <summary>Glyph and width of the characters already met (0 = not in the font). Interface thread only.</summary>
    private static readonly Dictionary<char, (ushort Glyph, double Width)> Known = new();

    private static (ushort Glyph, double Width) Of(char c)
    {
        if (Known.TryGetValue(c, out var k)) return k;
        // Scripts whose letters join or are reordered are left to the text engine
        bool simple = c < 0x0300 || c is >= '\u0370' and < '\u0530' || c is >= '\u2010' and <= '\u2027' || c is '\u202F' or '\u20AC' or '\u2212';
        k = simple && Glyphs != null && Glyphs.CharacterToGlyphMap.TryGetValue(c, out ushort glyph) ? (glyph, Glyphs.AdvanceWidths[glyph] * Size) : ((ushort)0, 0);
        return Known[c] = k;
    }

    /// <summary>The glyphs of a text cut to a width, or null when the text engine must do it.</summary>
    internal static (ushort[] Glyphs, double[] Widths, double Width)? Layout(string text, double room)
    {
        var glyphs = new ushort[text.Length]; var widths = new double[text.Length];
        double width = 0;
        for (int i = 0; i < text.Length; i++)
        {
            var (glyph, w) = Of(text[i]);
            if (glyph == 0) return null;
            glyphs[i] = glyph; widths[i] = w; width += w;
        }
        if (width <= room + 0.01) return (glyphs, widths, width);
        var dots = Of(Ellipsis);
        if (dots.Glyph == 0) return null;
        int n = text.Length;
        while (n > 0 && width + dots.Width > room) width -= widths[--n];
        while (n > 0 && text[n - 1] == ' ') width -= widths[--n];
        Array.Resize(ref glyphs, n + 1); Array.Resize(ref widths, n + 1);
        glyphs[n] = dots.Glyph; widths[n] = dots.Width;
        return (glyphs, widths, width + dots.Width);
    }

    public static void Draw(DrawingContext dc, string text, Brush ink, Rect cell, bool right, double dip)
    {
        double Snap(double v) => Math.Round(v * dip) / dip;      // on whole pixels, rounded as WPF rounds the controls around it
        double top = Snap(cell.Top + (cell.Height - Snap(LineHeight)) / 2);
        if (Layout(text, cell.Width) is { } line)
        {
            if (line.Width > cell.Width + 0.01) return;     // not even the ellipsis fits
            double x = right ? cell.Right - line.Width : cell.Left;
            dc.DrawGlyphRun(ink, new GlyphRun(Glyphs, 0, false, Size, (float)dip, line.Glyphs, new Point(x, top + Baseline), line.Widths, null, null, null, null, null, null));
            return;
        }
        if (cell.Width < 1) return;
        var full = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, Size, ink, dip)
        { MaxTextWidth = cell.Width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = right ? TextAlignment.Right : TextAlignment.Left };
        dc.DrawText(full, new Point(cell.Left, top));
    }
}
