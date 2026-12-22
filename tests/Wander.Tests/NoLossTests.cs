using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Wander.Core;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

/// <summary>Cases found by the audit of 1.2.2 where a file could be lost, or an operation reported as done when it was not.</summary>
public class NoLossTests
{
    /// <summary>The same folder through the network of this PC: for Wander, another drive.</summary>
    internal static string Net(string p) => @"\\localhost\" + p[0] + "$" + p[2..];

    internal static OperationJob Run(OpKind kind, IEnumerable<string> sources, string dest, ConflictChoice choice)
    {
        var job = new OperationJob(kind, sources, dest) { ResolveConflict = _ => Task.FromResult(new ConflictAnswer(choice, true)) };
        FileOperations.Run(job);
        return job;
    }

    [Theory]
    [InlineData(OpKind.Move)]
    [InlineData(OpKind.Copy)]
    public void Keep_both_never_gives_the_same_name_to_two_files(OpKind kind)
    {
        for (int round = 0; round < 12; round++)
        {
            using var t = new TempDir();
            for (int i = 0; i < 20; i++) { t.Write($"s/p{i}.jpg", $"A{i}"); t.Write($"s/p{i} (2).jpg", $"B{i}"); t.Write($"d/p{i}.jpg", $"OLD{i}"); }
            var job = Run(kind, Directory.GetFiles(t.Combine("s")).OrderBy(x => x), Net(t.Combine("d")), ConflictChoice.KeepBoth);
            Assert.Empty(job.Errors);
            var have = Directory.GetFiles(t.Combine("d")).Select(File.ReadAllText).ToHashSet();
            for (int i = 0; i < 20; i++) Assert.True(have.Contains($"A{i}") && have.Contains($"B{i}") && have.Contains($"OLD{i}"), $"lost: {i}, round {round}");
        }
    }

    [Fact]
    public void Files_of_the_same_name_from_two_folders_are_all_kept()
    {
        for (int round = 0; round < 10; round++)
        {
            using var t = new TempDir();
            var sources = new List<string>();
            for (int i = 0; i < 20; i++) { sources.Add(t.Write($"a/f{i}.txt", $"A{i}")); sources.Add(t.Write($"b/f{i}.txt", $"B{i}")); }
            Directory.CreateDirectory(t.Combine("d"));
            var job = Run(OpKind.Move, sources, Net(t.Combine("d")), ConflictChoice.KeepBoth);
            Assert.Empty(job.Errors);
            Assert.Equal(40, Directory.GetFiles(t.Combine("d")).Select(File.ReadAllText).Distinct().Count());
        }
    }

    [Fact]
    public void The_recycle_bin_never_deletes_for_good_where_there_is_no_bin()
    {
        using var t = new TempDir();
        string f = t.Write("net.txt"), g = t.Write("net2.txt"); t.Write("dir/in.txt");
        var job = Run(OpKind.Recycle, new[] { Net(f), Net(t.Combine("dir")) }, "", ConflictChoice.Skip);
        Assert.True(File.Exists(f) && File.Exists(t.Combine("dir", "in.txt")));
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal(2, job.RecycleFailures.Count);          // the window then asks before deleting for good
        Assert.Single(FileOperations.RecycleNow(new[] { Net(g) }));
        Assert.True(File.Exists(g));
    }

    [Fact]
    public void Moving_a_file_or_folder_onto_itself_through_another_path_keeps_it()
    {
        using var t = new TempDir();
        string f = t.Write("a.txt", "only copy"); string g = t.Write("dir/b.txt", "only copy too");
        var job = Run(OpKind.Move, new[] { f, t.Combine("dir") }, Net(t.Path), ConflictChoice.Replace);
        Assert.Equal("only copy", File.ReadAllText(f));
        Assert.Equal("only copy too", File.ReadAllText(g));
        Assert.Empty(job.Errors);
    }

    [Theory]
    [InlineData(OpKind.Move)]
    [InlineData(OpKind.Copy)]
    public void A_folder_that_cannot_be_read_is_reported(OpKind kind)
    {
        using var t = new TempDir();
        t.Write("s/ok.txt"); t.Write("s/closed/one.txt");
        var dir = new DirectoryInfo(t.Combine("s", "closed"));
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var acl = dir.GetAccessControl(); acl.AddAccessRule(rule); dir.SetAccessControl(acl);
        try
        {
            var job = Run(kind, new[] { t.Combine("s") }, Net(t.Combine("d")), ConflictChoice.Skip);
            Assert.Equal(JobState.Failed, job.State);
            Assert.Contains(job.Problems, p => p.Path.EndsWith("closed"));
        }
        finally { acl.RemoveAccessRule(rule); dir.SetAccessControl(acl); }
        Assert.True(File.Exists(t.Combine("s", "closed", "one.txt")));
    }

