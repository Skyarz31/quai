using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// "How do you want to open this file?", by Wander: the apps Windows knows for this type, and any program of the PC. The choice can be kept for the type:
/// it then counts in Wander only, because Windows lets no program change its own default apps.
/// </summary>
internal static class AppPicker
{
    /// <summary>Bench and tests: the window that is open.</summary>
    internal static Window? LastForTest;

    public static void Show(string path)
    {
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive) ?? Application.Current.MainWindow;
        if (owner is { WindowState: WindowState.Minimized }) owner = null;      // asked from the desktop: it would be hidden with it
        var w = Dialogs.Create(owner, Tr("Open with"), 460);
        LastForTest = w;
        string ext = OpenWithApps.TypeOf(path);
        var apps = OpenWithApps.For(path);
        var stack = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        stack.Children.Add(new TextBlock { Text = Tr("How do you want to open “{0}”?", Path.GetFileName(path)), TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 0, 0, 10) });

        var list = new ListBox { MaxHeight = 340, Style = (Style)Application.Current.Resources["WanderList"] };
        AutomationProperties.SetName(list, Tr("Open with"));
        foreach (var a in apps) list.Items.Add(Line(a));
        list.SelectedIndex = apps.Count > 0 ? 0 : -1;
        stack.Children.Add(list);
        var find = Dialogs.MakeButton(Tr("Find an app on this PC…"), (Style)Application.Current.Resources["WanderButton"]);
        find.HorizontalAlignment = HorizontalAlignment.Left; find.Margin = new Thickness(0, 8, 0, 0);
        stack.Children.Add(find);

        var always = new CheckBox { Content = new TextBlock { Text = Tr("Always use this app for {0} files in Wander", ext), TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 14, 0, 0) };
        always.IsChecked = OpenWithApps.Kept(path) != null;
        if (OpenWithApps.CanKeep(ext)) stack.Children.Add(always);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = Dialogs.MakeButton(Tr("Cancel"), (Style)Application.Current.Resources["WanderButton"], isCancel: true);
        var ok = Dialogs.MakeButton(Tr("Open"), (Style)Application.Current.Resources["AccentButton"], isDefault: true);
        buttons.Children.Add(cancel); buttons.Children.Add(ok);
        stack.Children.Add(buttons);
        w.Content = stack;

        OpenWithApp? chosen = null;
        void Accept() { if (list.SelectedItem is ListBoxItem { Tag: OpenWithApp a }) { chosen = a; w.Close(); } }
        list.SelectionChanged += (_, _) => ok.IsEnabled = list.SelectedItem != null;
        ok.IsEnabled = list.SelectedItem != null;
        ok.Click += (_, _) => Accept();
        cancel.Click += (_, _) => w.Close();
        list.MouseDoubleClick += (_, e) => { if (e.OriginalSource is DependencyObject o && ItemsControl.ContainerFromElement(list, o) != null) Accept(); };
        find.Click += (_, _) =>
        {
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (FileDialogWindow.Ask(w, FileDialogMode.Open, Tr("Choose an app"), folder: programs, types: (Tr("Programs"), new[] { "*.exe", "*.com", "*.lnk" })) is not { } program) return;
            if (Path.GetExtension(program).Equals(".lnk", StringComparison.OrdinalIgnoreCase) && FileLauncher.ShortcutTarget(program) is { } target) program = target;
            // seen in the list before it is started: the box below can still be ticked
            int at = list.Items.Cast<ListBoxItem>().ToList().FindIndex(i => string.Equals(((OpenWithApp)i.Tag).Id, program, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                var a = OpenWithApps.Program(program);
                apps.Add(a);
                list.Items.Insert(at = 0, Line(a));
            }
            list.SelectedIndex = at;
            list.ScrollIntoView(list.SelectedItem);
        };
        w.Loaded += (_, _) => { if (list.SelectedItem is ListBoxItem i) i.Focus(); else find.Focus(); };
        w.ShowDialog();
        if (LastForTest == w) LastForTest = null;
        try
        {
            if (chosen == null) return;
            if (OpenWithApps.CanKeep(ext)) OpenWithApps.Keep(path, always.IsChecked == true ? chosen : null);
            if (OpenWithApps.Launch(chosen, path) is { } error) Toast.Show(Tr("Could not open with {0}: {1}", chosen.Name, error), true);
        }
        finally { OpenWithApps.Release(apps); }
    }

    private static ListBoxItem Line(OpenWithApp a)
    {
        var row = new DockPanel { Margin = new Thickness(2, 5, 2, 5) };
        row.Children.Add(new Image { Source = a.Icon, Width = 24, Height = 24, Margin = new Thickness(0, 0, 12, 0) });
        if (a.IsDefault)
        {
            var d = Dialogs.Muted(Tr("default"), 12);
            d.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(d, Dock.Right);
            row.Children.Add(d);
        }
        row.Children.Add(new TextBlock { Text = a.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var item = new ListBoxItem { Content = row, Tag = a };
        AutomationProperties.SetName(item, a.Name);
        return item;
    }
}
