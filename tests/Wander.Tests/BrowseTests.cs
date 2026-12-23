using System;
using System.IO;
using System.Linq;
using System.Text;
using Wander.Core;
using Wander.Services;
using Wander.Views;
using Xunit;

namespace Wander.Tests;

public class BrowseTests
{
    private static string Folder()
    {
        string d = Path.Combine(Path.GetTempPath(), "wander-browse-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void Names_sort_like_in_the_windows_explorer()
    {
        var want = new[] { "_notes.txt", "10.txt", "abc.txt", "école.txt", "ecole2.txt", "été.txt", "file 2.txt", "file 10.txt", "Zoo.txt" };
        foreach (bool down in new[] { false, true })
        {
            var items = want.Reverse().Select(n => new FileItem("C:\\x", n, false)).ToList();
            Sorting.Sort(items, "name", down);
            Assert.Equal(down ? want.Reverse() : want, items.Select(i => i.Name));
        }
        Assert.True(NameOrder.Compare("école", "f") < 0);
        Assert.True(NameOrder.Key(new string('é', 3000)).AsSpan().SequenceCompareTo(NameOrder.Key(new string('f', 3000))) < 0);      // longer than the room kept for a key
    }

    [Fact]
    public void Sorting_by_type_follows_the_names_on_screen()
    {
        var items = new[] { ".exe", ".txt", ".zip", ".dll", ".html", ".png", ".lnk", ".zzz" }.Select(e => new FileItem("C:\\x", "a" + e, false)).ToList();
        Sorting.Sort(items, "type", false);
        var shown = items.Select(IconCache.TypeName).ToList();
        for (int i = 1; i < shown.Count; i++) Assert.True(NameOrder.Compare(shown[i - 1], shown[i]) <= 0, string.Join(" | ", shown));
    }

    [Fact]
    public void One_spelling_per_folder()
    {
        string d = Folder();
        try
        {
            string sub = Directory.CreateDirectory(Path.Combine(d, "Sub Folder")).FullName;
            foreach (var spelling in new[] { sub, sub + "\\", sub.ToUpperInvariant(), sub.ToLowerInvariant(), sub.Replace('\\', '/'), sub + "\\..\\Sub Folder", @"\\?\" + sub, sub.Replace("\\Sub", "\\\\Sub") })
                Assert.EndsWith(Path.GetFileName(d) + "\\Sub Folder", PathUtil.Tidy(spelling));
            Assert.Equal("C:\\", PathUtil.Tidy("c:"));
            Assert.Equal("C:\\", PathUtil.Tidy("c:\\"));
            Assert.Equal(FolderReader.ThisPc, PathUtil.Tidy(FolderReader.ThisPc));
            Assert.Equal("C:\\not there\\x", PathUtil.Tidy("C:\\not there\\x\\"));
        }
        finally { Directory.Delete(d, true); }
    }

    [Fact]
    public void Text_is_read_in_the_encoding_it_was_written_in()
    {
        const string text = "été à Liège, 12 €\r\nœuf";
        foreach (var (name, bytes) in new[]
        {
            ("utf-8", Encoding.UTF8.GetBytes(text)), ("utf-8 mark", Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray()),
            ("utf-16", Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray()), ("utf-16 be", Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes(text)).ToArray()),
            ("windows", CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes(text)),
        })
            if (name != "windows" || PreviewFiles.Ansi.CodePage == 1252) Assert.Equal((name, text), (name, PreviewFiles.Decode(bytes, bytes.Length)));
        Assert.Null(PreviewFiles.Decode(new byte[] { 1, 2, 0, 0, 0, 3, 77, 90, 0, 0 }, 10));
        var cut = Encoding.UTF8.GetBytes("abcé");       // cut in the middle of the last letter
        Assert.Equal("abc", PreviewFiles.Decode(cut, cut.Length - 1));
        Assert.Equal("", PreviewFiles.Decode(new byte[4], 0));
    }

    [Fact]
    public void Media_clock() => Assert.Equal(("0:07", "12:05", "1:02:03"), (MediaView.Clock(TimeSpan.FromSeconds(7)), MediaView.Clock(new TimeSpan(0, 12, 5)), MediaView.Clock(new TimeSpan(1, 2, 3))));
}
