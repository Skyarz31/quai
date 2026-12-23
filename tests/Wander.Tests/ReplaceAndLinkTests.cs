using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Wander.Core;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

/// <summary>What a copy or a move replaces, links to folders, and names taken by something else.</summary>
public class ReplaceAndLinkTests
{
    private static string Tree(TempDir t, string sub = "") => string.Join(" ", Directory.EnumerateFileSystemEntries(t.Combine(sub), "*", SearchOption.AllDirectories)
        .Select(p => p.Substring(t.Combine(sub).TrimEnd('\\').Length + 1).Replace('\\', '/') + (File.Exists(p) ? "=" + File.ReadAllText(p) : "/")).OrderBy(x => x, StringComparer.Ordinal));

    private static OperationJob Run(OpKind kind, IEnumerable<string> sources, string dest, Func<ConflictInfo, ConflictAnswer>? files = null, Func<ConflictInfo, ConflictAnswer>? folders = null)
    {
        var job = new OperationJob(kind, sources, dest) { Replaced = new ReplacedFiles() };
        if (files != null) job.ResolveConflict = c => Task.FromResult(files(c));
        if (folders != null) job.ResolveFolder = c => Task.FromResult(folders(c));
        FileOperations.Run(job);
        return job;
    }

    private static ConflictAnswer Say(ConflictChoice c, bool all = false, ConflictChoice? files = null) => new(c, all, files);

    [Theory]
    [InlineData(OpKind.Copy)]
    [InlineData(OpKind.Move)]
    public void A_replaced_file_goes_to_the_bin_and_comes_back_with_undo(OpKind kind)
    {
        using var t = new TempDir();
        t.Write("s/a.txt", "new"); string old = t.Write("d/a.txt", "old"); File.SetAttributes(old, FileAttributes.ReadOnly | FileAttributes.Hidden);
        string before = Tree(t);
        if (!ReplacedFiles.CanKeep(old)) return;      // a bin that is off, or a disk almost full
        var job = Run(kind, new[] { t.Combine("s", "a.txt") }, t.Combine("d"), _ => Say(ConflictChoice.Replace));
        Assert.Equal(JobState.Done, job.State);
        Assert.Equal(1, job.Noted(NoteKind.Replaced));
        Assert.Equal("new", File.ReadAllText(old));
        UndoAction undo = kind == OpKind.Copy ? new CreateUndo("", job.CopiedTo, job.CopiedFrom, false, job.Replaced) : new MoveUndo(job.Moved, job.MadeFolders, job.Replaced);
        string after = Tree(t);
        for (int i = 0; i < 2; i++)
        {
            Assert.Null(undo.Undo());
            Assert.Equal(before, Tree(t));
            Assert.Equal(FileAttributes.ReadOnly | FileAttributes.Hidden, File.GetAttributes(old) & (FileAttributes.ReadOnly | FileAttributes.Hidden));
            Assert.Null(undo.Redo());
            Assert.Equal(after, Tree(t));
        }
        Assert.Null(undo.Undo());
        FileOperations.RecycleNow(Array.Empty<string>());
        foreach (var b in RecycleBinStore.List().Where(b => b.Bin!.Original.StartsWith(t.Path))) { File.Delete(b.Bin!.DataPath); File.Delete(b.Bin.InfoPath); }      // our own leftovers
    }

    [Fact]
    public void A_file_that_cannot_be_replaced_stays_and_leaves_nothing_in_the_bin()
    {
        using var t = new TempDir();
        t.Write("s/a.txt", "new"); string old = t.Write("d/a.txt", "old");
        using (new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var job = Run(OpKind.Copy, new[] { t.Combine("s", "a.txt") }, t.Combine("d"), _ => Say(ConflictChoice.Replace));
            Assert.Equal(JobState.Failed, job.State);
            Assert.Equal(0, job.Replaced!.Count);
        }
        Assert.Equal("d/ d/a.txt=old s/ s/a.txt=new", Tree(t));
        Assert.DoesNotContain(RecycleBinStore.List(), b => b.Bin!.Original.StartsWith(t.Path));
    }

