using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// The questions of a copy or a move when a name is taken: small, with the choices. "Compare" shows more: two files with their picture, compared to the
/// byte; two folders with what a merge would add, replace and leave. A file that would be lost for good is always said.
/// </summary>
public static class ConflictDialog
{
    private static Style Res(string name) => (Style)Application.Current.Resources[name];

    /// <summary>A question comes from the thread of the copy. The window may be hidden (closed while a copy goes on): the question is then shown alone.</summary>
    private static Task<ConflictAnswer> Ask(Window owner, Func<Window?, ConflictAnswer> show)
    {
        var tcs = new TaskCompletionSource<ConflictAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.Dispatcher.BeginInvoke(() =>
        {
            try { tcs.TrySetResult(show(owner.IsVisible ? owner : null)); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        });
        return tcs.Task;
    }

    private static TextBlock Head(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 14.5, FontWeight = FontWeights.SemiBold };

    private static StackPanel Buttons(Window w, Action<ConflictChoice> pick, params (string Text, ConflictChoice Choice, bool Accent)[] list)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        foreach (var (text, choice, accent) in list)
        {
            var b = Dialogs.MakeButton(text, Res(accent ? "AccentButton" : "WanderButton"), isCancel: choice == ConflictChoice.Cancel);
            b.Click += (_, _) => { pick(choice); w.Close(); };
            row.Children.Add(b);
        }
        return row;
    }

    // ------------------------------------------------------------------------------------------------ two files

    public static Task<ConflictAnswer> AskFile(Window owner, ConflictInfo c, bool move, bool several = true) => Ask(owner, o => ShowFile(o, c, move, several));

