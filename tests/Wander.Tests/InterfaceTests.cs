using System;
using System.Linq;
using Wander.Services;
using Wander.Views;
using Xunit;

namespace Wander.Tests;

/// <summary>Layout and wording rules of the interface that can be checked without a window.</summary>
public class InterfaceTests
{
    [Theory]
    [InlineData(1900)] [InlineData(1000)] [InlineData(700)] [InlineData(560)] [InlineData(480)] [InlineData(380)] [InlineData(300)] [InlineData(120)]
    public void Columns_always_fit_beside_the_scroll_bar(double row)
    {
        ColumnModel.SetBinMode(false);
        var w = ColumnModel.Fit(row);
        Assert.True(w.Sum() <= row - ColumnModel.Gutter + 0.5, $"{w.Sum()} in {row}");
        Assert.All(w, x => Assert.True(x >= 0));
    }

    [Fact]
    public void A_narrow_list_keeps_the_size_and_leaves_the_type_out_first()
    {
        ColumnModel.SetBinMode(false);
        int type = ColumnModel.All.FindIndex(c => c.Id == "type"), size = ColumnModel.All.FindIndex(c => c.Id == "size"), date = ColumnModel.All.FindIndex(c => c.Id == "date");
        var wide = ColumnModel.Fit(1200);
        Assert.Equal(150, wide[type]); Assert.Equal(150, wide[size]); Assert.Equal(ColumnModel.NameMaxWidth, wide[0]);
        var narrow = ColumnModel.Fit(420);
        Assert.Equal(0, narrow[type]); Assert.True(narrow[size] > 0); Assert.True(narrow[date] > 0); Assert.True(narrow[0] >= ColumnModel.All[0].MinWidth);
    }
}
