using System.Linq;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

public class MenuTimerTests
{
    [Fact]
    public void The_slowest_program_comes_first_and_one_that_never_answers_before_all()
    {
        var l = MenuTimer.Parse(new[] { ">Seven", "=12.5", ">Cloud", "=200", ">Seven", "=20", ">Stuck" });
        Assert.Equal(new[] { "Stuck", "Cloud", "Seven" }, l.Select(r => r.Name));
        Assert.Equal(32.5, l[2].Ms);
        Assert.Equal(Health.Problem, CheckUp.RightClick(l)!.State);
        Assert.Contains("Cloud", CheckUp.RightClick(l)!.Text);
        Assert.DoesNotContain("Seven", CheckUp.RightClick(l)!.Text);
        Assert.Equal(Health.Good, CheckUp.RightClick(l.Skip(2).ToList())!.State);
        Assert.Null(CheckUp.RightClick(new()));
    }
}