    [Fact]
    public void Bulk_rename_gives_no_temporary_name_to_ordinary_renames()
    {
        using var t = new TempDir();
        var plan = new List<RenamePlan>();
        for (int i = 0; i < 50; i++) { t.Write($"f{i}.txt", i.ToString()); plan.Add(new(new RenameEntry(t.Path, $"f{i}.txt", false, default), $"f{i + 1}.txt", null)); }    // one long chain: f0 → f1 → f2…
        var seen = new ConcurrentBag<string>();
        using var w = new FileSystemWatcher(t.Path) { InternalBufferSize = 65536 };
        w.Renamed += (_, e) => seen.Add(e.Name ?? ""); w.Created += (_, e) => seen.Add(e.Name ?? "");
        w.EnableRaisingEvents = true;
        var done = BulkRename.Apply(plan, out var err);
        for (int i = 0; i < 50 && seen.Count < 50; i++) Thread.Sleep(20);
        Assert.Null(err);
        Assert.Equal(50, done.Count);
        for (int i = 0; i < 50; i++) Assert.Equal(i.ToString(), File.ReadAllText(t.Combine($"f{i + 1}.txt")));
        Assert.DoesNotContain(seen, n => n.Contains(".wander-"));
    }

    [Fact]
    public void Pasting_a_folder_where_it_already_is_makes_a_copy()
    {
        using var t = new TempDir();
        t.Write("dir/a.txt", "x");
        Run(OpKind.Copy, new[] { t.Combine("dir") }, t.Path, ConflictChoice.Skip);
        Assert.Equal(2, Directory.GetDirectories(t.Path).Length);
    }

    [Fact]
    public void A_folder_is_not_copied_into_itself_through_another_path()
    {
        using var t = new TempDir();
        t.Write("dir/sub/a.txt", "x");
        var job = Run(OpKind.Move, new[] { t.Combine("dir") }, Net(t.Combine("dir", "sub")), ConflictChoice.Skip);
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal(new[] { t.Combine("dir", "sub", "a.txt") }, Directory.GetFiles(t.Path, "*", SearchOption.AllDirectories));
    }
}

