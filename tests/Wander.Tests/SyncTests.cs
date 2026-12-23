using System;
using System.IO;
using System.Linq;
using Wander.Services;
using Wander.Views;
using Xunit;

namespace Wander.Tests;

public class SyncTests
{
    [Fact]
    public void Two_folders_become_the_same_and_nothing_is_lost()
    {
        using var t = new TempDir();
        string a = t.Combine("a"), b = t.Combine("b");
        void At(string rel, string text, int day) { t.Write(rel, text); File.SetLastWriteTimeUtc(t.Combine(rel.Replace('/', '\\')), new DateTime(2026, 1, day)); }
        At("a/same.txt", "s", 1); At("b/same.txt", "s", 1);
        At("a/sub/deep/new.txt", "from a", 2); At("b/other/new.txt", "from b", 2);
        At("a/sub/x.txt", "newer", 5); At("b/sub/x.txt", "older one", 3);
        At("a/y.txt", "old", 3); At("b/y.txt", "new from b", 5);
        At("a/z.txt", "12", 4); At("b/z.txt", "123", 4);                 // same date, another size
        At("a/odd", "file", 1); At("b/odd/in.txt", "folder", 1);          // a file here, a folder there
        var p = FolderSync.Compare(a, b);
        Assert.Equal(new[] { "sub\\deep\\new.txt", "sub\\x.txt" }, p.There.Select(i => i.Name).OrderBy(x => x));
        Assert.Equal(new[] { "other\\new.txt", "y.txt" }, p.Back.Select(i => i.Name).OrderBy(x => x));
        Assert.Equal(new[] { "odd", "z.txt" }, p.Unclear.OrderBy(x => x));
        Assert.Equal(1, p.Same);
        foreach (var job in FolderSync.Jobs(a, b, p.There, p.Back)) { FileOperations.Run(job); Assert.Equal(JobState.Done, job.State); }
        foreach (var d in new[] { a, b })
        {
            Assert.Equal("from a", File.ReadAllText(Path.Combine(d, "sub", "deep", "new.txt")));
            Assert.Equal("from b", File.ReadAllText(Path.Combine(d, "other", "new.txt")));
            Assert.Equal("newer", File.ReadAllText(Path.Combine(d, "sub", "x.txt")));
            Assert.Equal("new from b", File.ReadAllText(Path.Combine(d, "y.txt")));
        }
        Assert.Equal("12", File.ReadAllText(Path.Combine(a, "z.txt"))); Assert.Equal("123", File.ReadAllText(Path.Combine(b, "z.txt")));
        var again = FolderSync.Compare(a, b);
        Assert.Empty(again.There); Assert.Empty(again.Back);
    }

    [Fact]
    public void A_file_changed_after_the_comparison_is_not_replaced_by_an_older_one()
    {
        using var t = new TempDir();
        t.Write("a/x.txt", "from a"); t.Write("b/x.txt", "old");
        File.SetLastWriteTimeUtc(t.Combine("b", "x.txt"), DateTime.UtcNow.AddDays(-2));
        var p = FolderSync.Compare(t.Combine("a"), t.Combine("b"));
        File.WriteAllText(t.Combine("b", "x.txt"), "written meanwhile"); File.SetLastWriteTimeUtc(t.Combine("b", "x.txt"), DateTime.UtcNow.AddMinutes(5));
        foreach (var job in FolderSync.Jobs(t.Combine("a"), t.Combine("b"), p.There, p.Back)) FileOperations.Run(job);
        Assert.Equal("written meanwhile", File.ReadAllText(t.Combine("b", "x.txt")));
    }

    [Fact]
    public void Folders_inside_one_another_are_refused()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(t.Combine("a", "b")); Directory.CreateDirectory(t.Combine("ab"));
        Assert.True(SyncWindow.Overlap(t.Combine("a"), t.Combine("a", "b")));
        Assert.True(SyncWindow.Overlap(t.Combine("a") + "\\", t.Combine("A")));
        Assert.False(SyncWindow.Overlap(t.Combine("a"), t.Combine("ab")));
    }

    [Fact]
    public void A_verified_copy_gives_a_list_of_checksums()
    {
        using var t = new TempDir();
        t.Write("s/one.txt", "abc"); t.Write("s/sub/two.txt", "");
        var job = new OperationJob(OpKind.Copy, new[] { t.Combine("s") }, t.Combine("d")) { Verify = true };
        FileOperations.Run(job);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad *d/s/one.txt\ne3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855 *d/s/sub/two.txt\n", CopyReport.Checksums(job, t.Path));
    }

    [Fact]
    public void Of_each_group_of_duplicates_the_oldest_stays()
    {
        using var t = new TempDir();
        var all = new[] { "b.txt", "a.txt", "c.txt" }.Select(n => t.Write(n, "x")).ToList();
        for (int i = 0; i < 3; i++) File.SetCreationTimeUtc(all[i], new DateTime(2026, 1, 10 - i));
        Assert.Equal(new[] { all[1], all[0] }, DiskUsageWindow.Extra(new[] { new DuplicateGroup(1, all) }));
    }
}
