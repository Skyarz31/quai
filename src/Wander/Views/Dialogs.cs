using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>Wander-styled dialogs (same frame as the Terminus windows).</summary>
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
        w.Style = (Style)Application.Current.Resources["WanderDialog"];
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

    /// <summary>Confirmation. The default button is "Cancel" when the action is destructive.</summary>
    public static bool Confirm(Window? owner, string title, string message, IEnumerable<string>? names, string confirmText, bool danger)
    {
        var w = Create(owner, title, 460);
        var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        stack.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        if (names != null) stack.Children.Add(NameList(names));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = MakeButton(Tr("Cancel"), (Style)Application.Current.Resources["WanderButton"], isDefault: danger, isCancel: true);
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

    private static TextBlock NameList(IEnumerable<string> names)
    {
        var list = names.ToList();
        var box = new TextBlock { Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Text = string.Join("\n", list.Take(6).Select(n => "• " + n)) + (list.Count > 6 ? "\n" + Tr("… and {0} more", list.Count - 6) : "") };
        box.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        return box;
    }

    public static void Info(Window? owner, string title, string message, IEnumerable<string>? names = null)
    {
        var w = Create(owner, title, 440);
        var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        stack.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        if (names != null) stack.Children.Add(NameList(names));
        var ok = MakeButton("OK", (Style)Application.Current.Resources["AccentButton"], true, true);
        ok.HorizontalAlignment = HorizontalAlignment.Right; ok.Margin = new Thickness(0, 18, 0, 0);
        ok.Click += (_, _) => w.Close();
        stack.Children.Add(ok);
        w.Content = stack;
        w.ShowDialog();
    }

    /// <summary>Name conflict: replace / skip / keep both, with "apply to all". Runs on the UI thread.</summary>
    public static Task<ConflictAnswer> AskConflict(Window? owner, ConflictInfo c)
    {
        var tcs = new TaskCompletionSource<ConflictAnswer>();
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            var w = Create(owner, Tr("File already exists"), 520);
            var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
            string name = System.IO.Path.GetFileName(c.Dest);
            stack.Children.Add(new TextBlock { Text = Tr("“{0}” already exists in the destination folder.", name), TextWrapping = TextWrapping.Wrap, FontSize = 14, FontWeight = FontWeights.SemiBold });
            stack.Children.Add(Muted(System.IO.Path.GetDirectoryName(c.Dest) ?? ""));

            Grid Card(string caption, long size, DateTime date, bool newer)
            {
                var g = new Grid { Margin = new Thickness(0, 12, 0, 0) };
                var b = new Border { Padding = new Thickness(12, 9, 12, 9) };
                b.Style = (Style)Application.Current.Resources["Card"];
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = caption, FontWeight = FontWeights.SemiBold, FontSize = 13 });
                sp.Children.Add(Muted($"{Format.Size(size)}  ·  {Format.Date(date)}" + (newer ? "  ·  " + Tr("newer") : ""), 12));
                b.Child = sp; g.Children.Add(b);
                return g;
            }
            stack.Children.Add(Card(Tr("File to copy"), c.SourceSize, c.SourceDate, c.SourceDate > c.DestDate));
            stack.Children.Add(Card(Tr("Existing file"), c.DestSize, c.DestDate, c.DestDate > c.SourceDate));

            var all = new CheckBox { Content = Tr("Apply to all following conflicts"), Margin = new Thickness(0, 14, 0, 0), Foreground = (Brush)Application.Current.Resources["TTextBrush"] };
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
            buttons.Children.Add(B(Tr("Cancel"), "WanderButton", ConflictChoice.Cancel));
            buttons.Children.Add(B(Tr("Skip"), "WanderButton", ConflictChoice.Skip));
            buttons.Children.Add(B(Tr("Keep both"), "WanderButton", ConflictChoice.KeepBoth));
            buttons.Children.Add(B(Tr("Replace"), "AccentButton", ConflictChoice.Replace));
            stack.Children.Add(buttons);
            w.Content = stack;
            w.Closed += (_, _) => tcs.TrySetResult(new ConflictAnswer(picked ?? ConflictChoice.Cancel, all.IsChecked == true && picked != ConflictChoice.Cancel));
            w.ShowDialog();
        });
        return tcs.Task;
    }

    /// <summary>The name typed for a file or folder is taken by another one: replace it, keep both, or cancel (null).</summary>
    public static ConflictChoice? AskNameTaken(Window? owner, string name, bool isDir, string free)
    {
        var w = Create(owner, isDir ? Tr("Folder already exists") : Tr("File already exists"), 500);
        var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        stack.Children.Add(new TextBlock { Text = Tr("“{0}” already exists in this folder.", name), TextWrapping = TextWrapping.Wrap, FontSize = 14, FontWeight = FontWeights.SemiBold });
        var what = Muted(Tr("Replace: the existing one goes to the Recycle Bin.") + "\n" + Tr("Keep both: yours is named “{0}”.", free));
        what.Margin = new Thickness(0, 10, 0, 0);
        stack.Children.Add(what);
        ConflictChoice? picked = null;
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        Button B(string text, string style, ConflictChoice? choice, bool isDefault = false, bool isCancel = false)
        {
            var b = MakeButton(text, (Style)Application.Current.Resources[style], isDefault, isCancel);
            b.Click += (_, _) => { picked = choice; w.Close(); };
            buttons.Children.Add(b);
            return b;
        }
        B(Tr("Cancel"), "WanderButton", null, isCancel: true);
        var both = B(Tr("Keep both"), "WanderButton", ConflictChoice.KeepBoth, isDefault: true);
        B(Tr("Replace"), "AccentButton", ConflictChoice.Replace);
        stack.Children.Add(buttons);
        w.Content = stack;
        w.Loaded += (_, _) => both.Focus();
        w.ShowDialog();
        return picked;
    }

    /// <summary>Single-line text input (name of a favorite, of a folder…).</summary>
    public static string? Prompt(Window? owner, string title, string label, string initial = "")
    {
        var w = Create(owner, title, 420);
        var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        stack.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var box = new TextBox { Text = initial };
        stack.Children.Add(box);
        string? result = null;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = MakeButton(Tr("Cancel"), (Style)Application.Current.Resources["WanderButton"], false, true);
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
