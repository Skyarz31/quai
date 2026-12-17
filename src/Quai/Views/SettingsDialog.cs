using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

/// <summary>Réglages : volontairement courts. Tout s'applique tout de suite.</summary>
public static class SettingsDialog
{
    public static void Show(Window owner)
    {
        var s = AppSettings.Current;
        var w = Dialogs.Create(owner, "Réglages", 540);
        var root = new StackPanel { Margin = new Thickness(24, 18, 24, 22) };

        root.Children.Add(Section("Apparence"));
        root.Children.Add(Row("Thème", Segmented(new[] { ("vice", "Vice City"), ("system", "Système"), ("light", "Clair"), ("dark", "Sombre") }, s.Theme,
            v => { s.Theme = v; Skin.ApplyFromSettings(); AppSettings.Notify(raise: false); })));
        root.Children.Add(Row("Densité", Segmented(new[] { ("comfortable", "Confortable"), ("compact", "Compact") }, s.Density,
            v => { s.Density = v; AppSettings.Notify(); })));

        root.Children.Add(Section("Fichiers"));
        root.Children.Add(Row("Afficher les fichiers cachés", Switch(s.ShowHidden, on => { s.ShowHidden = on; AppSettings.Notify(); })));
        root.Children.Add(Row("Calculer la taille des dossiers", Switch(s.FolderSizes, on => { s.FolderSizes = on; AppSettings.Notify(); })));
        root.Children.Add(Row("Afficher les extensions", Switch(s.ShowExtensions, on => { s.ShowExtensions = on; AppSettings.Notify(); })));

        root.Children.Add(Section("Windows"));
        var startup = Switch(StartupRegistration.IsEnabled(), on =>
        {
            if (!StartupRegistration.Set(on)) Toast.Show("Impossible de modifier le démarrage automatique.", true);
        });
        root.Children.Add(Row("Lancer Quai au démarrage de Windows", startup));
        root.Children.Add(Note("Désactivé par défaut. Quand il est activé, Quai ajoute une seule entrée dans votre session (HKCU\\…\\Run), sans droits administrateur ; désactivez-le ici pour la retirer."));

        var dh = new Quai.Services.DefaultHandler();
        var defaultFolders = Switch(dh.IsEnabled(), on =>
        {
            string? exe = Environment.ProcessPath;
            bool ok = exe != null && (on ? dh.Enable(exe) : dh.Disable());
            if (!ok) Toast.Show("Impossible de modifier l'association des dossiers.", true);
            else { s.DefaultHandler = on; AppSettings.Notify(raise: false); }
        });
        root.Children.Add(Row("Ouvrir les dossiers avec Quai", defaultFolders));
        root.Children.Add(Note("Désactivé par défaut. Quand il est activé, Quai devient l'action par défaut des dossiers et des lecteurs pour les programmes qui les ouvrent (clés HKCU\\Software\\Classes\\Directory et Drive, sans droits administrateur). Désactivez-le ici pour tout remettre exactement comme avant. Win+E, le bureau et la barre des tâches restent à l'Explorateur de Windows."));

        root.Children.Add(Section("À propos"));
        root.Children.Add(Note($"Quai {typeof(App).Assembly.GetName().Version?.ToString(3)} · aucune télémétrie, aucun compte.\nRéglages : {AppSettings.FilePath}"));

        var close = Dialogs.MakeButton("Fermer", (Style)Application.Current.Resources["AccentButton"], true, true);
        close.HorizontalAlignment = HorizontalAlignment.Right; close.Margin = new Thickness(0, 18, 0, 0);
        close.Click += (_, _) => w.Close();
        root.Children.Add(close);
        w.Content = root;
        w.ShowDialog();
    }

    private static UIElement Section(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        return t;
    }

    private static UIElement Note(string text)
    {
        var t = Dialogs.Muted(text, 12);
        t.Margin = new Thickness(0, 2, 0, 4);
        t.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
        return t;
    }

    private static UIElement Row(string label, UIElement control)
    {
        var g = new Grid { MinHeight = 36, Margin = new Thickness(0, 2, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        Grid.SetColumn((FrameworkElement)control, 1);
        ((FrameworkElement)control).VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(t); g.Children.Add(control);
        return g;
    }

    private static UIElement Segmented((string Value, string Label)[] options, string current, Action<string> onChange)
    {
        var track = new Border { Style = (Style)Application.Current.Resources["SegTrack"] };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var buttons = new List<ToggleButton>();
        foreach (var (value, label) in options)
        {
            var b = new ToggleButton
            {
                Content = label, IsChecked = value == current, Style = (Style)Application.Current.Resources["Segment"],
                FontFamily = Skin.Font, Width = double.NaN, MinWidth = 70, Padding = new Thickness(12, 0, 12, 0), FontSize = 13,
            };
            string v = value;
            b.Click += (_, _) => { foreach (var o in buttons) o.IsChecked = ReferenceEquals(o, b); onChange(v); };
            buttons.Add(b); sp.Children.Add(b);
        }
        track.Child = sp;
        return track;
    }

    /// <summary>Interrupteur : piste 32 × 18, pastille 12 × 12 (comme Terminus).</summary>
    private static ToggleButton Switch(bool on, Action<bool> onChange)
    {
        var t = new ToggleButton { IsChecked = on, Cursor = System.Windows.Input.Cursors.Hand, Focusable = true };
        var track = new FrameworkElementFactory(typeof(Border), "Track");
        track.SetValue(Border.WidthProperty, 36.0); track.SetValue(Border.HeightProperty, 20.0);
        track.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        track.SetResourceReference(Border.BackgroundProperty, "TLineStrongBrush");
        var knob = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse), "Knob");
        knob.SetValue(FrameworkElement.WidthProperty, 14.0); knob.SetValue(FrameworkElement.HeightProperty, 14.0);
        knob.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        knob.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 0, 0, 0));
        knob.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TThumbBrush");
        track.AppendChild(knob);
        var tpl = new ControlTemplate(typeof(ToggleButton)) { VisualTree = track };
        var chk = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        chk.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("TAccentBrush"), "Track"));
        chk.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "Knob"));
        chk.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 3, 0), "Knob"));
        chk.Setters.Add(new Setter(System.Windows.Shapes.Shape.FillProperty, new DynamicResourceExtension("TOnAccentBrush"), "Knob"));
        tpl.Triggers.Add(chk);
        t.Template = tpl;
        t.Click += (_, _) => onChange(t.IsChecked == true);
        return t;
    }
}
