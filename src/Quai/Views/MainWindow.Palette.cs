using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

public sealed partial class MainWindow
{
    private CommandPalette? _palette;
    private Grid? _overlayRoot;

    private void ShowPalette()
    {
        _palette ??= CreatePalette();
        if (!_overlayRoot!.Children.Contains(_palette)) _overlayRoot.Children.Add(_palette);
        _palette.Open();
    }

    private CommandPalette CreatePalette() => new(Commands, ExtraItems, () => _view.FocusList());

    // ---------- Exécuter (équivalent de Win+R) ----------
    public void ShowRun(string initial = "")
    {
        var r = RunDialog.Show(this, initial);
        if (r is { } v) RunText(v.Text, v.Admin);
    }

    /// <summary>Exécute une saisie libre : dossier → ouvert dans Quai ; sinon lancé par Windows (programme, document, URL, shell:…).</summary>
    public void RunText(string text, bool admin = false)
    {
        string cwd = _view.Path;
        var t = RunCommand.Resolve(text, cwd);
        if (t.Kind == RunKind.None) return;
        RunCommand.Remember(text.Trim());
        if (t.Kind == RunKind.Folder) { Navigate(t.Target); return; }
        string? err = RunCommand.Start(t, cwd, admin);
        if (err != null) Toast.Show(err, true);
        else Toast.Show(admin ? $"Lancement de {t.Target} (administrateur)…" : $"Lancement de {t.Target}…");
    }

    private IEnumerable<PaletteItem> ExtraItems(string q)
    {
        var t = RunCommand.Resolve(q, _view.Path);
        if (t.Kind == RunKind.Folder) yield return new PaletteItem("Aller à " + t.Target, "Dossier", "", () => Navigate(t.Target), "\uE8DA");
        yield return new PaletteItem("Exécuter « " + q + " »", "Win+R", "", () => RunText(q), "\uE7C1");
        if (t.Kind is RunKind.Program)
            yield return new PaletteItem("Exécuter « " + q + " » en administrateur", "UAC", "", () => RunText(q, true), "\uEA18");
    }

    private IEnumerable<PaletteItem> Commands()
    {
        var l = new List<PaletteItem>();
        void C(string title, string group, string keys, Action run, string glyph = "\uE768", bool enabled = true) => l.Add(new PaletteItem(title, group, keys, run, glyph, enabled));
        bool sel = _view.SelectedCount > 0;
        bool real = _view.Path != FolderReader.ThisPc;

        C("Exécuter…", "Win+R", "Ctrl+Maj+R", () => ShowRun(), "\uE7C1");
        C("Aller au dossier… (modifier le chemin)", "Navigation", "Ctrl+L", () => _crumb.BeginEdit(), "\uE8DA");
        C("Précédent", "Navigation", "Alt+←", GoBack, "\uE72B");
        C("Suivant", "Navigation", "Alt+→", GoForward, "\uE72A");
        C("Dossier parent", "Navigation", "Alt+↑", GoUp, "\uE74A");
        C("Actualiser", "Navigation", "F5", () => _view.Refresh(), "\uE72C");
        C("Ce PC", "Navigation", "", () => Navigate(FolderReader.ThisPc), "\uE770");
        foreach (var (name, path) in new[] { ("Bureau", Known.Desktop), ("Téléchargements", Known.Downloads), ("Documents", Known.Documents), ("Images", Known.Pictures), ("Musique", Known.Music), ("Vidéos", Known.Videos), ("Dossier personnel", Known.Home) })
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) { string p = path; C("Aller à : " + name, "Navigation", "", () => Navigate(p), "\uE8DA"); }
        foreach (var f in AppSettings.Current.Favorites.Where(Directory.Exists)) { string p = f; C("Aller au favori : " + PathUtil.DisplayTitle(f), "Favoris", "", () => Navigate(p), "\uE734"); }
        foreach (var d in DriveInfo.GetDrives()) { string p = d.Name; C("Aller au lecteur " + d.Name.TrimEnd('\\'), "Lecteurs", "", () => Navigate(p), "\uEDA2"); }