/// <summary>Retry, resume, archives and settings.</summary>
public class NoLossAfterwardsTests
{
    [Fact]
    public void Retry_does_only_what_failed_and_keeps_the_skipped_files()
    {
        using var t = new TempDir();
        t.Write("s/mine.txt", "source"); t.Write("d/s/mine.txt", "mine, newer"); t.Write("s/sub/ok.txt", "ok");
        string locked = t.Write("s/sub/locked.txt", "locked"), dest = t.Combine("d", "s");
        int asked = 0;
        Func<ConflictInfo, Task<ConflictAnswer>> skipOne = _ => { asked++; return Task.FromResult(new ConflictAnswer(ConflictChoice.Skip, false)); };
        var job = new OperationJob(OpKind.Copy, new[] { t.Combine("s") }, t.Combine("d")) { ResolveConflict = skipOne };
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None)) FileOperations.Run(job);
        Assert.Equal(1, asked);
        Assert.Equal(JobState.Failed, job.State);
        File.WriteAllText(Path.Combine(dest, "sub", "ok.txt"), "changed since");

        var again = job.Retry(); again.ResolveConflict = skipOne;
        FileOperations.Run(again);
        Assert.Equal(JobState.Done, again.State);
        Assert.Equal(1, asked);
        Assert.Equal("mine, newer", File.ReadAllText(Path.Combine(dest, "mine.txt")));
        Assert.Equal("changed since", File.ReadAllText(Path.Combine(dest, "sub", "ok.txt")));
        Assert.Equal("locked", File.ReadAllText(Path.Combine(dest, "sub", "locked.txt")));
    }

    [Fact]
    public void Retry_after_keep_both_makes_no_second_copy()
    {
        using var t = new TempDir();
        string a = t.Write("s/a.txt", "new"), b = t.Write("s/b.txt", "b"); t.Write("d/a.txt", "old");
        OperationJob job;
        using (new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.None)) job = NoLossTests.Run(OpKind.Copy, new[] { a, b }, t.Combine("d"), ConflictChoice.KeepBoth);
        FileOperations.Run(job.Retry());
        Assert.Equal(new[] { "a (2).txt", "a.txt", "b.txt" }, Directory.GetFiles(t.Combine("d")).Select(f => Path.GetFileName(f)!).OrderBy(x => x));
    }

    [Fact]
    public void Resume_asks_before_replacing_a_different_file_and_finishes_a_move()
    {
        using var t = new TempDir();
        string mine = t.Write("s/mine.txt", "source"), done = t.Write("s/done.txt", "same"); t.Write("d/mine.txt", "mine"); t.Write("d/done.txt", "same");
        File.SetLastWriteTimeUtc(t.Combine("d", "done.txt"), File.GetLastWriteTimeUtc(done));
        int asked = 0;
        var job = new OperationJob(OpKind.Move, new[] { mine, done }, NoLossTests.Net(t.Combine("d"))) { ResumeMode = true, ResolveConflict = _ => { asked++; return Task.FromResult(new ConflictAnswer(ConflictChoice.Skip, false)); } };
        FileOperations.Run(job);
        Assert.Equal(1, asked);
        Assert.Equal("mine", File.ReadAllText(t.Combine("d", "mine.txt")));
        Assert.True(File.Exists(mine));
        Assert.False(File.Exists(done));                                             // its copy was complete: the original goes
        Assert.Equal("same", File.ReadAllText(t.Combine("d", "done.txt")));
    }

    [Fact]
    public void Resume_does_not_delete_the_original_of_a_damaged_copy()
    {
        using var t = new TempDir();
        string f = t.Write("s/f.txt", "good"); string c = t.Write("d/f.txt", "\0\0\0\0");
        File.SetLastWriteTimeUtc(c, File.GetLastWriteTimeUtc(f));
        var job = new OperationJob(OpKind.Move, new[] { f }, NoLossTests.Net(t.Combine("d"))) { ResumeMode = true, ResolveConflict = _ => Task.FromResult(new ConflictAnswer(ConflictChoice.Replace, false)) };
        FileOperations.Run(job);
        Assert.Equal("good", File.ReadAllText(c));
    }

    [Fact]
    public void The_bin_still_receives_ordinary_items_through_windows()
    {
        using var t = new TempDir();
        string f = t.Write("wander-bin-" + Guid.NewGuid().ToString("N") + ".txt", "x");
        ShellRecycle.Move(new[] { f });
        Assert.False(File.Exists(f));
        Assert.Empty(RecycleBin.Restore(new[] { f }));                               // it really was in the bin
        Assert.Equal("x", File.ReadAllText(f));
    }

    [Fact]
    public async Task An_archive_says_what_it_does_not_contain()
    {
        using var t = new TempDir();
        t.Write("s/ok.txt", "ok"); string open = t.Write("s/open.docx", "shared"), locked = t.Write("s/locked.docx", "locked"); t.Write("other/s/ok.txt", "second");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{t.Combine("s", "loop")}\" \"{t.Combine("s")}\"") { CreateNoWindow = true })!.WaitForExit();
        var missed = new List<string>();
        string zip;
        using (new FileStream(open, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            zip = await ShellExtras.ZipAsync(new[] { t.Combine("s"), t.Combine("other", "s") }, t.Path, missed);
        Assert.Equal(Path.GetRelativePath(t.Path, locked), string.Join(" | ", missed.Select(m => Path.GetRelativePath(t.Path, m))));
        string got = await ShellExtras.UnzipAsync(zip);
        Assert.Equal("shared", File.ReadAllText(Path.Combine(got, "s", "open.docx")));
        Assert.Equal("second", File.ReadAllText(Path.Combine(got, "s (2)", "ok.txt")));
    }

    [Fact]
    public void Swaps_and_circles_are_renamed_and_a_failure_undoes_everything()
    {
        using var t = new TempDir();
        RenamePlan R(string a, string b) => new(new RenameEntry(t.Path, a, false, default), b, null);
        foreach (var n in new[] { "a", "b", "c", "d", "e" }) t.Write(n, n);
        Assert.Equal(5, BulkRename.Apply(new[] { R("a", "b"), R("b", "c"), R("c", "a"), R("d", "D"), R("e", "f") }, out var err).Count);
        Assert.Null(err);
        Assert.Equal("a b c D f", string.Join(" ", new[] { "a", "b", "c", "D", "f" }.Where(n => Directory.GetFiles(t.Path).Any(p => Path.GetFileName(p) == n))));
        Assert.Equal("cab", File.ReadAllText(t.Combine("a")) + File.ReadAllText(t.Combine("b")) + File.ReadAllText(t.Combine("c")));
        using (new FileStream(t.Combine("f"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Empty(BulkRename.Apply(new[] { R("a", "b"), R("b", "a"), R("f", "g") }, out err));
        Assert.NotNull(err);
        Assert.Equal("cab", File.ReadAllText(t.Combine("a")) + File.ReadAllText(t.Combine("b")) + File.ReadAllText(t.Combine("c")));
        Assert.Equal(5, Directory.GetFiles(t.Path).Length);
    }

    [Fact]
    public void A_damaged_or_locked_settings_file_loses_nothing()
    {
        using var t = new TempDir();
        string f = t.Combine("settings.json");
        string? Parse(string s) => s.StartsWith('{') && s.EndsWith('}') ? s : throw new FormatException();
        Assert.Null(SafeFile.Read(f, Parse, out var r)); Assert.Equal(SafeFile.Result.None, r);
        SafeFile.Write(f, "{1}"); SafeFile.Write(f, "{2}");
        Assert.Equal("{2}", SafeFile.Read(f, Parse, out r)); Assert.Equal(SafeFile.Result.Ok, r);
        File.WriteAllText(f, "{2");                                                  // cut in the middle
        Assert.Equal("{1}", SafeFile.Read(f, Parse, out r)); Assert.Equal(SafeFile.Result.FromBackup, r);
        Assert.Equal("{2", File.ReadAllText(f + ".damaged"));
        SafeFile.Write(f, "{3}");
        Assert.Equal("{3}", SafeFile.Read(f, Parse, out r)); Assert.Equal(SafeFile.Result.Ok, r);
        using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.Null(SafeFile.Read(f, Parse, out r));
        Assert.Equal(SafeFile.Result.Locked, r);
        Assert.Equal("{3}", File.ReadAllText(f));
    }
}
