using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

public sealed partial class MainWindow
{
    private ColumnDefinition? _railCol;
    private Border? _rail;

    private void ApplySidebar()
    {
        bool on = AppSettings.Current.ShowSidebar;
        if (_railCol != null) _railCol.Width = on ? new GridLength(228) : new GridLength(0);
        if (_rail != null) _rail.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    // ============================ Double volet / aperçu ============================
    private PreviewPane? _previewPane;
    private bool _rightLoaded;

    private void ApplyPaneLayout()
    {
        var c = _panes.ColumnDefinitions;
        bool prev = AppSettings.Current.ShowPreview;
        c[1].Width = new GridLength(_dual ? 8 : 0);
        c[2].Width = _dual ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        c[2].MinWidth = _dual ? 220 : 0;
        c[3].Width = new GridLength(prev ? 8 : 0);
        c[4].Width = new GridLength(prev ? 340 : 0);
        _split1.Visibility = _dual ? Visibility.Visible : Visibility.Collapsed;
        _cardR.Visibility = _dual ? Visibility.Visible : Visibility.Collapsed;
        _cardP.Visibility = prev ? Visibility.Visible : Visibility.Collapsed;
        _cardL.Margin = new Thickness(14, 0, _dual || prev ? 0 : 14, 0);
        _cardR.Margin = new Thickness(0, 0, prev ? 0 : 14, 0);
        UpdatePaneVisuals();
    }

    private void UpdatePaneVisuals()
    {
        string a = "TAccentBrush", n = "TLineBrush";
        _cardL.SetResourceReference(Border.BorderBrushProperty, _dual && _active == 0 ? a : n);
        _cardR.SetResourceReference(Border.BorderBrushProperty, _dual && _active == 1 ? a : n);
        _cardP.SetResourceReference(Border.BorderBrushProperty, n);
    }

    public void SetActivePane(int p)
    {
        if (!_dual) p = 0;
        if (_active == p) return;
        _active = p;
        UpdatePaneVisuals();
        _filter.Text = _view.Filter;
        _side.SetCurrent(_tab.Path);
        UpdateNavButtons();
        UpdateStatus();
        UpdatePreview();
    }

    private void UpdateNavButtons()
    {
        _back.IsEnabled = _tab.CanBack;
        _forward.IsEnabled = _tab.CanForward;
        _up.IsEnabled = _tab.Path != FolderReader.ThisPc;
        Title = PathUtil.DisplayTitle(_tab.Path) + " — Quai";
    }

    private void ToggleDualPane()
    {
        _dual = !_dual;
        if (_dual)
        {
            if (!_rightLoaded)
            {
                string p = AppSettings.Current.RightPath;
                if (string.IsNullOrEmpty(p) || (p != FolderReader.ThisPc && !Directory.Exists(p))) p = _tabL.Path;
                _tabR = new TabState { Path = p };
                _viewR.ApplyView(AppSettings.Current.View);
                _viewR.Load(p);
                _crumbR.SetPath(p);
                _rightLoaded = true;
            }
        }
        else SetActivePane(0);
        ApplyPaneLayout();
        AppSettings.Current.DualPane = _dual;
        AppSettings.Notify(raise: false);
        if (_dual) { _active = 0; SetActivePane(1); _viewR.FocusList(); }
    }

    private void SwitchPane()
    {
        if (!_dual) return;
        SetActivePane(1 - _active);
        _view.FocusList();
    }

    /// <summary>Copie ou déplace la sélection du volet actif vers le dossier de l'autre volet.</summary>
    public void TransferToOtherPane(bool move)
    {
        if (!_dual) { Toast.Show("Activez le double volet (F3)."); return; }
        var other = _active == 0 ? _viewR : _viewL;
        var t = Targets();
        if (t.Count == 0) return;
        if (other.Path == FolderReader.ThisPc) { Toast.Show("L'autre volet n'est pas un dossier.", true); return; }
        Enqueue(new OperationJob(move ? OpKind.Move : OpKind.Copy, t.Select(i => i.FullPath).ToList(), other.Path));
    }

    /// <summary>Ouvre dans l'autre volet le dossier du volet actif (ou le dossier sélectionné).</summary>
    private void MirrorToOtherPane()
    {
        if (!_dual) ToggleDualPane();
        string path = _view.Selected is [{ IsDir: true } d] && !d.IsDrive ? d.FullPath : _view.Path;
        int target = 1 - _active;
        int keep = _active;
        SetActivePane(target);
        Navigate(path);
        SetActivePane(keep);
    }

    public void TogglePreview()
    {
        var s = AppSettings.Current;
        s.ShowPreview = !s.ShowPreview;
        if (s.ShowPreview && _previewPane == null) { _previewPane = new PreviewPane(); _cardP.Child = _previewPane; }
        ApplyPaneLayout();
        UpdatePreview();
        AppSettings.Notify(raise: false);
    }

    private void UpdatePreview()
    {
        if (AppSettings.Current.ShowPreview && _previewPane != null) _previewPane.Show(_view.Selected, _view.Path);
    }

    // ---------- ZIP ----------
    public async void ZipSelection()
    {
        var t = Targets();
        if (t.Count == 0 || _view.Path == FolderReader.ThisPc) return;
        Toast.Show("Compression en cours…");
        try
        {
            string zip = await ShellExtras.ZipAsync(t.Select(i => i.FullPath).ToList(), _view.Path);
            Toast.Show("Archive créée : " + Path.GetFileName(zip));
        }
        catch (Exception ex) { Toast.Show("Compression impossible : " + ex.Message, true); }
    }

    public async void ExtractSelection()
    {
        var zips = Targets().Where(i => !i.IsDir && i.Ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
        if (zips.Count == 0) { Toast.Show("Sélectionnez un fichier .zip."); return; }
        Toast.Show("Extraction en cours…");
        foreach (var z in zips)
        {
            try { string d = await ShellExtras.UnzipAsync(z.FullPath); Toast.Show("Extrait dans : " + Path.GetFileName(d)); }
            catch (Exception ex) { Toast.Show("Extraction impossible : " + ex.Message, true); }
        }
    }

    // ---------- Nouveau ▸ ----------
    private void NewFromEntry(NewEntry e)
    {
        string dir = _view.Path;
        if (dir == FolderReader.ThisPc) return;
        string? name = ShellExtras.CreateNew(dir, e, out string? err);
        if (name == null) { Toast.Show(err ?? "Création impossible.", true); return; }
        var it = _view.AddCreated(name, false);
        if (it != null) _view.BeginRename(it);
    }

    private void NewShortcut()
    {
        string dir = _view.Path;
        if (dir == FolderReader.ThisPc) return;
        string? target = Dialogs.Prompt(this, "Créer un raccourci", "Emplacement de l'élément (chemin d'un fichier, d'un dossier ou adresse Internet) :");
        if (string.IsNullOrWhiteSpace(target)) return;
        target = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));
        string baseName = Directory.Exists(target) || File.Exists(target) ? Path.GetFileName(target.TrimEnd('\\')) : "Raccourci";
        if (baseName.Length == 0) baseName = "Raccourci";
        string name = PathUtil.UniqueName(dir, baseName + " - Raccourci.lnk", false);
        if (ShellExtras.CreateShortcut(Path.Combine(dir, name), target, out string? err) == null) { Toast.Show("Raccourci impossible : " + err, true); return; }
        var it = _view.AddCreated(name, false);
        if (it != null) _view.BeginRename(it);
    }

