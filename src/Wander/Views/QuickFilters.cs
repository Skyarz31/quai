using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Wander.Views;

/// <summary>
/// The filters people need, as buttons: a kind, a date, a size. Each one writes its word in the box ("type:image"), so that the box always says
/// everything and the words are learnt on the way. One of each kind at a time; pressed again, it goes.
/// </summary>
internal sealed class QuickFilters : WrapPanel
{
    /// <summary>What can be chosen, group by group.</summary>
    internal static (string Label, string Word)[][] Choices() => new[]
    {
        new[] { (Tr("Folders"), "type:folder"), (Tr("Images"), "type:image"), (Tr("Videos"), "type:video"), (Tr("Music"), "type:audio"), (Tr("Documents"), "type:document"), (Tr("Archives"), "type:archive") },
        new[] { (Tr("Today"), "date:today"), (Tr("Last 7 days"), "date:week"), (Tr("Last 30 days"), "date:month") },
        new[] { (Tr("Over 100 MB"), "size:>100mb") },
    };

    /// <summary>Puts a filter in the text of a box, takes it out when it is there, and replaces the one of the same sort.</summary>
    internal static string Toggle(string text, string word)
    {
        string key = word.Substring(0, word.IndexOf(':') + 1);
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        bool had = words.Contains(word, StringComparer.OrdinalIgnoreCase);
        words.RemoveAll(w => w.StartsWith(key, StringComparison.OrdinalIgnoreCase));
        if (!had) words.Add(word);
        return string.Join(' ', words);
    }

    internal static bool Has(string text, string word) => text.Split(' ').Contains(word, StringComparer.OrdinalIgnoreCase);

    private readonly List<(Border Chip, TextBlock Text, string Word)> _chips = new();

    public QuickFilters(TextBox box)
    {
        foreach (var group in Choices())
        {
            foreach (var (label, word) in group)
            {
                var text = new TextBlock { Text = label, FontSize = 12, IsHitTestVisible = false };
                var chip = new Border { Child = text, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1), Padding = new Thickness(9, 2, 9, 3), Margin = new Thickness(0, 0, 6, 4), Cursor = Cursors.Hand, ToolTip = word };
                System.Windows.Automation.AutomationProperties.SetName(chip, label);
                chip.MouseLeftButtonDown += (_, e) =>
                {
                    e.Handled = true;           // the keyboard stays in the box
                    box.Text = Toggle(box.Text, word);
                    box.CaretIndex = box.Text.Length;
                };
                _chips.Add((chip, text, word));
                Children.Add(chip);
            }
            if (group.Length > 1) Children.Add(new Border { Width = 8 });
        }
        box.TextChanged += (_, _) => Show(box.Text);
        Show(box.Text);
    }

    private void Show(string text)
    {
        foreach (var (chip, label, word) in _chips)
        {
            bool on = Has(text, word);
            chip.SetResourceReference(Border.BackgroundProperty, on ? "TSelectBrush" : "TRaisedBrush");
            chip.SetResourceReference(Border.BorderBrushProperty, on ? "TAccentBrush" : "TLineBrush");
            label.SetResourceReference(TextBlock.ForegroundProperty, on ? "TTextBrush" : "TMutedBrush");
        }
    }

    /// <summary>The same choices in a menu, for the small filter box of the toolbar.</summary>
    public static ContextMenu Menu(TextBox box, UIElement under)
    {
        var menu = new ContextMenu { PlacementTarget = under, Placement = PlacementMode.Bottom };
        foreach (var group in Choices())
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            foreach (var (label, word) in group)
            {
                var item = new MenuItem { Header = label, InputGestureText = word, IsChecked = Has(box.Text, word) };
                item.Click += (_, _) => box.Text = Toggle(box.Text, word);
                menu.Items.Add(item);
            }
        }
        menu.Items.Add(new Separator());
        var clear = new MenuItem { Header = Tr("Show everything"), IsEnabled = box.Text.Length > 0, InputGestureText = Tr("Esc") };
        clear.Click += (_, _) => box.Text = "";
        menu.Items.Add(clear);
        return menu;
    }
}
