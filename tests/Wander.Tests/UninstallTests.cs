using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

public class UninstallTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("wander-uninstall").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Only_a_folder_that_holds_the_settings_is_ever_deleted()
    {
        string mine = Directory.CreateDirectory(Path.Combine(_dir, "Wander")).FullName, other = Directory.CreateDirectory(Path.Combine(_dir, "Other")).FullName;
        File.WriteAllText(Path.Combine(mine, "settings.json"), "{}");
        Assert.Equal(new[] { mine }, Uninstaller.DataFolders(mine, other));
        Assert.Empty(Uninstaller.DataFolders(other, null));
        Assert.Empty(Uninstaller.DataFolders("", null));
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("a & b (100%) %TEMP% ^ é ' !x!")]
    public void The_exe_is_deleted_once_it_is_free_and_nothing_else(string folder)
    {
        string dir = Directory.CreateDirectory(Path.Combine(_dir, folder)).FullName, exe = Path.Combine(dir, "Wander.exe"), neighbour = Path.Combine(dir, "Wander.txt");
        File.WriteAllText(exe, "x"); File.WriteAllText(exe + ".old", "x"); File.WriteAllText(neighbour, "keep");
        using (new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.True(Uninstaller.DeleteExeSoon(exe));
            System.Threading.Thread.Sleep(1500);
            Assert.True(File.Exists(exe));       // still "running"
        }
        var sw = Stopwatch.StartNew();
        while ((File.Exists(exe) || File.Exists(exe + ".old")) && sw.ElapsedMilliseconds < 8000) System.Threading.Thread.Sleep(50);
        Assert.False(File.Exists(exe));
        Assert.False(File.Exists(exe + ".old"));
        Assert.Equal("keep", File.ReadAllText(neighbour));
    }

    [Fact]
    public void The_answer_opens_a_GitHub_page_with_the_reasons_and_the_words()
    {
        string link = LeavingNote.Link(new[] { LeavingNote.Reasons[1], LeavingNote.Reasons[3] }, "  Été & co #1\nligne 2  ");
        Assert.StartsWith("https://github.com/Skyarz31/wander/issues/new?title=", link);
        string text = Uri.UnescapeDataString(link);
        Assert.Contains("title=Uninstalled: Something does not work, A feature is missing&body=", text);
        Assert.Contains("- A feature is missing\n\nÉté & co #1\nligne 2\n\nWander ", text);
        Assert.Equal(2, link.Count(c => c is '?' or '&'));      // what was typed never becomes a part of the address
        Assert.DoesNotContain("#", link);
    }

    [Fact]
    public void A_very_long_answer_is_cut_without_breaking_a_character()
    {
        string link = LeavingNote.Link(Array.Empty<string>(), new string('a', LeavingNote.MaxText - 1) + "😀😀");
        Assert.Contains("other reason", Uri.UnescapeDataString(link));
        Assert.DoesNotContain("%EF%BF%BD", link);
    }
}
