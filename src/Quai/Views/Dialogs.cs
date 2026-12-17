using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

/// <summary>Dialogues au style Quai (même cadre que les fenêtres de Terminus).</summary>
public static class Dialogs
{
    public static Window Create(Window? owner, string title, double width)
    {
        var w = new Window
        {
            Title = title, Width = width, SizeToContent = SizeToContent.Height, ShowInTaskbar = false,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Owner = owner,
        };
        w.Style = (Style)Application.Current.Resources["QuaiDialog"];
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) { w.DialogResult = false; } };
        return w;
    }

    public static Button MakeButton(string text, Style style, bool isDefault = false, bool isCancel = false)
    {
        return new Button { Content = text, Style = style, IsDefault = isDefault, IsCancel = isCancel, Margin = new Thickness(8, 0, 0, 0), MinWidth = 90 };
    }

    public static TextBlock Muted(string text, double size = 13)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        return t;
    }

    /// <summary>Confirmation. Le bouton par défaut est « Annuler » quand l'action est destructrice.</summary>
    public static bool Confirm(Window? owner, string title, string message, IEnumerable<string>? names, string confirmText, bool danger)
    {
        var w = Create(owner, title, 460);
        var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        stack.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        if (names != null)
        {
            var list = names.ToList();
            var box = new TextBlock { Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Text = string.Join("\n", list.Take(6).Select(n => "• " + n)) + (list.Count > 6 ? $"\n… et {list.Count - 6} autre(s)" : "") };
            box.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            stack.Children.Add(box);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = MakeButton("Annuler", (Style)Application.Current.Resources["QuaiButton"], isDefault: danger, isCancel: true);
        var ok = MakeButton(confirmText, (Style)Application.Current.Resources[danger ? "DangerButton" : "AccentButton"], isDefault: !danger);
        bool result = false;
        ok.Click += (_, _) => { result = true; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        buttons.Children.Add(cancel); buttons.Children.Add(ok);
        stack.Children.Add(buttons);
        w.Content = stack;
        w.Loaded += (_, _) => (danger ? cancel : ok).Focus();
        w.ShowDialog();
        return result;
    }

    public static void Info(Window? owner, string title, string message)
    {
        var w = Create(owner, title, 440);
        var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        stack.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        var ok = MakeButton("OK", (Style)Application.Current.Resources["AccentButton"], true, true);
        ok.HorizontalAlignment = HorizontalAlignment.Right; ok.Margin = new Thickness(0, 18, 0, 0);
        ok.Click += (_, _) => w.Close();
        stack.Children.Add(ok);
        w.Content = stack;
        w.ShowDialog();
    }

    /// <summary>Conflit de nom : remplacer / ignorer / garder les deux, avec « appliquer à tous ». S'exécute sur le thread d'interface.</summary>
    public static Task<ConflictAnswer> AskConflict(Window? owner, ConflictInfo c)
    {
        var tcs = new TaskCompletionSource<ConflictAnswer>();
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            var w = Create(owner, "Fichier déjà présent", 520);
            var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
            string name = System.IO.Path.GetFileName(c.Dest);
            stack.Children.Add(new TextBlock { Text = $"« {name} » existe déjà dans le dossier de destination.", TextWrapping = TextWrapping.Wrap, FontSize = 14, FontWeight = FontWeights.SemiBold });
            stack.Children.Add(Muted(System.IO.Path.GetDirectoryName(c.Dest) ?? ""));

            Grid Card(string caption, long size, DateTime date, bool newer)
            {
                var g = new Grid { Margin = new Thickness(0, 12, 0, 0) };
                var b = new Border { Padding = new Thickness(12, 9, 12, 9) };
                b.Style = (Style)Application.Current.Resources["Card"];
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = caption, FontWeight = FontWeights.SemiBold, FontSize = 13 });
                sp.Children.Add(Muted($"{Format.Size(size)}  ·  {Format.Date(date)}" + (newer ? "  ·  plus récent" : ""), 12));
                b.Child = sp; g.Children.Add(b);
                return g;
            }
            stack.Children.Add(Card("Fichier à copier", c.SourceSize, c.SourceDate, c.SourceDate > c.DestDate));
            stack.Children.Add(Card("Fichier existant", c.DestSize, c.DestDate, c.DestDate > c.SourceDate));

            var all = new CheckBox { Content = "Appliquer à tous les conflits suivants", Margin = new Thickness(0, 14, 0, 0), Foreground = (Brush)Application.Current.Resources["TTextBrush"] };
            stack.Children.Add(all);

            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            ConflictChoice? picked = null;
            Button B(string text, string style, ConflictChoice choice)
            {
                var btn = MakeButton(text, (Style)Application.Current.Resources[style]);
                btn.Margin = new Thickness(8, 0, 0, 0);
                btn.Click += (_, _) => { picked = choice; w.Close(); };
                return btn;
            }
            buttons.Children.Add(B("Annuler", "QuaiButton", ConflictChoice.Cancel));
            buttons.Children.Add(B("Ignorer", "QuaiButton", ConflictChoice.Skip));
            buttons.Children.Add(B("Garder les deux", "QuaiButton", ConflictChoice.KeepBoth));
            buttons.Children.Add(B("Remplacer", "AccentButton", ConflictChoice.Replace));
            stack.Children.Add(buttons);
            w.Content = stack;
            w.Closed += (_, _) => tcs.TrySetResult(new ConflictAnswer(picked ?? ConflictChoice.Cancel, all.IsChecked == true && picked != ConflictChoice.Cancel));
            w.ShowDialog();
        });
        return tcs.Task;
    }

    /// <summary>Saisie d'une ligne de texte (nom d'un favori, d'un dossier…).</summary>
    public static string? Prompt(Window? owner, string title, string label, string initial = "")
    {
        var w = Create(owner, title, 420);
        var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        stack.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 8) });
        var box = new TextBox { Text = initial };
        stack.Children.Add(box);
        string? result = null;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = MakeButton("Annuler", (Style)Application.Current.Resources["QuaiButton"], false, true);
        var ok = MakeButton("OK", (Style)Application.Current.Resources["AccentButton"], true);
        ok.Click += (_, _) => { result = box.Text; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        buttons.Children.Add(cancel); buttons.Children.Add(ok);
        stack.Children.Add(buttons);
        w.Content = stack;
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        w.ShowDialog();
        return result;
    }
}
