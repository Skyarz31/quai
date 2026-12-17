using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Quai.Core;
using Quai.Native;
using Quai.Services;

namespace Quai.Views;

public sealed partial class MainWindow
{
    private static object Glyph(string g)
    {
        var t = new TextBlock { Text = g, FontFamily = Skin.Icons, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8 };
        return t;
    }

    private static MenuItem Item(string header, string glyph, Action click, string gesture = "", bool enabled = true)
    {
        var mi = new MenuItem { Header = header, IsEnabled = enabled, InputGestureText = gesture };
        if (glyph.Length > 0) mi.Icon = Glyph(glyph);
        mi.Click += (_, _) => click();
        return mi;
    }

    /// <summary>
    /// Menu clic droit : le menu Quai apparaît tout de suite ; les entrées natives de Windows (partage, 7-Zip, Git…)
    /// sont demandées sur un thread séparé et s'ajoutent à la suite, sans jamais retarder l'affichage.
    /// </summary>
    private void ShowContextMenu(FileItem? clicked)
    {
        var sel = clicked == null ? new List<FileItem>() : _view.Selected;
        bool background = sel.Count == 0;
        var menu = new ContextMenu
        {
            PlacementTarget = _view, Placement = PlacementMode.MousePoint,
            MaxHeight = SystemParameters.WorkArea.Height - 40,
        };

        if (_view.IsThisPc && background)
        {
            menu.Items.Add(Item("Actualiser", "", () => _view.Refresh(), "F5"));
            menu.IsOpen = true;
            return;
        }
        if (background) BuildBackgroundMenu(menu);
        else BuildItemMenu(menu, sel);

        // ----- entrées natives -----
        string[] paths = background ? new[] { _view.Path } : sel.Select(s => s.FullPath).ToArray();
        bool extended = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        bool open = true;
        ShellContextMenu? session = null;
        menu.Closed += (_, _) =>
        {
            open = false;
            session?.DisposeAsync();
        };
        menu.IsOpen = true;
        if (_view.IsThisPc) return;
        _ = AppendNativeAsync();

        async System.Threading.Tasks.Task AppendNativeAsync()
        {
            ShellContextMenu? s;
            try { s = await ShellContextMenu.CreateAsync(paths, background, extended, Handle); }
            catch { return; }
            if (s == null) return;
            if (!open) { s.DisposeAsync(); return; }
            session = s;
            if (s.Items.Count == 0) return;
            menu.Items.Add(new Separator());
            foreach (var n in s.Items) menu.Items.Add(ToWpf(n, s));
        }
    }

    private static Control ToWpf(NativeMenuItem n, ShellContextMenu session)
    {
        if (n.Separator) return new Separator();
        var mi = new MenuItem { Header = n.Text.Replace("_", "__"), IsEnabled = n.Enabled, InputGestureText = n.Shortcut };
        if (n.Icon != null) mi.Icon = new Image { Source = n.Icon, Width = 16, Height = 16 };
        else if (n.Checked) mi.Icon = Glyph("");
        if (n.Children.Count > 0)
            foreach (var c in n.Children) mi.Items.Add(ToWpf(c, session));
        else
        {
            uint id = n.Id;
            mi.Click += (_, _) => _ = session.InvokeAsync(id);
        }
        return mi;
    }

