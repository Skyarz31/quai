using System;
using System.Windows;
using System.Windows.Controls;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// Shown once, at the first start: what Wander needs to take the place of the Windows explorer, each part with its own switch, and why
/// administrator rights are useful, BEFORE Windows asks for its authorization. Nothing is changed until "Continue".
/// </summary>
public static class SetupWindow
{
    public static void ShowIfNeeded(Window owner)
    {
        if (App.Secondary || AppSettings.Current.SetupSeen) return;
        Show(owner);
    }

    public static void Show(Window owner)
    {
        var s = AppSettings.Current;
        bool canElevate = AdminCompanion.AccountCanElevate();
        bool ready = true, folders = true, admin = canElevate;
        var w = Dialogs.Create(owner, Tr("Replace the Windows explorer"), 600);
        var stack = new StackPanel { Margin = new Thickness(26, 22, 26, 20) };
        stack.Children.Add(new TextBlock { Text = Tr("Replace the Windows explorer"), FontSize = 22, FontWeight = FontWeights.SemiBold });
        var intro = Dialogs.Muted(Tr("Choose what Wander takes over. Nothing changes before you click Continue, and each part can be turned off in the settings."), 13.5);
        intro.Margin = new Thickness(0, 6, 0, 12);
        stack.Children.Add(intro);

        stack.Children.Add(Part(Tr("Always ready"), Tr("Wander starts with Windows without opening a window, and stays near the clock when you close it."), ready, on => ready = on));
        stack.Children.Add(Part(Tr("Folders and Win+E"), Tr("Programs, Win+E, This PC and the Recycle Bin open in Wander."), folders, on => folders = on));

        // the administrator part: yellow, with the reason, what it never does and the risk
        Border? box = null;
        if (canElevate)
        {
            box = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(14, 8, 14, 12), Margin = new Thickness(0, 10, 0, 0) };
            box.Background = AdminNotice.PaleYellow; box.BorderBrush = AdminNotice.Yellow;
            System.Windows.Documents.TextElement.SetForeground(box, AdminNotice.OnYellow);
            var inside = new StackPanel();
            inside.Children.Add(Part(Tr("Administrator rights, asked only once"), null, admin, on => admin = on, AdminNotice.OnYellow));
            foreach (var line in new[]
            {
                Tr("Why: Windows does not let a normal program change files in protected places such as Program Files, nor replace the Open and Save windows of programs that run as administrator."),
                Tr("How: Wander stays a normal program. A small companion with these rights does only that, and a yellow message tells you each time it uses them. Windows does not ask again: the companion does, with one click, good for ten minutes."),
                Tr("Never: the Windows folder, whole drives and your profile folders are always refused."),
                Tr("The risk: a malicious program already on this PC could try to use the companion. Turn this off if you prefer Windows to ask you each time."),
            })
            {
                var t = new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 6, 0, 0) };
                t.Foreground = AdminNotice.OnYellow;
                inside.Children.Add(t);
            }
            box.Child = inside;
            stack.Children.Add(box);
            var next = Dialogs.Muted(Tr("After Continue, Windows shows its own window to ask for your authorization: choose Yes."), 12.5);
            next.Margin = new Thickness(2, 10, 0, 0);
            stack.Children.Add(next);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var later = Dialogs.MakeButton(Tr("Not now"), (Style)Application.Current.Resources["WanderButton"], isCancel: true);
        var go = Dialogs.MakeButton(Tr("Continue"), (Style)Application.Current.Resources["AccentButton"], isDefault: true);
        bool accepted = false;
        later.Click += (_, _) => w.Close();
        go.Click += (_, _) => { accepted = true; w.Close(); };
        buttons.Children.Add(later); buttons.Children.Add(go);
        stack.Children.Add(buttons);
        w.Content = stack;
        w.ShowDialog();

        if (App.Secondary) return;   // test: looks only
        s.SetupSeen = true;
        AppSettings.Notify(raise: false);
        if (accepted) Apply(ready, folders, admin);
    }

    private static async void Apply(bool ready, bool folders, bool admin)
    {
        var s = AppSettings.Current;
        bool ok = true;
        if (ready) { s.StayReady = true; ok &= StartupRegistration.Set(true); }
        if (folders && Environment.ProcessPath is { } exe) { bool on = new DefaultHandler().Enable(exe); s.DefaultHandler |= on; ok &= on; }
        AppSettings.Notify();
        App.SyncBackground();
        if (admin) await TurnAdminOn();
        else Toast.Show(ok ? Tr("Wander now replaces the Windows explorer.") : Tr("Some parts could not be set up: see the settings."), !ok);
    }

    /// <summary>Asks Windows for the authorization and reports. True when the companion is there.</summary>
    public static async System.Threading.Tasks.Task<bool> TurnAdminOn()
    {
        bool ok = await AdminCompanion.InstallAsync();
        if (ok) Toast.Show(Tr("Administrator rights are ready: a yellow message will tell you each time they are used."), warn: true, seconds: 6);
        else Toast.Show(Tr("Administrator rights were not set up: Windows did not get your authorization. Wander will ask each time instead."), true);
        return ok;
    }

    private static UIElement Part(string title, string? text, bool on, Action<bool> changed, System.Windows.Media.Brush? ink = null)
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var texts = new StackPanel { Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        var heading = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        if (ink != null) heading.Foreground = ink;
        texts.Children.Add(heading);
        if (text != null) texts.Children.Add(Dialogs.Muted(text, 13));
        var sw = SettingsDialog.Switch(on, changed);
        sw.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(sw, 1);
        g.Children.Add(texts); g.Children.Add(sw);
        return g;
    }
}
