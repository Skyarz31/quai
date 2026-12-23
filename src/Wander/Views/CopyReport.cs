using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>What a finished copy or move did, when it was not simply "everything": what was replaced, skipped or given another name.</summary>
public static class CopyReport
{
    /// <summary>One line for the operations panel; empty when there is nothing to add to "finished".</summary>
    public static string Summary(OperationJob j)
    {
        if (j.Kind is not (OpKind.Copy or OpKind.Move)) return "";
        var parts = new List<string>();
        int skipped = j.Noted(NoteKind.Skipped) + j.Noted(NoteKind.Link), done = j.DoneItems - skipped;
        if (done > 1) parts.Add(Tr("{0} items", done.ToString("N0")));
        if (j.TotalBytes > 0 && done > 1 && skipped == 0) parts.Add(Format.Size(j.TotalBytes));      // the size counts the skipped ones
        if (j.Noted(NoteKind.Replaced) is > 0 and var r) parts.Add(Tr("{0} replaced", r));
        if (j.Noted(NoteKind.KeptBoth) is > 0 and var k) parts.Add(Tr("{0} renamed", k));
        if (skipped > 0) parts.Add(Tr("{0} skipped", skipped));
        return string.Join(" · ", parts);
    }

    public static void Show(Window? owner, OperationJob j)
    {
        var w = Dialogs.Create(owner, Tr("{0} finished", j.Title), 620);
        var root = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        root.Children.Add(new TextBlock { Text = Summary(j) is { Length: > 0 } s ? s : Tr("{0} finished", j.Title), FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        root.Children.Add(Dialogs.Muted(Tr("Into: {0}", PathUtil.Plain(j.DestDir))));
        var notes = j.Notes.ToList();
        var list = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        int bin = j.Replaced?.Count ?? 0;
        foreach (var kind in new[] { NoteKind.Replaced, NoteKind.KeptBoth, NoteKind.Skipped, NoteKind.Link })
        {
            var some = notes.Where(n => n.Kind == kind).ToList();
            if (some.Count == 0) continue;
            int count = j.Noted(kind);
            string title = kind switch
            {
                NoteKind.Replaced => Tr("Replaced") + (bin == count ? " — " + Tr("the old ones are in the Recycle Bin (Ctrl+Z brings them back)") : bin > 0 ? " — " + Tr("{0} of the old ones are in the Recycle Bin", bin) : ""),
                NoteKind.KeptBoth => Tr("Renamed, to keep both"),
                NoteKind.Skipped => Tr("Skipped: they are still where they were"),
                _ => Tr("Links to a folder already copied, not followed"),
            };
            list.Children.Add(new TextBlock { Text = title + $" ({count:N0})", FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(0, 12, 0, 3), TextWrapping = TextWrapping.Wrap });
            foreach (var n in some.Take(200))
            {
                string at = Path.GetRelativePath(PathUtil.Plain(j.DestDir), n.Dest);
                var t = Dialogs.Muted(kind == NoteKind.KeptBoth ? Path.GetFileName(n.Source) + "   →   " + at : at, 12.5);
                t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; t.ToolTip = n.Source + "\n→ " + n.Dest;
                list.Children.Add(t);
            }
            if (count > 200) list.Children.Add(Dialogs.Muted(Tr("… and {0} more", count - 200), 12.5));
        }
        root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var ok = Dialogs.MakeButton("OK", (Style)Application.Current.Resources["AccentButton"], true, true);
        ok.HorizontalAlignment = HorizontalAlignment.Right; ok.Margin = new Thickness(0, 18, 0, 0);
        ok.Click += (_, _) => w.Close();
        root.Children.Add(ok);
        w.Content = root;
        w.ShowDialog();
    }
}
