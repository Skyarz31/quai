using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Wander.Core;

namespace Wander.Views;

/// <summary>
/// The folders worth having at hand outside Wander's main window: those open in it, those a program opened or saved a file in lately, and the favorites.
/// Used by the Open and Save window and by the icon near the clock.
/// </summary>
internal static class QuickFolders
{
    private const int Kept = 12;

    /// <summary>A file was opened or saved in this folder: it goes to the top of the list.</summary>
    public static void Remember(string folder)
    {
        AddFirst(AppSettings.Current.DialogFolders, folder);
        AppSettings.Notify(raise: false);
    }

    /// <summary>A folder was opened in Wander.</summary>
    public static void Visited(string folder)
    {
        if (AppSettings.Current.VisitedFolders is [var last, ..] && string.Equals(last, Clean(folder), StringComparison.OrdinalIgnoreCase)) return;
        AddFirst(AppSettings.Current.VisitedFolders, folder);
        AppSettings.Notify(raise: false);
        TaskbarMenu.Update();
    }

    /// <summary>For the icon near the clock: the favorites, then the folders last opened.</summary>
    public static List<(string Title, List<string> Folders)> Outside()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<string> Some(IEnumerable<string> l, int max) => l.Where(f => f.Length > 0 && !FolderReader.IsVirtual(f)).Select(Clean).Where(f => Reach.MayExist(f) && seen.Add(f)).Take(max).ToList();
        return new List<(string, List<string>)> { (Tr("Favorites"), Some(AppSettings.Current.Favorites, 10)), (Tr("Recent folders"), Some(AppSettings.Current.VisitedFolders, 6)) }.Where(g => g.Item2.Count > 0).ToList();
    }

    internal static void AddFirst(List<string> list, string folder)
    {
        folder = Clean(folder);
        if (folder.Length == 0 || FolderReader.IsVirtual(folder)) return;
        list.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, folder);
        if (list.Count > Kept) list.RemoveRange(Kept, list.Count - Kept);
    }

    /// <summary>"C:\x\" and "C:\x" are the same folder; a drive keeps its backslash.</summary>
    private static string Clean(string p) => p.Length > 3 ? p.TrimEnd('\\') : p;

    /// <summary>The groups to show, each folder once, without those that are gone. A network folder is never waited for.</summary>
    public static List<(string Title, List<string> Folders)> Groups(IEnumerable<string> open, bool favorites)
    {
        var groups = new List<(string, List<string>)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string title, IEnumerable<string> folders, int max)
        {
            var l = folders.Where(f => f.Length > 0 && !FolderReader.IsVirtual(f)).Select(Clean).Where(f => Reach.MayExist(f) && seen.Add(f)).Take(max).ToList();
            if (l.Count > 0) groups.Add((title, l));
        }
        if (favorites) Add(Tr("Favorites"), AppSettings.Current.Favorites, 12);
        Add(Tr("Open in Wander"), open, 8);
        Add(Tr("Recently used in Open and Save windows"), AppSettings.Current.DialogFolders, 8);
        return groups;
    }

    /// <param name="current">The folder already shown: ticked.</param>
    public static void Fill(ItemsControl menu, List<(string Title, List<string> Folders)> groups, Action<string> go, string? current = null)
    {
        foreach (var (title, folders) in groups)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = title, IsEnabled = false });
            foreach (var f in folders)
            {
                string path = f;
                var mi = new MenuItem
                {
                    Header = PathUtil.DisplayTitle(f).Replace("_", "__"), InputGestureText = Shorten(Path.GetDirectoryName(f) ?? ""), ToolTip = f,
                    IsChecked = string.Equals(f, current, StringComparison.OrdinalIgnoreCase),
                };
                mi.Click += (_, _) => go(path);
                menu.Items.Add(mi);
            }
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = Tr("No recent folder yet"), IsEnabled = false });
    }

    /// <summary>The end of a path says more than its beginning.</summary>
    internal static string Shorten(string p) => p.Length <= 44 ? p : "…" + p[^43..];
}
