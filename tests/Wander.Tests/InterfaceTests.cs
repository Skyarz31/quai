using System;
using System.Linq;
using Wander.Services;
using Wander.Views;
using Xunit;

namespace Wander.Tests;

/// <summary>Layout and wording rules of the interface that can be checked without a window.</summary>
public class InterfaceTests
{
    [Theory]
    [InlineData(1900)] [InlineData(1000)] [InlineData(700)] [InlineData(560)] [InlineData(480)] [InlineData(380)] [InlineData(300)] [InlineData(120)]
    public void Columns_always_fit_beside_the_scroll_bar(double row)
    {
        ColumnModel.SetBinMode(false);
        var w = ColumnModel.Fit(row);
        Assert.True(w.Sum() <= row - ColumnModel.Gutter + 0.5, $"{w.Sum()} in {row}");
        Assert.All(w, x => Assert.True(x >= 0));
    }

    [Fact]
    public void A_narrow_list_keeps_the_size_and_leaves_the_type_out_first()
    {
        ColumnModel.SetBinMode(false);
        int type = ColumnModel.All.FindIndex(c => c.Id == "type"), size = ColumnModel.All.FindIndex(c => c.Id == "size"), date = ColumnModel.All.FindIndex(c => c.Id == "date");
        var wide = ColumnModel.Fit(1200);
        Assert.Equal(150, wide[type]); Assert.Equal(150, wide[size]); Assert.Equal(ColumnModel.NameMaxWidth, wide[0]);
        var narrow = ColumnModel.Fit(420);
        Assert.Equal(0, narrow[type]); Assert.True(narrow[size] > 0); Assert.True(narrow[date] > 0); Assert.True(narrow[0] >= ColumnModel.All[0].MinWidth);
    }

    [Fact]
    public void Every_accent_color_stays_readable_in_every_theme()
    {
        foreach (string theme in new[] { "light", "dark", "vice" })
            foreach (var (hex, name) in Accents.All)
            {
                var p = Accents.Over(Skin.PaletteFor(theme), hex);
                foreach (var text in new[] { p.Muted, p.Faint, p.Danger, p.Warn, p.Ok, p.Link ?? p.Accent })
                    foreach (var under in new[] { p.Bg, p.Panel, p.Raised, p.Hover })
                        Assert.True(Accents.Contrast(Accents.Readable(text, p), under) >= 4.5, $"{text} on {under}, {name} on {theme}");
                if (hex.Length == 0) { Assert.Same(Skin.PaletteFor(theme), p); continue; }
                string at = $"{name} on {theme}";
                Assert.True(Accents.Contrast(p.Fill!.Value, p.OnAccent) >= 4.5, "button text, " + at);
                Assert.True(Accents.Contrast(p.Link!.Value, p.Panel) >= 4.5, "link, " + at);
                Assert.True(Accents.Contrast(p.Text, p.Bg) >= 7, "text, " + at);
                Assert.True(Accents.Contrast(p.Muted, p.Raised) >= 4.5, "secondary text, " + at);
                Assert.True(Accents.Contrast(p.Faint, p.Raised) >= 4, "faint text, " + at);
            }
        Assert.Null(Accents.Parse("not a color")); Assert.Null(Accents.Parse("12345Z")); Assert.Null(Accents.Parse(null));
    }

    [Theory]
    [InlineData(new[] { 40.0, 60, 50 }, 200, 0)]
    [InlineData(new[] { 40.0, 60, 50 }, 130, 1)]
    [InlineData(new[] { 40.0, 60, 50 }, 75, 2)]
    [InlineData(new[] { 40.0, 60, 500 }, 75, 2)]
    [InlineData(new[] { 500.0 }, 75, 0)]
    public void The_address_leaves_out_whole_folders_from_the_start(double[] parts, double room, int hidden) =>
        Assert.Equal(hidden, TailPanel.Hide(parts, 20, room));

    [Fact]
    public void Shortcut_page_has_no_empty_line_and_no_double()
    {
        var rows = ShortcutSheet.Groups().SelectMany(g => g.Rows).ToList();
        Assert.All(rows, r => { Assert.NotEqual("", r.What); Assert.NotEqual("", r.Keys); });
        Assert.Equal(rows.Count, rows.Select(r => r.What).Distinct().Count());
        Assert.Equal("Ctrl+Shift+Del", KeyNames.Local("Ctrl+Shift+Del"));      // tests run in English
    }

    /// <summary>The place of the window was "not a number" until the first normal close: JSON refuses it, and every setting changed before was lost in silence.</summary>
    [Fact]
    public void New_settings_can_be_saved()
    {
        string text = System.Text.Json.JsonSerializer.Serialize(new Core.AppSettings { Accent = "2C9A4B" }, Core.SettingsJson.Default.AppSettings);
        Assert.Equal("2C9A4B", System.Text.Json.JsonSerializer.Deserialize(text, Core.SettingsJson.Default.AppSettings)!.Accent);
    }
}
