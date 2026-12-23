using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

/// <summary>One operation at a time on each disk, side by side when they share none; the order of those that wait can be changed.</summary>
[Collection("alone")]
public class LaneTests
{
    private static void WaitFor(Func<bool> until) { for (int i = 0; i < 500 && !until(); i++) Thread.Sleep(10); Assert.True(until()); }

    /// <summary>A job that lasts until it is told to end.</summary>
    private static (OperationJob Job, ManualResetEventSlim End) Held(string source, string dest)
    {
        var end = new ManualResetEventSlim();
        return (new OperationJob(OpKind.Zip, new[] { source }, dest) { Work = j => end.Wait(j.Token) }, end);
    }

    private static OperationQueue Queue(TempDir t) => new(new QueueJournal(t.Combine("journal"))) { DiskOf = p => p.Substring(0, 1).ToUpperInvariant() };

    [Fact]
    public void Two_disks_work_side_by_side_and_one_disk_does_one_thing_at_a_time()
    {
        using var t = new TempDir();
        var q = Queue(t);
        var a = Held(@"P:\a", @"P:\x"); var b = Held(@"P:\b", @"P:\y"); var c = Held(@"R:\c", @"R:\x"); var d = Held(@"P:\d", @"R:\z"); var e = Held(@"R:\e", @"R:\y");
        foreach (var j in new[] { a, b, c, d, e }) q.Enqueue(j.Job);
        WaitFor(() => a.Job.State == JobState.Running && c.Job.State == JobState.Running);
        Thread.Sleep(150);
        Assert.Equal(new[] { b.Job, d.Job, e.Job }, q.Waiting);      // e would pass before d, which waits for the same disk: it keeps its turn
        c.End.Set(); WaitFor(() => c.Job.IsFinished); Thread.Sleep(150);
        Assert.Equal(new[] { b.Job, d.Job, e.Job }, q.Waiting);
        a.End.Set(); WaitFor(() => b.Job.State == JobState.Running);
        b.End.Set(); WaitFor(() => d.Job.State == JobState.Running);
        Assert.Equal(new[] { e.Job }, q.Waiting);
        d.End.Set(); WaitFor(() => e.Job.State == JobState.Running);
        e.End.Set(); WaitFor(() => e.Job.IsFinished);
    }

    [Fact]
    public void The_order_can_change_but_not_between_two_operations_on_the_same_files()
    {
        using var t = new TempDir();
        var q = Queue(t);
        var first = Held(@"P:\first", @"P:\x"); var one = Held(@"P:\one", @"P:\y"); var two = Held(@"P:\two", @"P:\z"); var three = Held(@"P:\two\inside", @"P:\w");
        foreach (var j in new[] { first, one, two, three }) q.Enqueue(j.Job);
        Assert.True(q.Move(two.Job, -1));
        Assert.Equal(new[] { two.Job, one.Job, three.Job }, q.Waiting);
        Assert.False(q.Move(two.Job, -1));                 // already the first
        Assert.True(q.Move(three.Job, -1));
        Assert.False(q.Move(three.Job, -1));               // its file is in the folder of the one before
        Assert.Equal(new[] { two.Job, three.Job, one.Job }, q.Waiting);
        first.End.Set(); WaitFor(() => two.Job.State == JobState.Running);
        foreach (var j in new[] { two, three, one }) { j.End.Set(); WaitFor(() => j.Job.IsFinished); }
    }

    [Fact]
    public void The_disk_of_a_drive_is_known_and_a_network_folder_is_its_computer()
    {
        Assert.Contains(":", FastCopy.DiskOf(Environment.SystemDirectory));
        Assert.Equal(FastCopy.DiskOf(@"\\Nas\photos\a"), FastCopy.DiskOf(@"\\nas\music"));
    }
}
