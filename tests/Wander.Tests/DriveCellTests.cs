using System.Linq;
using Wander.Core;
using Wander.Views;
using Xunit;

namespace Wander.Tests;

public class DriveCellTests
{
    private static FileItem Drive(long size, long free) => new("X:\\", "X:", true) { IsDrive = true, Path2 = "X:\\", Size = size, Free = free };

    [Theory]
    [InlineData(1000, 250, 0.75, false)]
    [InlineData(1000, 100, 0.9, false)]
    [InlineData(1000, 99, 0.901, true)]
    [InlineData(1000, 0, 1.0, true)]
    [InlineData(1000, 1000, 0.0, false)]
    public void Gauge_shows_the_used_part_and_warns_under_a_tenth(long size, long free, double used, bool red)
    {
        Assert.Equal(used, DriveCell.Used(Drive(size, free))!.Value, 6);
        Assert.Equal(red, DriveCell.AlmostFull(Drive(size, free)));
    }

    [Fact]
    public void Unknown_space_has_no_gauge()
    {
        Assert.Null(DriveCell.Used(Drive(-1, -1)));
        Assert.False(DriveCell.AlmostFull(Drive(-1, -1)));
    }

    [Fact]
    public void This_PC_gives_the_space_Windows_gives()
    {
        var c = FolderReader.ReadDrives().First(d => d.FullPath == "C:\\");
        var w = new System.IO.DriveInfo("C");
        Assert.Equal(w.TotalSize, c.Size);
        Assert.InRange(c.Free, w.AvailableFreeSpace - (4L << 30), w.AvailableFreeSpace + (4L << 30));   // other programs write meanwhile
    }
}