    private void ShortcutToSelection()
    {
        var t = Targets();
        if (t.Count != 1) return;
        string dir = _view.Path;
        string name = PathUtil.UniqueName(dir, t[0].Name + " - Raccourci.lnk", false);
        if (ShellExtras.CreateShortcut(Path.Combine(dir, name), t[0].FullPath, out string? err) == null) { Toast.Show("Raccourci impossible : " + err, true); return; }
        _view.AddCreated(name, false);
    }

    private void ShowForTest()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "--show");
        if (i < 0 || i + 1 >= args.Length) return;
        string what = args[i + 1];
        Dispatcher.BeginInvoke(new Action(() =>
        {
            switch (what)
            {
                case "palette": ShowPalette(); break;
                case "run": ShowRun(); break;
                case "settings": SettingsDialog.Show(this); break;
                case "dual": ToggleDualPane(); break;
                case "both":
                    ToggleDualPane(); TogglePreview();
                    _viewL.SelectByName("README.md");
                    break;
            }
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private partial void ExtraCommands(Action<string, string, string, Action, string, bool> c)
    {
        c("Annuler : " + (_undo.UndoText ?? "rien"), "Fichiers", "Ctrl+Z", UndoLast, "\uE7A7", _undo.CanUndo);
        c("Rétablir : " + (_undo.RedoText ?? "rien"), "Fichiers", "Ctrl+Y", RedoLast, "\uE7A6", _undo.CanRedo);
        c("Renommer en masse", "Fichiers", "F2 (plusieurs éléments)", BulkRenameSelection, "\uE8AC", _view.SelectedCount > 1);
        c("Double volet (afficher/masquer)", "Affichage", "F3", ToggleDualPane, "\uE89F", true);
        c("Aperçu et détails (afficher/masquer)", "Affichage", "Alt+P", TogglePreview, "\uE8A1", true);
        c("Copier vers l'autre volet", "Double volet", "F5", () => TransferToOtherPane(false), "\uE8C8", _dual && _view.SelectedCount > 0);
        c("Déplacer vers l'autre volet", "Double volet", "F6", () => TransferToOtherPane(true), "\uE8C6", _dual && _view.SelectedCount > 0);
        c("Ouvrir ce dossier dans l'autre volet", "Double volet", "", MirrorToOtherPane, "\uE89F", true);
        c("Changer de volet", "Double volet", "Tab", SwitchPane, "\uE89F", _dual);
    }
}
