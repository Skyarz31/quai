using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Wander.Core;
using Wander.Services;
using Xunit;
using Xunit.Abstractions;

namespace Wander.Tests;

[Collection("alone")]
public class CloudReplaceTests
{
    private readonly ITestOutputHelper _o;
    public CloudReplaceTests(ITestOutputHelper o) => _o = o;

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

    [Fact]
    public void Speed_of_replacing()
    {
        using var t = new TempDir();
        const int n = 2000;
        foreach (var d in new[] { "s", "d1", "d2" }) for (int i = 0; i < n; i++) t.Write($"{d}/{i}.txt", d + i);
        foreach (var (d, keep) in new[] { ("d1", false), ("d2", true) })
        {
            var kept = new ReplacedFiles();
            var job = new OperationJob(OpKind.Copy, Directory.GetFiles(t.Combine("s")), t.Combine(d)) { Replaced = keep ? kept : null, Remembered = new ConflictAnswer(ConflictChoice.Replace, true) };
            var c = Stopwatch.StartNew(); FileOperations.Run(job); _o.WriteLine($"{d} kept={kept.Count}: {c.ElapsedMilliseconds} ms");
            foreach (var f in Directory.GetFiles(t.Combine(d))) File.Delete(f);
            c.Restart(); kept.PutBack(); _o.WriteLine($"back: {c.ElapsedMilliseconds} ms");
        }
    }
}
