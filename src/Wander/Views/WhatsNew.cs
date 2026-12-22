using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>The "What's new" pop-up shown once after an update, from the notes embedded in this very build (no network needed).</summary>
public static class WhatsNew
{
    /// <summary>Notes of the running version in the UI language, falling back to English.</summary>
    public static string? EmbeddedNotes(string lang)
    {
        foreach (var l in new[] { lang, "en" })
        {
            using var s = typeof(WhatsNew).Assembly.GetManifestResourceStream($"Wander.Notes.{l}.md");
            if (s == null) continue;
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }
        return null;
    }

    /// <summary>Shows the pop-up when this is the first start of a version that was installed over another one. First installs stay quiet.</summary>
    public static void ShowIfNeeded(Window owner, Action openVersions)
    {
        var s = AppSettings.Current;
        string now = Updater.Current.ToString();
        string last = s.LastRunVersion;
        if (App.Secondary) return;
        s.LastRunVersion = now;
        AppSettings.Notify(raise: false);
        if (last.Length == 0 || last == now) return;
        Show(owner, openVersions);
    }

    public static void Show(Window owner, Action openVersions)
    {
        string? md = EmbeddedNotes(Loc.Current);
        if (md == null) return;
        var w = Dialogs.Create(owner, Tr("What's new in Wander {0}", Updater.Current), 560);
        var stack = new StackPanel { Margin = new Thickness(24, 20, 24, 18) };
        stack.Children.Add(new TextBlock { Text = Tr("Wander {0}", Updater.Current), FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        stack.Children.Add(new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = NotesView.Build(md) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var all = Dialogs.MakeButton(Tr("All versions"), (Style)Application.Current.Resources["WanderButton"]);
        var close = Dialogs.MakeButton(Tr("Close"), (Style)Application.Current.Resources["AccentButton"], true, true);
        all.Click += (_, _) => { w.Close(); openVersions(); };
        close.Click += (_, _) => w.Close();
        buttons.Children.Add(all); buttons.Children.Add(close);
        stack.Children.Add(buttons);
        w.Content = stack;
        w.ShowDialog();
    }
}