    [Fact]
    public void Replace_older_only_never_puts_an_old_file_over_a_newer_one()
    {
        using var t = new TempDir();
        void F(string n, string text, int day) => File.SetLastWriteTimeUtc(t.Write(n, text), new DateTime(2026, 1, day));
        F("s/old.txt", "s", 1); F("d/old.txt", "d", 5); F("s/new.txt", "s", 9); F("d/new.txt", "d", 5); F("s/same.txt", "s", 5); F("d/same.txt", "d", 5);
        var job = Run(OpKind.Copy, Directory.GetFiles(t.Combine("s")), t.Combine("d"), _ => Say(ConflictChoice.ReplaceOlder, true));
        Assert.Equal("new.txt=s old.txt=d same.txt=d", Tree(t, "d"));
        Assert.Equal((1, 2), (job.Noted(NoteKind.Replaced), job.Noted(NoteKind.Skipped)));
        job.Replaced!.PutAway();
        foreach (var b in RecycleBinStore.List().Where(b => b.Bin!.Original.StartsWith(t.Path))) { File.Delete(b.Bin!.DataPath); File.Delete(b.Bin.InfoPath); }
    }

    [Theory]
    [InlineData(OpKind.Copy, false)]
    [InlineData(OpKind.Move, false)]
    [InlineData(OpKind.Copy, true)]
    [InlineData(OpKind.Move, true)]
    public void A_folder_of_the_same_name_is_asked_about_once(OpKind kind, bool net)
    {
        foreach (var choice in new[] { ConflictChoice.Replace, ConflictChoice.Skip, ConflictChoice.KeepBoth, ConflictChoice.Cancel })
        {
            using var t = new TempDir();
            t.Write("s/m/1", "s1"); t.Write("s/m/sub/2", "s2"); t.Write("d/m/1", "d1"); t.Write("d/m/sub/3", "d3");
            int files = 0, folders = 0;
            var job = Run(kind, new[] { t.Combine("s", "m") }, net ? NoLossTests.Net(t.Combine("d")) : t.Combine("d"), _ => { files++; return Say(ConflictChoice.Skip); },
                c => { folders++; Assert.True(c.IsDir && c.DestIsDir); return Say(choice, false, choice == ConflictChoice.Replace ? ConflictChoice.KeepBoth : null); });
            Assert.Equal((0, 1), (files, folders));
            Assert.Empty(job.Errors);
            Assert.Equal(choice switch
            {
                ConflictChoice.Replace => "m/ m/1 (2)=s1 m/1=d1 m/sub/ m/sub/2=s2 m/sub/3=d3",
                ConflictChoice.KeepBoth => "m (2)/ m (2)/1=s1 m (2)/sub/ m (2)/sub/2=s2 m/ m/1=d1 m/sub/ m/sub/3=d3",
                _ => "m/ m/1=d1 m/sub/ m/sub/3=d3",
            }, Tree(t, "d"));
            if (kind == OpKind.Copy || choice is ConflictChoice.Skip or ConflictChoice.Cancel) Assert.Equal("m/ m/1=s1 m/sub/ m/sub/2=s2", Tree(t, "s"));
            else Assert.Equal("", Tree(t, "s"));
        }
    }

    [Fact]
    public void A_file_and_a_folder_of_the_same_name_can_both_be_kept()
    {
        using var t = new TempDir();
        t.Write("s/x", "file"); t.Write("s/y/in", "in"); t.Write("d/x/in", "old in"); t.Write("d/y", "old file");
        var job = Run(OpKind.Move, Directory.GetFileSystemEntries(t.Combine("s")), t.Combine("d"), null, c => { Assert.NotEqual(c.IsDir, c.DestIsDir); return Say(ConflictChoice.KeepBoth); });
        Assert.Empty(job.Errors);
        Assert.Equal("x (2)=file x/ x/in=old in y (2)/ y (2)/in=in y=old file", Tree(t, "d"));
    }

