using System;
using System.Collections.Generic;
using System.Linq;

namespace Wander.Core;

/// <summary>
/// A settings file can be valid JSON and still be impossible to use: "Tabs": null, a view that does not exist, a window of minus one pixel (another
/// program, a hand edit, a version to come). Wander then did not start at all, or stayed running without a window. Each such value goes back to its default.
/// </summary>
internal static class SettingsRepair
{
    public static void Fix(AppSettings s)
    {
        var d = new AppSettings();
        s.Language ??= d.Language; s.Theme ??= d.Theme; s.Palette ??= ""; s.Density ??= d.Density; s.GroupBy ??= d.GroupBy;
        s.SortColumn ??= d.SortColumn; s.LastPattern ??= d.LastPattern; s.RightPath ??= "";
        s.KnownLatest ??= ""; s.AnnouncedUpdate ??= ""; s.CompanionReminder ??= ""; s.LastRunVersion ??= "";
        if (s.View is not ("details" or "list" or "icons")) s.View = d.View;

        s.Tabs = Texts(s.Tabs); s.Favorites = Texts(s.Favorites); s.RunHistory = Texts(s.RunHistory);
        s.SidebarHidden = Texts(s.SidebarHidden); s.SidebarOrder = Texts(s.SidebarOrder); s.SidebarSectionOrder = Texts(s.SidebarSectionOrder);
        s.Columns = (s.Columns ?? new()).Where(c => c != null && !string.IsNullOrEmpty(c.Id)).ToList();
        foreach (var c in s.Columns) if (!double.IsFinite(c.Width) || c.Width > 5000) c.Width = 0;       // 0: the usual width
        s.Workspaces = (s.Workspaces ?? new()).Where(w => w != null).ToList();
        foreach (var w in s.Workspaces) { w.Name ??= ""; w.Right ??= ""; w.Tabs = Texts(w.Tabs); }
        // the reader makes a dictionary that tells capitals apart: the sort of C:\Photos was lost when the folder was opened as c:\photos
        if (s.FolderSorts == null || !ReferenceEquals(s.FolderSorts.Comparer, StringComparer.OrdinalIgnoreCase))
        {
            var sorts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, sort) in s.FolderSorts ?? new()) if (!string.IsNullOrEmpty(sort)) sorts[path] = sort;
            s.FolderSorts = sorts;
        }

        s.UiScale = Math.Clamp(s.UiScale, 50, 300);
        s.IconSize = Math.Clamp(s.IconSize, 16, 1024);
        if (s.ActiveTab < 0) s.ActiveTab = 0;
        if (!double.IsFinite(s.Width) || s.Width < 100) s.Width = d.Width;
        if (!double.IsFinite(s.Height) || s.Height < 100) s.Height = d.Height;
        if (!double.IsFinite(s.Left) || !double.IsFinite(s.Top)) s.Left = s.Top = double.NaN;
    }

    /// <summary>The same list when it is sound: the views hold on to it.</summary>
    private static List<string> Texts(List<string>? list)
    {
        if (list == null) return new();
        list.RemoveAll(string.IsNullOrEmpty);
        return list;
    }
}