    /// <summary>Small, like the question of Windows. "Compare" opens the rest: both files, their dates and sizes, and whether they are the same.</summary>
    private static ConflictAnswer ShowFile(Window? owner, ConflictInfo c, bool move, bool several)
    {
        var w = Dialogs.Create(owner, Tr("Replace the file?"), Small);
        var stack = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        stack.Children.Add(Head(Tr("“{0}” already exists in the destination folder.", Path.GetFileName(c.Dest))));
        bool keeps = ReplacedFiles.CanKeep(c.Dest);
        if (!keeps) stack.Children.Add(Dialogs.Muted(Tr("Replace: the existing one is lost for good (no Recycle Bin for it here)."), 13));

        var more = new StackPanel { Visibility = Visibility.Collapsed };
        stack.Children.Add(more);
        var all = Following(stack, Tr("Apply to all following conflicts"), several);
        ConflictChoice? picked = null;
        var row = Buttons(w, x => picked = x, (Tr("Skip"), ConflictChoice.Skip, false), (Tr("Keep both"), ConflictChoice.KeepBoth, false),
            (Tr("Replace older only"), ConflictChoice.ReplaceOlder, false), (Tr("Replace"), ConflictChoice.Replace, true));
        var older = (Button)row.Children[2];      // for one file, the two dates already say it
        older.ToolTip = Tr("Replaces the existing file only when the one to copy is more recent. The others are skipped.");
        void Older() => older.Visibility = all.IsChecked == true && more.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        older.Visibility = Visibility.Collapsed;
        all.Click += (_, _) => Older();

        var stop = new OperationJob(OpKind.Copy, Array.Empty<string>());
        stack.Children.Add(WithCompare(w, row, more, () =>
        {
            more.Children.Add(Dialogs.Muted(PathUtil.Plain(Path.GetDirectoryName(c.Dest) ?? "")));
            var cards = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            cards.ColumnDefinitions.Add(new ColumnDefinition()); cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) }); cards.ColumnDefinitions.Add(new ColumnDefinition());
            double apart = (c.SourceDate - c.DestDate).TotalSeconds;
            cards.Children.Add(Card(move ? Tr("File to move") : Tr("File to copy"), c.Source, c.SourceSize, c.SourceDate, apart > 2, c.SourceSize > c.DestSize));
            var there = Card(Tr("Existing file"), c.Dest, c.DestSize, c.DestDate, apart < -2, c.DestSize > c.SourceSize);
            Grid.SetColumn(there, 2); cards.Children.Add(there);
            more.Children.Add(cards);

            bool online = c.SourceSize == c.DestSize && (CloudSync.IsOnlineOnly(c.Source) || CloudSync.IsOnlineOnly(c.Dest));      // not downloaded to be compared
            var same = Dialogs.Muted(online ? Tr("OneDrive: online only") : c.SourceSize == c.DestSize ? Tr("Comparing their content…") : Tr("Their contents are different."), 13);
            same.Margin = new Thickness(0, 12, 0, 0);
            more.Children.Add(same);
            if (keeps) more.Children.Add(Dialogs.Muted(Tr("Replace: the existing one goes to the Recycle Bin."), 13));
            if (c.SourceSize == c.DestSize && !online) Compare();
            async void Compare()
            {
                bool? equal = null;
                try { equal = await Task.Run(() => FileOperations.SameContent(stop, c.Source, c.Dest)); } catch { }
                same.Text = equal == true ? Tr("The two files are identical: skipping loses nothing.") : equal == false ? Tr("Their contents are different.") : "";
                if (equal == true) same.SetResourceReference(TextBlock.ForegroundProperty, "TTextBrush");
            }
        }, Older));
        w.Content = stack;
        w.ShowDialog();
        stop.Cancel();
        return new ConflictAnswer(picked ?? ConflictChoice.Cancel, all.IsChecked == true && picked is not (null or ConflictChoice.Cancel));
    }

    private const double Small = 480, Wide = 720;

    /// <summary>"The same for the others", shown only when there can be others.</summary>
    private static CheckBox Following(StackPanel stack, string text, bool several)
    {
        var all = new CheckBox { Content = text, Margin = new Thickness(0, 14, 0, 0), Visibility = several ? Visibility.Visible : Visibility.Collapsed };
        all.SetResourceReference(Control.ForegroundProperty, "TTextBrush");
        stack.Children.Add(all);
        return all;
    }

    /// <summary>The row of buttons, with "Compare" on its left: it fills and opens <paramref name="more"/>, and the window widens around its middle.</summary>
    private static Grid WithCompare(Window w, StackPanel buttons, StackPanel more, Action fill, Action? opened = null)
    {
        var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(Tr("Compare"))) { TextDecorations = null };
        link.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TTextBrush");
        var text = new TextBlock(link) { FontSize = 13, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
        link.MouseEnter += (_, _) => link.TextDecorations = TextDecorations.Underline;
        link.MouseLeave += (_, _) => link.TextDecorations = null;
        link.Click += (_, _) =>
        {
            text.Visibility = Visibility.Collapsed;
            fill();
            more.Visibility = Visibility.Visible;
            w.SizeToContent = SizeToContent.Manual;        // a window that follows its content keeps its width otherwise
            w.Left -= (Wide - w.ActualWidth) / 2;
            w.Width = Wide;
            w.SizeToContent = SizeToContent.Height;
            more.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            opened?.Invoke();
        };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 20 }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(buttons, 1);
        g.Children.Add(text); g.Children.Add(buttons);
        g.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        w.Width = Math.Clamp(g.DesiredSize.Width + 100, Small, Wide);      // long words of some languages
        return g;
    }

    private static Border Card(string caption, string path, long size, DateTime date, bool newer, bool larger)
    {
        var sp = new StackPanel();
        var picture = new Image { Height = 120, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(0, 0, 0, 10) };
        IconCache.Picture(path, 256, img => picture.Source = img);
        sp.Children.Add(picture);
        sp.Children.Add(new TextBlock { Text = caption, FontWeight = FontWeights.SemiBold, FontSize = 13 });
        void Line(string text, string more)
        {
            var t = Dialogs.Muted(text + (more.Length > 0 ? "  ·  " + more : ""), 12.5);
            if (more.Length > 0) { t.SetResourceReference(TextBlock.ForegroundProperty, "TTextBrush"); t.FontWeight = FontWeights.SemiBold; }
            sp.Children.Add(t);
        }
        Line(Format.Date(date), newer ? Tr("newer") : "");
        Line(Format.Size(size), larger ? Tr("larger") : "");
        var b = new Border { Style = Res("Card"), Padding = new Thickness(12, 12, 12, 10), Child = sp, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = Tr("Click to open: {0}", PathUtil.Plain(path)) };
        b.MouseLeftButtonUp += (_, _) => { if (FileLauncher.Open(PathUtil.Plain(path)) is { } err) Toast.Show(err, true); };
        return b;
    }

    // ------------------------------------------------------------------------------------------------ two folders, or a file and a folder

    public static Task<ConflictAnswer> AskFolder(Window owner, ConflictInfo c, bool several = true) => Ask(owner, o => c.IsDir && c.DestIsDir && !FolderLink.Is(c.Source) ? ShowMerge(o, c, several) : ShowOther(o, c));

    private static ConflictAnswer ShowMerge(Window? owner, ConflictInfo c, bool several)
    {
        var w = Dialogs.Create(owner, Tr("Folder already exists"), Small);
        var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        stack.Children.Add(Head(Tr("A folder “{0}” already exists in the destination folder.", Path.GetFileName(c.Dest))));
        var more = new StackPanel { Visibility = Visibility.Collapsed };
        more.Children.Add(Dialogs.Muted(PathUtil.Plain(Path.GetDirectoryName(c.Dest) ?? "")));
        stack.Children.Add(more);

        var card = new Border { Style = Res("Card"), Padding = new Thickness(14, 11, 14, 11), Margin = new Thickness(0, 14, 0, 0), Background = Brushes.Transparent };
        var lines = new StackPanel(); card.Child = lines;
        lines.Children.Add(new TextBlock { Text = Tr("Merging them would:"), FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(0, 0, 0, 4) });
        TextBlock Line() { var t = Dialogs.Muted("", 13); t.Margin = new Thickness(0, 2, 0, 0); lines.Children.Add(t); return t; }
        TextBlock added = Line(), same = Line(), different = Line(), stay = Line();
        more.Children.Add(card);
        var list = new ListBox { Style = Res("WanderList"), MaxHeight = 150, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        more.Children.Add(list);

        // one choice for all the files both folders have, made here rather than file by file
        var choice = new StackPanel { Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        choice.Children.Add(new TextBlock { Text = Tr("For the files that are in both:"), FontSize = 13, Margin = new Thickness(0, 0, 0, 6) });
        var seg = new StackPanel { Orientation = Orientation.Horizontal };
        ConflictChoice? forFiles = null;
        foreach (var (text, value) in new (string, ConflictChoice?)[] { (Tr("Ask me"), null), (Tr("Replace older only"), ConflictChoice.ReplaceOlder), (Tr("Skip"), ConflictChoice.Skip), (Tr("Keep both"), ConflictChoice.KeepBoth), (Tr("Replace"), ConflictChoice.Replace) })
        {
            var r = new RadioButton { Style = Res("TextSegment"), Content = text, IsChecked = value == null, GroupName = "merge" };
            r.Checked += (_, _) => forFiles = value;
            seg.Children.Add(r);
        }
        choice.Children.Add(new Border { Style = Res("SegTrack"), Child = seg, HorizontalAlignment = HorizontalAlignment.Left });
        more.Children.Add(choice);

        void Say(FolderCompare r)
        {
            string wait = r.Complete ? "" : "…";
            added.Text = "•  " + Tr("add {0}", Format.Count(r.New, "file", "files")) + (r.New > 0 ? " (" + Format.Size(r.NewBytes) + ")" : "") + wait;
            same.Text = "•  " + Tr("find {0} already there, same size and date", Format.Count(r.Same, "file", "files")) + wait;
            different.Text = "•  " + Tr("find {0} different under the same name", Format.Count(r.Different, "file", "files")) + wait;
            if (r.Different > 0) { different.SetResourceReference(TextBlock.ForegroundProperty, "TTextBrush"); different.FontWeight = FontWeights.SemiBold; }
            stay.Text = "•  " + Tr("leave alone {0} that only the existing folder has", Format.Count(r.OnlyThere, "file", "files")) + wait;
            choice.Visibility = r.Same + r.Different > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        var cts = new CancellationTokenSource();
        Say(new FolderCompare());
        async void Preview()
        {
            try
            {
                var r = await Task.Run(() => FolderCompare.Run(c.Source, c.Dest, cts.Token, x =>
                {
                    var now = new FolderCompare { New = x.New, NewBytes = x.NewBytes, Same = x.Same, Different = x.Different, OnlyThere = x.OnlyThere };
                    w.Dispatcher.BeginInvoke(() => { if (!cts.IsCancellationRequested) Say(now); });
                }));
                if (cts.IsCancellationRequested) return;
                Say(r);
                foreach (var p in r.Pairs)
                {
                    var t = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12.5, Margin = new Thickness(8, 2, 8, 2), ToolTip = p.Name,
                        Text = p.Name + "   —   " + (p.Newer > 0 ? Tr("the one to copy is newer") : p.Newer < 0 ? Tr("the existing one is newer") : Tr("same date, {0} and {1}", Format.Size(p.SourceSize), Format.Size(p.DestSize))) };
                    list.Items.Add(t);
                }
                list.Visibility = r.Pairs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException) { }      // the copy itself will say what cannot be read
        }

        var all = Following(stack, Tr("Do the same for the following folders"), several);
        ConflictChoice? picked = null;
        var row = Buttons(w, x => picked = x, (Tr("Skip"), ConflictChoice.Skip, false), (Tr("Keep both"), ConflictChoice.KeepBoth, false), (Tr("Merge"), ConflictChoice.Replace, true));
        stack.Children.Add(WithCompare(w, row, more, Preview));
        w.Content = stack;
        w.ShowDialog();
        cts.Cancel();
        return new ConflictAnswer(picked ?? ConflictChoice.Cancel, all.IsChecked == true, picked == ConflictChoice.Replace ? forFiles : null);
    }

    private static ConflictAnswer ShowOther(Window? owner, ConflictInfo c)
    {
        string name = Path.GetFileName(c.Dest);
        var w = Dialogs.Create(owner, Tr("This name is taken"), 520);
        var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        stack.Children.Add(Head(c.DestIsDir ? Tr("The destination already has a folder named “{0}”.", name) : Tr("The destination already has a file named “{0}”.", name)));
        string free = PathUtil.UniqueName(Path.GetDirectoryName(c.Dest)!, name, c.IsDir);
        var t = Dialogs.Muted(Tr("A file and a folder cannot have the same name.") + "\n" + Tr("Keep both: yours is named “{0}”.", free));
        if (c.IsDir && c.DestIsDir) t.Text = Tr("Keep both: yours is named “{0}”.", free);      // a link to a folder
        t.Margin = new Thickness(0, 10, 0, 0);
        stack.Children.Add(t);
        var all = new CheckBox { Content = Tr("Apply to all following conflicts"), Margin = new Thickness(0, 14, 0, 0) };
        all.SetResourceReference(Control.ForegroundProperty, "TTextBrush");
        stack.Children.Add(all);
        ConflictChoice? picked = null;
        stack.Children.Add(Buttons(w, x => picked = x, (Tr("Cancel"), ConflictChoice.Cancel, false), (Tr("Skip"), ConflictChoice.Skip, false), (Tr("Keep both"), ConflictChoice.KeepBoth, true)));
        w.Content = stack;
        w.ShowDialog();
        return new ConflictAnswer(picked ?? ConflictChoice.Cancel, all.IsChecked == true);
    }

    // ------------------------------------------------------------------------------------------------ out of the Recycle Bin

    /// <summary>Items to restore whose place is taken. Null: cancel everything.</summary>
    public static ConflictChoice? AskRestore(Window owner, IReadOnlyList<string> taken)
    {
        var w = Dialogs.Create(owner, Tr("This name is taken"), 540);
        var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        stack.Children.Add(Head(taken.Count == 1 ? Tr("“{0}” already exists where it was deleted from.", Path.GetFileName(taken[0])) : Tr("{0} of these items already exist where they were deleted from.", taken.Count)));
        var what = Dialogs.Muted((taken.Count == 1 ? "" : string.Join("\n", taken.Take(6).Select(p => "• " + Path.GetFileName(p))) + (taken.Count > 6 ? "\n" + Tr("… and {0} more", taken.Count - 6) : "") + "\n\n")
            + Tr("Replace: the existing one goes to the Recycle Bin.") + "\n" + Tr("Keep both: the restored one is named “{0}”.", Path.GetFileName(RecycleBinStore.FreeName(taken[0]))));
        what.Margin = new Thickness(0, 10, 0, 0);
        stack.Children.Add(what);
        ConflictChoice? picked = null;
        stack.Children.Add(Buttons(w, x => picked = x, (Tr("Cancel"), ConflictChoice.Cancel, false), (Tr("Skip"), ConflictChoice.Skip, false), (Tr("Keep both"), ConflictChoice.KeepBoth, true), (Tr("Replace"), ConflictChoice.Replace, false)));
        w.Content = stack;
        w.ShowDialog();
        return picked is null or ConflictChoice.Cancel ? null : picked;
    }
}