    [Fact]
    public void A_retry_goes_on_in_the_folder_that_was_given_another_name()
    {
        using var t = new TempDir();
        t.Write("s/m/1", "1"); string locked = t.Write("s/m/2", "2"); t.Write("d/m/1", "old");
        OperationJob job;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None)) job = Run(OpKind.Copy, new[] { t.Combine("s", "m") }, t.Combine("d"), null, _ => Say(ConflictChoice.KeepBoth));
        var again = job.Retry(); again.ResolveFolder = _ => throw new Exception("asked again");
        FileOperations.Run(again);
        Assert.Equal(JobState.Done, again.State);
        Assert.Equal("m (2)/ m (2)/1=1 m (2)/2=2 m/ m/1=old", Tree(t, "d"));
    }

    [Fact]
    public void A_link_to_a_folder_stays_a_link_on_the_drive_and_becomes_its_content_elsewhere()
    {
        using var t = new TempDir();
        t.Write("target/a", "A"); t.Write("s/f", "F"); Directory.CreateDirectory(t.Combine("d")); Directory.CreateDirectory(t.Combine("e")); Directory.CreateDirectory(t.Combine("g"));
        ShellExtras.CreateJunction(t.Combine("s", "j"), t.Combine("target"));
        ShellExtras.CreateJunction(t.Combine("s", "loop"), t.Combine("s"));

        var job = Run(OpKind.Copy, new[] { t.Combine("s") }, t.Combine("d"));
        Assert.Equal(JobState.Done, job.State);
        Assert.Equal(t.Combine("target"), new DirectoryInfo(t.Combine("d", "s", "j")).LinkTarget);

        job = Run(OpKind.Copy, new[] { t.Combine("s") }, NoLossTests.Net(t.Combine("e")));      // another drive: a backup must hold the files
        Assert.Equal(JobState.Done, job.State);
        Assert.Null(new DirectoryInfo(t.Combine("e", "s", "j")).LinkTarget);
        Assert.Equal("s/ s/f=F s/j/ s/j/a=A", Tree(t, "e"));
        Assert.Equal(1, job.Noted(NoteKind.Link));

        // a move never empties the folder a link leads to, and says so when the link itself could not follow
        job = Run(OpKind.Move, new[] { t.Combine("s") }, NoLossTests.Net(t.Combine("g")));
        Assert.Equal("a=A", Tree(t, "target"));
        foreach (var l in new[] { "j", "loop" })
            Assert.True(new DirectoryInfo(t.Combine("g", "s", l)).LinkTarget != null ^ job.Problems.Any(p => p.Path.EndsWith("\\" + l) && Directory.Exists(t.Combine("s", l))));
    }

    [Fact]
    public void Folders_keep_their_date_and_undo_brings_the_empty_ones_back()
    {
        using var t = new TempDir();
        t.Write("s/a/1", "1"); Directory.CreateDirectory(t.Combine("s", "empty")); Directory.CreateDirectory(t.Combine("d"));
        var day = new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        Directory.SetLastWriteTimeUtc(t.Combine("s", "a"), day); File.SetAttributes(t.Combine("s", "a"), FileAttributes.Hidden);
        var job = Run(OpKind.Move, new[] { t.Combine("s") }, NoLossTests.Net(t.Combine("d")));
        Assert.Equal(day, Directory.GetLastWriteTimeUtc(t.Combine("d", "s", "a")));
        Assert.False(Directory.Exists(t.Combine("s")));
        var undo = new MoveUndo(job.Moved, job.MadeFolders, job.Replaced);
        Assert.Null(undo.Undo());
        Assert.Equal("d/ s/ s/a/ s/a/1=1 s/empty/", Tree(t));
        Assert.True(File.GetAttributes(t.Combine("s", "a")).HasFlag(FileAttributes.Hidden));
        Assert.Null(undo.Redo());
        Assert.Equal("d/ d/s/ d/s/a/ d/s/a/1=1 d/s/empty/", Tree(t));
    }
}