    private void BuildItemMenu(ContextMenu menu, List<FileItem> sel)
    {
        bool single = sel.Count == 1;
        var first = sel[0];
        bool allFiles = sel.All(s => !s.IsDir);
        bool oneFolder = single && first.IsDir;
        bool drive = sel.Any(s => s.IsDrive);

        menu.Items.Add(Item("Ouvrir", "", () => _view.OpenSelection(), "Entrée"));
        if (sel.All(s => s.IsDir)) menu.Items.Add(Item("Ouvrir dans un nouvel onglet", "", () => { foreach (var d in sel) OpenInNewTab(d.FullPath); }));
        if (single && !first.IsDir) menu.Items.Add(Item("Ouvrir avec…", "", () => FileLauncher.OpenWith(first.FullPath)));
        menu.Items.Add(new Separator());
        if (!drive)
        {
            menu.Items.Add(Item("Couper", "", () => CopySelection(true), "Ctrl+X"));
            menu.Items.Add(Item("Copier", "", () => CopySelection(false), "Ctrl+C"));
            if (oneFolder) menu.Items.Add(Item("Coller dans ce dossier", "", () => Paste(first.FullPath), "", ClipboardFiles.HasFiles()));
            menu.Items.Add(Item("Renommer", "", RenameSelection, "F2", single));
            menu.Items.Add(Item("Supprimer", "", () => DeleteSelection(false), "Suppr"));
            menu.Items.Add(new Separator());
        }
        if (!drive)
        {
            var lab = new MenuItem { Header = "Étiquette de couleur", Icon = Glyph("\uE7C1") };
            for (int li = 0; li < LabelStore.Palette.Length; li++)
            {
                int lv = li; var (lname, lcol) = LabelStore.Palette[li];
                var lmi = Item(lname, "", () => SetLabel(lv));
                if (li > 0) lmi.Icon = new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, Fill = new System.Windows.Media.SolidColorBrush(lcol) };
                lab.Items.Add(lmi);
            }
            menu.Items.Add(lab);
            if (sel.Any(s => s.IsDir)) menu.Items.Add(Item("Calculer la taille", "\uE9D9", ComputeSizeOfSelection));
            if (_dual) { menu.Items.Add(Item("Copier vers l'autre volet", "\uE8C8", () => TransferToOtherPane(false), "F5")); menu.Items.Add(Item("Déplacer vers l'autre volet", "\uE8C6", () => TransferToOtherPane(true), "F6")); }
            if (sel.Count > 1) menu.Items.Add(Item("Renommer en masse", "\uE8AC", BulkRenameSelection, "F2"));
            menu.Items.Add(Item("Compresser en ZIP", "\uF012", ZipSelection));
            if (single && !first.IsDir && first.Ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)) menu.Items.Add(Item("Extraire tout", "\uF012", ExtractSelection));
            if (single) menu.Items.Add(Item("Créer un raccourci", "\uE71B", ShortcutToSelection));
            if (oneFolder) menu.Items.Add(Item("Ouvrir dans le Terminal", "\uE756", () => ShellExtras.OpenTerminal(first.FullPath)));
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(Item("Copier le chemin", "", CopyPath, "Ctrl+Maj+C"));
        if (oneFolder && !drive) menu.Items.Add(Item("Ajouter aux favoris", "", () => _side.AddFavorite(first.FullPath)));
        menu.Items.Add(Item("Propriétés", "", ShowProperties, "Alt+Entrée"));
    }

    private void BuildBackgroundMenu(ContextMenu menu)
    {
        var nouveau = new MenuItem { Header = "Nouveau", Icon = Glyph("") };
        nouveau.Items.Add(Item("Dossier", "", NewFolder, "Ctrl+Maj+N"));
        nouveau.Items.Add(Item("Raccourci", "\uE71B", NewShortcut));
        nouveau.Items.Add(Item("Document texte", "", NewFile));
        var more = ShellExtras.NewEntries();
        if (more.Count > 0) nouveau.Items.Add(new Separator());
        foreach (var ne in more) { var e0 = ne; nouveau.Items.Add(Item(e0.Label, "", () => NewFromEntry(e0))); }
        menu.Items.Add(nouveau);
        menu.Items.Add(Item("Coller", "", () => Paste(), "Ctrl+V", ClipboardFiles.HasFiles()));
        menu.Items.Add(new Separator());

        var affichage = new MenuItem { Header = "Affichage", Icon = Glyph("\uE80A") };
        foreach (var (id, label) in new[] { ("details", "Détails"), ("list", "Liste"), ("icons", "Icônes") })
        {
            var mi = Item(label, "", () => SetView(id));
            if (AppSettings.Current.View == id) mi.Icon = Glyph("");
            affichage.Items.Add(mi);
        }
        affichage.Items.Add(new Separator());
        var hid = Item("Fichiers cachés", "", ToggleHidden, "Ctrl+H"); if (AppSettings.Current.ShowHidden) hid.Icon = Glyph("");
        var ext = Item("Extensions de fichiers", "", ToggleExtensions); if (AppSettings.Current.ShowExtensions) ext.Icon = Glyph("");
        affichage.Items.Add(hid); affichage.Items.Add(ext);
        menu.Items.Add(affichage);

        var tri = new MenuItem { Header = "Trier par", Icon = Glyph("") };
        foreach (var c in ColumnModel.All)
        {
            string id = c.Id;
            var mi = Item(c.Title, "", () => { AppSettings.Current.SortColumn = id; AppSettings.Notify(); });
            if (AppSettings.Current.SortColumn == id) mi.Icon = Glyph("");
            tri.Items.Add(mi);
        }
        tri.Items.Add(new Separator());
        var asc = Item("Croissant", "", () => { AppSettings.Current.SortDescending = false; AppSettings.Notify(); }); if (!AppSettings.Current.SortDescending) asc.Icon = Glyph("");
        var desc = Item("Décroissant", "", () => { AppSettings.Current.SortDescending = true; AppSettings.Notify(); }); if (AppSettings.Current.SortDescending) desc.Icon = Glyph("");
        tri.Items.Add(asc); tri.Items.Add(desc);
        menu.Items.Add(tri);

        menu.Items.Add(Item("Actualiser", "", () => _view.Refresh(), "F5"));
        menu.Items.Add(Item("Ouvrir dans le Terminal", "\uE756", () => ShellExtras.OpenTerminal(_view.Path)));
        menu.Items.Add(Item("Exécuter…", "\uE7C1", () => ShowRun(), "Ctrl+Maj+R"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Sélectionner tout", "", () => _view.SelectAll(), "Ctrl+A"));
        menu.Items.Add(Item("Propriétés", "", ShowProperties));
    }
}
