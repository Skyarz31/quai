using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

public class LeftoverBugsTests
{
    [Theory]
    [InlineData(OpKind.Move)]
    [InlineData(OpKind.Copy)]
    public void Two_operations_that_want_the_same_names_ask_instead_of_failing(OpKind kind)
    {
        using var t = new TempDir();
        string to = t.Combine("to"); Directory.CreateDirectory(to);
        var jobs = new[] { "a", "b" }.Select(d =>
        {
            Directory.CreateDirectory(t.Combine(d));
            for (int i = 0; i < 300; i++) File.WriteAllText(Path.Combine(t.Combine(d), i + ".txt"), d);
            return new OperationJob(kind, Directory.GetFiles(t.Combine(d)), to) { ResolveConflict = _ => Task.FromResult(new ConflictAnswer(ConflictChoice.KeepBoth, true)) };
        }).ToArray();
        Parallel.ForEach(jobs, FileOperations.Run);
        Assert.All(jobs, j => Assert.Empty(j.Errors));
        var all = Directory.GetFiles(to);
        Assert.Equal(600, all.Length);
        Assert.Equal(300, all.Count(f => File.ReadAllText(f) == "a"));
    }

    [Fact]
    public async Task A_download_that_goes_silent_ends()
    {
        await Assert.ThrowsAsync<IOException>(() => Updater.ReadAsync(new Silent(), new byte[8], CancellationToken.None, 100));
        using var stop = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Updater.ReadAsync(new Silent(), new byte[8], stop.Token, 5000));
    }

    private sealed class Silent : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) { await Task.Delay(-1, ct); return 0; }
    }
}
