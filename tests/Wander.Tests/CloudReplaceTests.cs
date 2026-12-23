using System.IO;
using Wander.Core;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

[Collection("alone")]
public class CloudReplaceTests
{
    /// <summary>In a folder that stands for OneDrive: the replaced file is copied to the bin, "undo" brings it back, and "redo" puts it away again.</summary>
    [Fact]
    public void A_replaced_file_of_OneDrive_goes_to_the_bin()
    {
        using var t = new TempDir();
        t.Write("new/a.txt", "new"); t.Write("cloud/a.txt", "old");
        string dest = t.Combine("cloud", "a.txt");
        CloudSync.RootsForTest(new[] { t.Combine("cloud") });
        try
        {
            if (!ReplacedFiles.CanKeep(t.Combine("new", "a.txt"))) return;      // a bin that is off, or a disk almost full
            Assert.True(ReplacedFiles.CanKeep(dest));
            var kept = new ReplacedFiles();
            var job = new OperationJob(OpKind.Copy, new[] { t.Combine("new", "a.txt") }, t.Combine("cloud")) { Replaced = kept, Remembered = new ConflictAnswer(ConflictChoice.Replace, true) };
            FileOperations.Run(job);
            Assert.Equal("new", File.ReadAllText(dest));
            Assert.Equal(1, kept.Count);
            File.Delete(dest);
            Assert.Null(kept.PutBack());
            Assert.Equal("old", File.ReadAllText(dest));
            kept.PutAway();
            Assert.False(File.Exists(dest));
            Assert.Null(kept.PutBack());
            Assert.Equal("old", File.ReadAllText(dest));
            // only online: never downloaded for that
            File.SetAttributes(dest, FileAttributes.Offline);
            Assert.False(ReplacedFiles.CanKeep(dest));
        }
        finally { CloudSync.RootsForTest(null); }
    }

    /// <summary>A file that is only online is never read by a comparison or a search: that would download it.</summary>
    [Fact]
    public void A_file_only_online_is_not_downloaded_to_be_compared_or_searched()
    {
        using var t = new TempDir();
        t.Write("a.txt", "zebra"); t.Write("b.txt", "zebra");
        string a = t.Combine("a.txt"), b = t.Combine("b.txt");
        var job = new OperationJob(OpKind.Copy, new[] { a });
        Assert.False(CloudSync.IsOnlineOnly(b));
        Assert.True(FileOperations.SameContent(job, a, b));
        Assert.NotNull(SearchIndex.FindInFile(b, "zebra", default));
        File.SetAttributes(b, FileAttributes.Offline);
        Assert.True(CloudSync.IsOnlineOnly(b));
        Assert.False(FileOperations.SameContent(job, a, b));
        Assert.Null(SearchIndex.FindInFile(b, "zebra", default));
    }
}
