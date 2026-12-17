using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

/// <summary>« Exécuter » : l'équivalent de Win+R, dans Quai (Ctrl+Maj+R). Programmes, dossiers, documents, adresses Internet, commandes shell:.</summary>
public static class RunDialog
{
    /// <summary>Retourne (saisie, administrateur) ou null si annulé.</summary>
    public static (string Text, bool Admin)? Show(Window owner, string initial = "")
    {
        var w = Dialogs.Create(owner, "Exécuter", 520);
        var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        stack.Children.Add(new TextBlock
        {
            Text = "Tapez le nom d'un programme, d'un dossier, d'un document ou d'une ressource Internet, et Quai l'ouvrira pour vous.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12),
        });
        var box = new TextBox { Text = initial };
        stack.Children.Add(box);

        var history = new ListBox { MaxHeight = 150, Margin = new Thickness(0, 8, 0, 0), Style = (Style)Application.Current.Resources["QuaiList"] };
        foreach (var h in AppSettings.Current.RunHistory) history.Items.Add(h);
        if (history.Items.Count > 0)
        {
            var lbl = Dialogs.Muted("Récents", 12); lbl.Margin = new Thickness(2, 12, 0, 0);
            stack.Children.Add(lbl);
            stack.Children.Add(history);
        }
        var admin = new CheckBox { Content = "Exécuter avec les privilèges d'administrateur (Ctrl+Maj+Entrée)", Margin = new Thickness(0, 14, 0, 0) };
        stack.Children.Add(admin);
        stack.Children.Add(Dialogs.Muted("Exemples : notepad · cmd · %APPDATA% · shell:startup · ms-settings:display · https://… · C:\\dossier", 12));
        ((TextBlock)stack.Children[^1]).Margin = new Thickness(0, 8, 0, 0);

        (string, bool)? result = null;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var browse = Dialogs.MakeButton("Parcourir…", (Style)Application.Current.Resources["QuaiButton"]);
        var cancel = Dialogs.MakeButton("Annuler", (Style)Application.Current.Resources["QuaiButton"], false, true);
        var ok = Dialogs.MakeButton("OK", (Style)Application.Current.Resources["AccentButton"], true);
        void Accept() { if (box.Text.Trim().Length == 0) return; result = (box.Text.Trim(), admin.IsChecked == true); w.Close(); }
        ok.Click += (_, _) => Accept();
        cancel.Click += (_, _) => w.Close();
        browse.Click += (_, _) =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Parcourir", CheckFileExists = true };
            if (d.ShowDialog(w) == true) { box.Text = "\"" + d.FileName + "\""; box.CaretIndex = box.Text.Length; }
        };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control | ModifierKeys.Shift)) { admin.IsChecked = true; Accept(); e.Handled = true; }
            else if (e.Key == Key.Down && history.Items.Count > 0) { history.Focus(); history.SelectedIndex = Math.Max(0, history.SelectedIndex); e.Handled = true; }
        };
        history.SelectionChanged += (_, _) => { if (history.SelectedItem is string s) { box.Text = s; box.CaretIndex = s.Length; } };
        history.MouseDoubleClick += (_, _) => Accept();
        buttons.Children.Add(browse); buttons.Children.Add(cancel); buttons.Children.Add(ok);
        stack.Children.Add(buttons);
        w.Content = stack;
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        w.ShowDialog();
        return result is { } r ? (r.Item1, r.Item2) : null;
    }
}
