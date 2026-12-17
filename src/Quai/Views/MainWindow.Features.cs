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

    private void ToggleDualPane() { }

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
            }
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private partial void ExtraCommands(Action<string, string, string, Action, string, bool> c)
    {
    }
}
