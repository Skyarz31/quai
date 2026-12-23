using System;
using System.Collections.Generic;
using System.Linq;
using Wander.Core;

namespace Wander.Views;

/// <summary>
/// The lists of the last folders that took a while to read (very large, or on another computer). Coming back to one shows its list at once, while
/// the folder is read again: what has changed appears a moment later.
/// </summary>
internal static class SeenFolders
{
    /// <summary>Below this time the list is there before the eye sees it: keeping it would bring nothing.</summary>
    internal const double WorthMs = 60;
    internal const int MaxFolders = 8, MaxItems = 60_000;
    private static readonly LinkedList<(string Key, FileItem[] Items)> Kept = new();

    /// <summary>The same folder in another order, or with the hidden files, is another list.</summary>
    internal static string Key(string path, string column, bool descending) => string.Join('|', path.ToLowerInvariant(), column, descending, AppSettings.Current.ShowHidden, AppSettings.Current.GroupBy);

    public static void Keep(string key, IReadOnlyList<FileItem> items, double ms)
    {
        Forget(key);
        if (ms < WorthMs || items.Count > MaxItems) return;
        Kept.AddFirst((key, items.ToArray()));
        while (Kept.Count > MaxFolders || Kept.Sum(k => k.Items.Length) > MaxItems) Kept.RemoveLast();
    }

    public static FileItem[]? Get(string key) => Kept.FirstOrDefault(k => k.Key == key).Items;

    public static void Forget(string key)
    {
        for (var n = Kept.First; n != null; n = n.Next) if (n.Value.Key == key) { Kept.Remove(n); return; }
    }
}
