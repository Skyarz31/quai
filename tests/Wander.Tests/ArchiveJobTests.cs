using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

/// <summary>ZIP files are made and opened by the queue: progress, pause, cancel, and nothing half done left behind.</summary>
[Collection("alone")]
public class ArchiveJobTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("wander-tests-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string BigFolder(int files = 24)
    {
        string d = Directory.CreateDirectory(Path.Combine(_dir, "photos")).FullName;
        for (int i = 0; i < files; i++) File.WriteAllBytes(Path.Combine(d, i + ".bin"), RandomNumberGenerator.GetBytes(1 << 20));
        return d;
    }

    private static void WaitFor(Func<bool> until) { for (int i = 0; i < 1000 && !until(); i++) Thread.Sleep(10); Assert.True(until()); }

    [Fact]
    public void A_folder_goes_into_an_archive_and_comes_back_the_same_with_its_progress()
    {
        string d = BigFolder(6);
        var zip = ArchiveJobs.Zip(new[] { d }, _dir);
        FileOperations.Run(zip);
        Assert.Equal(JobState.Done, zip.State);
        Assert.Equal(6L << 20, zip.TotalBytes);
        Assert.Equal(zip.TotalBytes, zip.DoneBytes);
        var back = ArchiveJobs.Extract(new[] { zip.Made });
        FileOperations.Run(back);
        Assert.Equal(JobState.Done, back.State);
        Assert.Equal(back.TotalBytes, back.DoneBytes);
        foreach (var f in Directory.GetFiles(d)) Assert.Equal(File.ReadAllBytes(f), File.ReadAllBytes(Path.Combine(back.Made, "photos", Path.GetFileName(f))));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Paused_it_stops_and_canceled_it_leaves_nothing(bool making)
    {
        string d = BigFolder();
        OperationJob job = making ? ArchiveJobs.Zip(new[] { d }, _dir) : ArchiveJobs.Extract(new[] { ShellExtras.Zip(new[] { d }, _dir, new(), null) });
        var before = Directory.GetFileSystemEntries(_dir).OrderBy(x => x).ToList();
        // paused from within, at the first piece: the test does not depend on the speed of the disk
        bool begun = false;
        job.Writing = (_, b) => begun |= b;
        var run = Task.Run(() => FileOperations.Run(job));
        WaitFor(() => job.State == JobState.Running);
        job.Pause();
        Thread.Sleep(150);
        long at = job.DoneBytes;
        Thread.Sleep(250);
        Assert.Equal(at, job.DoneBytes);
        Assert.False(run.IsCompleted);
        job.Resume();
        WaitFor(() => begun);
        job.Cancel();
        run.Wait(10000);
        Assert.Equal(JobState.Canceled, job.State);
        Assert.Equal("", job.Made);
        Assert.Equal(before, Directory.GetFileSystemEntries(_dir).OrderBy(x => x).ToList());
    }

    [Fact]
    public void Some_items_of_a_folder_of_the_archive()
    {
        string zip = Path.Combine(_dir, "a.zip");
        using (var za = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (var n in new[] { "docs/1.txt", "docs/2.txt", "docs/sub/3.txt", "other.txt" })
                using (var w = new StreamWriter(za.CreateEntry(n).Open())) w.Write(n);
        var job = ArchiveJobs.Extract(new[] { zip + @"\docs\1.txt", zip + @"\docs\sub" });
        FileOperations.Run(job);
        Assert.Equal(JobState.Done, job.State);
        Assert.Equal(new[] { "1.txt", @"sub\3.txt" }, Directory.GetFiles(job.Made, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(job.Made, f)).OrderBy(x => x));
        Assert.Equal(10 + 14, job.TotalBytes);
    }

    [Fact]
    public void An_archive_that_announces_more_than_the_disk_can_hold_is_refused_before_anything_is_written()
    {
        string zip = Path.Combine(_dir, "bomb.zip");
        using (var za = ZipFile.Open(zip, ZipArchiveMode.Create))
            using (var s = za.CreateEntry("a.bin").Open()) s.Write(new byte[1000]);
        // the size announced in the central directory becomes 4 GB, a thousand times over
        byte[] b = File.ReadAllBytes(zip);
        int c = Enumerable.Range(0, b.Length - 4).Last(i => b[i] == 0x50 && b[i + 1] == 0x4b && b[i + 2] == 1 && b[i + 3] == 2);
        int len = 46 + 5;
        byte[] one = b.Skip(c).Take(len).ToArray();
        BitConverter.GetBytes(0xFFFFFFF0u).CopyTo(one, 24);
        const int times = 5000;
        byte[] end = b.Skip(b.Length - 22).ToArray();
        BitConverter.GetBytes((ushort)times).CopyTo(end, 8); BitConverter.GetBytes((ushort)times).CopyTo(end, 10); BitConverter.GetBytes(len * times).CopyTo(end, 12);
        File.WriteAllBytes(zip, b.Take(c).Concat(Enumerable.Repeat(one, times).SelectMany(x => x)).Concat(end).ToArray());
        var job = ArchiveJobs.Extract(new[] { zip });
        FileOperations.Run(job);
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal(0, job.DoneBytes);
        Assert.Equal(new[] { zip }, Directory.GetFileSystemEntries(_dir));
    }
}
