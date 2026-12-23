using System.IO;
using System.Linq;
using Wander.Core;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

/// <summary>Names Windows reads as another one ("notes." is "notes" for it): acting on one must never touch the other.</summary>
public class OddNameTests
{
    private static string L(string p) => @"\\?\" + p;

    [Theory]
    [InlineData(@"C:\a\notes.", true)]
    [InlineData(@"C:\a\notes ", true)]
    [InlineData(@"C:\a \notes.txt", true)]
    [InlineData(@"C:\a\nul", true)]
    [InlineData(@"C:\a\Con.txt", true)]
    [InlineData(@"\\srv\share\x.", true)]
    [InlineData(@"C:\a\notes.txt", false)]
    [InlineData(@"C:\a\console.txt", false)]
    [InlineData(@"C:\a\..\b.", false)]
    [InlineData(@"C:\", false)]
    [InlineData(@"\\?\C:\a.", false)]
    public void Odd_names_are_recognised(string path, bool odd) => Assert.Equal(odd, PathUtil.IsOdd(path));

    [Theory]
    [InlineData("notes.")]
    [InlineData("notes ")]
    [InlineData("nul")]
    public void Only_the_file_asked_for_is_touched(string odd)
    {
        using var t = new TempDir();
        string plain = t.Write("notes", "plain"), path = t.Path + "\\" + odd, d = t.Combine("d");
        Directory.CreateDirectory(d);
        try
        {
            void Again() => File.WriteAllText(L(path), "odd");
            void Check() { Assert.Equal("plain", File.ReadAllText(L(plain))); Assert.False(File.Exists(L(path))); }

            Again();
            FileOperations.Run(new OperationJob(OpKind.Delete, new[] { path })); Check();
            Again();
            var bin = new OperationJob(OpKind.Recycle, new[] { path }); FileOperations.Run(bin);
            Assert.Equal(JobState.Done, bin.State); Check();
            Assert.Empty(RecycleBin.Restore(new[] { path }));
            Assert.Equal("odd", File.ReadAllText(L(path)));
            NoLossTests.Run(OpKind.Copy, new[] { path }, d, ConflictChoice.Replace);
            Assert.Equal("odd", File.ReadAllText(L(d + "\\" + odd)));
            NoLossTests.Run(OpKind.Move, new[] { path }, d, ConflictChoice.Replace); Check();
            Again();
            Assert.Null(FileOperations.Rename(path, "good name.txt")); Check();
            Assert.Equal("odd", File.ReadAllText(t.Combine("good name.txt")));
        }
        finally { FileOperations.DeleteTree(L(t.Path)); }
    }

    [Fact]
    public void An_odd_folder_is_renamed_and_a_long_one_too()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(L(t.Path + @"\dir.")); File.WriteAllText(L(t.Path + @"\dir.\in."), "x");
        Assert.Null(FileOperations.Rename(t.Path + @"\dir.", "dir"));
        Assert.Equal("x", File.ReadAllText(L(t.Path + @"\dir\in.")));
        // only one of the two paths is long: .NET refused ("identical roots")
        string name = new('n', 200);
        Assert.Null(FileOperations.Rename(t.Combine("dir"), name));
        Assert.Null(FileOperations.Rename(t.Combine(name), "short"));
        Assert.Equal("x", File.ReadAllText(L(t.Path + @"\short\in.")));
        FileOperations.DeleteTree(L(t.Path));
    }

    [Fact]
    public void Keep_both_finds_a_name_even_for_the_longest_one()
    {
        using var t = new TempDir();
        string name = new string('n', 251) + ".txt";
        File.WriteAllText(L(t.Combine(name)), "1");
        string free = PathUtil.UniqueName(t.Path, name, false);
        Assert.Equal(255, free.Length);
        Assert.EndsWith(" (2).txt", free);
    }
}