        C("Nouvel onglet", "Onglets", "Ctrl+T", () => OpenInNewTab(_view.Path), "\uE710");
        C("Fermer l'onglet", "Onglets", "Ctrl+W", () => CloseTab(_tab), "\uE711");
        C("Nouvelle fenêtre", "Fenêtre", "Ctrl+N", () => ShellExtras.NewWindow(_view.Path), "\uE8A7");

        C("Copier", "Fichiers", "Ctrl+C", () => CopySelection(false), "\uE8C8", sel);
        C("Couper", "Fichiers", "Ctrl+X", () => CopySelection(true), "\uE8C6", sel);
        C("Coller", "Fichiers", "Ctrl+V", () => Paste(), "\uE77F", real);
        C("Renommer", "Fichiers", "F2", RenameSelection, "\uE8AC", sel);
        C("Supprimer (corbeille)", "Fichiers", "Suppr", () => DeleteSelection(false), "\uE74D", sel);
        C("Supprimer définitivement", "Fichiers", "Maj+Suppr", () => DeleteSelection(true), "\uE74D", sel);
        C("Nouveau dossier", "Fichiers", "Ctrl+Maj+N", NewFolder, "\uE8F4", real);
        C("Nouveau document texte", "Fichiers", "", NewFile, "\uE8A5", real);
        C("Copier le chemin", "Fichiers", "Ctrl+Maj+C", CopyPath, "\uE71B");
        C("Propriétés", "Fichiers", "Alt+Entrée", ShowProperties, "\uE946");
        C("Compresser en ZIP", "Fichiers", "", ZipSelection, "\uF012", sel);
        C("Extraire le ZIP ici", "Fichiers", "", ExtractSelection, "\uF012", sel);
        C("Ouvrir dans le Terminal", "Fichiers", "", () => ShellExtras.OpenTerminal(_view.Path), "\uE756", real);
        C("Tout sélectionner", "Fichiers", "Ctrl+A", () => _view.SelectAll(), "\uE8B3");
        C("Inverser la sélection", "Fichiers", "", () => _view.InvertSelection(), "\uE8B3");
        C("Filtrer ce dossier", "Fichiers", "Ctrl+F", () => { _filter.Focus(); _filter.SelectAll(); }, "\uE71C");

        C("Vue Détails", "Affichage", "Ctrl+1", () => SetView("details"), "\uE80A");
        C("Vue Liste", "Affichage", "Ctrl+2", () => SetView("list"), "\uE8FD");
        C("Vue Icônes", "Affichage", "Ctrl+3", () => SetView("icons"), "\uE8A9");
        C("Afficher/masquer les fichiers cachés", "Affichage", "Ctrl+H", ToggleHidden, "\uE7B3");
        C("Afficher/masquer les extensions", "Affichage", "", ToggleExtensions, "\uE8A5");
        C("Afficher/masquer la barre latérale", "Affichage", "Ctrl+B", ToggleSidebar, "\uE700");

        C("Thème : Vice City", "Thème", "", () => SetTheme("vice"), "\uE790");
        C("Thème : Système", "Thème", "", () => SetTheme("system"), "\uE790");
        C("Thème : Clair", "Thème", "", () => SetTheme("light"), "\uE706");
        C("Thème : Sombre", "Thème", "", () => SetTheme("dark"), "\uE708");
        C("Réglages", "Quai", "", () => SettingsDialog.Show(this), "\uE713");
        C("Palette de commandes", "Quai", "Ctrl+K", ShowPalette, "\uE721");
        ExtraCommands(C);
        return l;
    }

    // Les phases suivantes (double volet, aperçu, recherche…) ajoutent leurs commandes ici.
    private partial void ExtraCommands(Action<string, string, string, Action, string, bool> c);

    public void SetTheme(string theme)
    {
        AppSettings.Current.Theme = theme;
        Skin.ApplyFromSettings();
        AppSettings.Notify(raise: false);
    }

    public void ToggleSidebar()
    {
        AppSettings.Current.ShowSidebar = !AppSettings.Current.ShowSidebar;
        ApplySidebar();
        AppSettings.Notify(raise: false);
    }
}
