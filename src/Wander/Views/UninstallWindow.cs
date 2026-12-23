using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>"Uninstall Wander": why (optional), what is removed, then goodbye. Small, like a question of Windows.</summary>
public static class UninstallWindow
{
    public static void Show(Window owner)
    {
        string exe = Environment.ProcessPath ?? "";
        var w = Dialogs.Create(owner, Tr("Uninstall Wander"), 480);
        var res = Application.Current.Resources;
        var stack = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        stack.Children.Add(new TextBlock { Text = Tr("Why are you leaving?"), FontSize = 20, FontWeight = FontWeights.SemiBold });
        var intro = Dialogs.Muted(Tr("Optional. It helps to make Wander better."));
        intro.Margin = new Thickness(0, 3, 0, 14);
        stack.Children.Add(intro);

        CheckBox Tick(string text, bool on = false) => new()
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 390 }, IsChecked = on, FontSize = 14, Margin = new Thickness(0, 0, 0, 10),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var ticks = LeavingNote.Reasons.Select(r => (Reason: r, Box: Tick(Tr(r)))).ToList();
        foreach (var (reason, box) in ticks) { AutomationProperties.SetName(box, Tr(reason)); stack.Children.Add(box); }

        var label = Dialogs.Muted(Tr("In your own words"));
        label.Margin = new Thickness(0, 4, 0, 6);
        var words = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = LeavingNote.MaxText, Height = 74, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(10, 7, 10, 7), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        AutomationProperties.SetName(words, Tr("In your own words"));
        words.Loaded += (_, _) => { if (words.Template.FindName("PART_ContentHost", words) is FrameworkElement host) host.VerticalAlignment = VerticalAlignment.Stretch; };     // several lines: from the top, not centered
        stack.Children.Add(label); stack.Children.Add(words);

        // only once there is something to send
        var send = Tick(Tr("Send my answer on GitHub"), true);
        send.Margin = new Thickness(0, 14, 0, 0);
        AutomationProperties.SetName(send, Tr("Send my answer on GitHub"));
        var sendHelp = Dialogs.Muted(Tr("Your browser opens with the text filled in, and you send it yourself. It is public and needs a GitHub account."), 12.5);
        sendHelp.Margin = new Thickness(26, 3, 0, 0);
        var sendBox = new StackPanel { Visibility = Visibility.Collapsed };
        sendBox.Children.Add(send); sendBox.Children.Add(sendHelp);
        stack.Children.Add(sendBox);
        bool Answered() => words.Text.Trim().Length > 0 || ticks.Any(t => t.Box.IsChecked == true);
        void Refresh() => sendBox.Visibility = Answered() ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (_, box) in ticks) { box.Checked += (_, _) => Refresh(); box.Unchecked += (_, _) => Refresh(); }
        words.TextChanged += (_, _) => Refresh();

        var line = new Border { Height = 1, Margin = new Thickness(0, 18, 0, 16) };
        line.SetResourceReference(Border.BackgroundProperty, "TLineBrush");
        stack.Children.Add(line);
        var what = new TextBlock { Text = Tr("Wander.exe is deleted and Windows opens your folders with its own explorer again. Your files are not touched."), TextWrapping = TextWrapping.Wrap, FontSize = 13.5, Margin = new Thickness(0, 0, 0, 12) };
        stack.Children.Add(what);
        var data = Tick(Tr("Also delete my settings, favorites and labels"));
        AutomationProperties.SetName(data, Tr("Also delete my settings, favorites and labels"));
        stack.Children.Add(data);

        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13.5, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
        problem.SetResourceReference(TextBlock.ForegroundProperty, "TDangerBrush");
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);
        stack.Children.Add(problem);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = Dialogs.MakeButton(Tr("Cancel"), (Style)res["WanderButton"], isDefault: true, isCancel: true);
        var go = Dialogs.MakeButton(Tr("Uninstall"), (Style)res["DangerButton"]);
        cancel.Click += (_, _) => w.Close();
        buttons.Children.Add(cancel); buttons.Children.Add(go);
        stack.Children.Add(buttons);

        bool busy = false, done = false;
        w.Closing += (_, e) => e.Cancel = busy;      // half removed, half not: never
        go.Click += async (_, _) =>
        {
            void Say(string text) { problem.Text = text; problem.Visibility = Visibility.Visible; }
            if ((owner as MainWindow)?.HasUnfinishedWork == true || KeptOriginals.Notes().Count > 0)
            {
                Say(Tr("Files are still being copied or moved. Wait for the end, then try again."));
                return;
            }
            busy = true; stack.IsEnabled = false; problem.Visibility = Visibility.Collapsed;
            string? error = await Uninstaller.RemoveFromWindowsAsync();
            busy = false;
            if (error != null) { stack.IsEnabled = true; Say(error); return; }
            if (send.IsChecked == true && Answered()) LeavingNote.Open(ticks.Where(t => t.Box.IsChecked == true).Select(t => t.Reason), words.Text);
            string? left = null;
            if (data.IsChecked == true && !Uninstaller.DeleteData()) left = AppSettings.Dir;
            done = true;
            w.Content = Goodbye(w, Updater.CanWriteNextTo(exe) ? null : exe, left);
        };
        w.Content = stack;
        w.Loaded += (_, _) => cancel.Focus();
        w.ShowDialog();
        if (!done) return;
        if (Updater.CanWriteNextTo(exe)) Uninstaller.DeleteExeSoon(exe);
        AppRestart.Quit();
    }

    /// <summary>The last page. It names what Wander could not delete itself.</summary>
    private static UIElement Goodbye(Window w, string? exe, string? data)
    {
        var stack = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        stack.Children.Add(new TextBlock { Text = Tr("Wander is uninstalled"), FontSize = 20, FontWeight = FontWeights.SemiBold });
        var text = Dialogs.Muted(Tr("Thank you for trying it."), 14);
        text.Margin = new Thickness(0, 4, 0, 0);
        stack.Children.Add(text);
        var left = new[] { exe, data }.Where(p => p != null).ToList();
        if (left.Count > 0)
        {
            var t = new TextBlock { Text = Tr("Delete this yourself, Windows did not let Wander do it:") + "\n" + string.Join("\n", left), TextWrapping = TextWrapping.Wrap, FontSize = 13.5, Margin = new Thickness(0, 12, 0, 0) };
            stack.Children.Add(t);
        }
        var close = Dialogs.MakeButton(Tr("Close"), (Style)Application.Current.Resources["AccentButton"], isDefault: true, isCancel: true);
        close.HorizontalAlignment = HorizontalAlignment.Right; close.Margin = new Thickness(0, 18, 0, 0);
        close.Click += (_, _) => w.Close();
        close.Loaded += (_, _) => close.Focus();
        stack.Children.Add(close);
        return stack;
    }
}
