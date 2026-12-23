using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Wander.Views;

/// <summary>What a list shows when it has nothing to show: a quiet sign in a soft circle, what is the matter, and what can be done about it.</summary>
internal sealed class EmptyState : StackPanel
{
    private readonly TextBlock _glyph = new() { FontFamily = Skin.Icons, FontSize = 30, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _hint = new() { FontSize = 13, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };

    public EmptyState()
    {
        HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Center;
        MaxWidth = 380; Margin = new Thickness(20, 0, 20, 24);
        IsHitTestVisible = false;      // dropping files or a right-click reaches the list behind
        Visibility = Visibility.Collapsed;
        _glyph.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TTextBrush");
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        var disc = new Border { Width = 76, Height = 76, CornerRadius = new CornerRadius(38), Child = _glyph, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
        disc.SetResourceReference(Border.BackgroundProperty, "TPanelBrush");
        Children.Add(disc); Children.Add(_title); Children.Add(_hint);
    }

    public void Show(string glyph, string title, string hint = "")
    {
        bool same = Visibility == Visibility.Visible && _title.Text == title;
        _glyph.Text = glyph; _title.Text = title; _hint.Text = hint;
        _hint.Visibility = hint.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Visibility = Visibility.Visible;
        if (!same) Motion.Enter(this, dy: 8, ms: 200);
    }
}
