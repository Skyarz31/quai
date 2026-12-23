using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>Settings › Check-up: what is wrong and a button to repair it (see <see cref="CheckUp"/>), then the saved copies of the settings.</summary>
internal static class CheckUpPage
{
    public static UIElement Build(Window w, Window owner)
    {
        var root = new StackPanel();
        var results = new StackPanel();
        var copies = new StackPanel();
        root.Children.Add(results);
        root.Children.Add(copies);
        _ = Look(w, results, "");
        ShowCopies(w, owner, copies);
        return root;
    }

    private static async System.Threading.Tasks.Task Look(Window w, StackPanel results, string done)
    {
        results.Children.Clear();
        var wait = new ProgressBar { Style = (Style)Application.Current.Resources["Gauge"], IsIndeterminate = true, Height = 3, Margin = new Thickness(0, 18, 0, 18) };
        results.Children.Add(SettingsDialog.Card(null, Line("\uE895", "TMutedBrush", Tr("Looking…"), Tr("A few seconds at most."), null), wait));
        var found = await CheckUp.RunAsync();
        results.Children.Clear();

        int problems = found.Count(f => f.State == Health.Problem);
        var again = SettingsDialog.Button(Tr("Check again"), () => _ = Look(w, results, ""));
        string text = problems == 0 ? Tr("Wander works as it should.") : problems == 1 ? Tr("One problem found.") : Tr("{0} problems found.", problems);
        results.Children.Add(SettingsDialog.Card(null, Line(problems == 0 ? "\uE73E" : "\uE7BA", problems == 0 ? "TOkBrush" : "TDangerBrush", text, done.Length > 0 ? done : Tr("Nothing was changed. Each repair waits for your click."), again)));

        var rows = found.Select(f =>
        {
            Button? b = null;
            if (f.Repair != null)
            {
                b = SettingsDialog.Button(f.Button!, () =>
                {
                    string? error = f.Repair();
                    if (error != null) { Toast.Show(error, true); return; }
                    if (f.Button == Tr("Open")) return;
                    AppSettings.Notify();
                    (w.Owner as MainWindow)?.ReloadSidebar();
                    _ = Look(w, results, Tr("Done: {0}", f.Title));
                });
            }
            var (glyph, brush) = f.State switch { Health.Good => ("\uE73E", "TOkBrush"), Health.Info => ("\uE946", "TMutedBrush"), _ => ("\uE7BA", "TDangerBrush") };
            return Line(glyph, brush, f.Title, f.Text, b);
        }).ToArray();
        results.Children.Add(SettingsDialog.Card(Tr("What was checked"), rows));
    }

    /// <summary>A row with a sign in front, so that the state does not depend on the color alone.</summary>
    private static UIElement Line(string glyph, string brush, string title, string text, Button? button)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var sign = new TextBlock { Text = glyph, FontFamily = Skin.Icons, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
        sign.SetResourceReference(TextBlock.ForegroundProperty, brush);
        g.Children.Add(sign);
        var row = SettingsDialog.Row(title, text, (FrameworkElement?)button ?? new Border());
        Grid.SetColumn(row, 1);
        g.Children.Add(row);
        return g;
    }

    private static string When(DateTime d) => d.ToString("f", System.Globalization.CultureInfo.CurrentCulture);

    private static void ShowCopies(Window w, Window owner, StackPanel host)
    {
        host.Children.Clear();
        var rows = new List<UIElement>
        {
            SettingsDialog.Row(Tr("Copy the settings now"), Tr("Settings, favorites and color labels. Wander also does it by itself, once a day, when something changes."), SettingsDialog.Button(Tr("Copy"), () =>
            {
                try { SettingsHistory.KeepNow(); ShowCopies(w, owner, host); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast.Show(ex.Message, true); }
            })),
        };
        rows.Add(SettingsDialog.Row(Tr("Take the settings to another PC"), Tr("Settings, favorites and color labels in one file. It does not hold your tabs nor the folders you opened."), Two(
            SettingsDialog.Button(Tr("Export…"), () =>
            {
                var d = new Microsoft.Win32.SaveFileDialog { FileName = "Wander.json", DefaultExt = ".json", Filter = Tr("Wander settings") + "|*.json" };
                if (d.ShowDialog(w) != true) return;
                try { SettingsHistory.Export(d.FileName); Toast.Show(Tr("Settings exported: {0}", Path.GetFileName(d.FileName))); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast.Show(ex.Message, true); }
            }),
            SettingsDialog.Button(Tr("Import…"), () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Filter = Tr("Wander settings") + "|*.json", CheckFileExists = true };
                if (d.ShowDialog(w) == true) PutBack(d.FileName, Tr("Import these settings?"), Tr("Your settings, favorites and color labels are replaced by those of “{0}”. The present ones are copied first; your tabs do not change. Wander restarts.", Path.GetFileName(d.FileName)), Tr("Import and restart"));
            }))));
        foreach (var c in SettingsHistory.List())
            rows.Add(SettingsDialog.Row(When(c.When), Format.Count(c.Favorites, "favorite", "favorites") + "  ·  " + Format.Count(c.Labels, "color label", "color labels"), SettingsDialog.Button(Tr("Restore"), () => PutBack(c.File, Tr("Restore these settings?"), Tr("Settings, favorites and color labels go back to {0}. The present ones are copied first; your tabs do not change. Wander restarts.", When(c.When)), Tr("Restore and restart")))));
        host.Children.Add(SettingsDialog.Card(Tr("Saved copies of the settings"), rows.ToArray()));

        static StackPanel Two(Button a, Button b)
        {
            b.Margin = new Thickness(8, 0, 0, 0);
            return new StackPanel { Orientation = Orientation.Horizontal, Children = { a, b } };
        }

        void PutBack(string file, string title, string text, string button)
        {
                if (!Dialogs.Confirm(w, title, text, null, button, false)) return;
                try
                {
                    if (!SettingsHistory.Restore(file, AppSettings.Current)) { Toast.Show(Tr("This copy cannot be read."), true); return; }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast.Show(ex.Message, true); return; }
                ColumnModel.LoadFromSettings();
                AppSettings.Save();
                w.Close();
                owner.Dispatcher.BeginInvoke(new Action(() => { if (!AppRestart.Now()) Toast.Show(Tr("Could not restart Wander."), true); }));
        }
    }
}
