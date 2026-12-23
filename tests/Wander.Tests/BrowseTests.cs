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

    [Theory]
    [InlineData("ecole", true)]
    [InlineData("ÉCOLE", true)]
    [InlineData("*.pdf", true)]
    [InlineData("pdf ecole", true)]
    [InlineData("type:document", true)]
    [InlineData("type:documents ecole", true)]
    [InlineData("type:image", false)]
    [InlineData("type:dossier", false)]
    [InlineData("date:semaine", true)]
    [InlineData("date:hier", false)]
    [InlineData("size:>100mb", false)]
    [InlineData("*.txt", false)]
    public void The_filter_knows_kinds_dates_and_forgets_accents(string text, bool shown) =>
        Assert.Equal(shown, SearchQuery.Parse(text).Matches("Mon école.pdf", false, 1000, DateTime.Now));

    [Fact]
    public void Accents_do_not_matter_and_a_mac_name_is_found()
    {
        Assert.Equal("ecole", SearchQuery.Fold("ÉcoLe"));
        Assert.Equal("ecole", SearchQuery.Fold("e\u0301cole"));
        Assert.Equal("naive œuf 日本", SearchQuery.Fold("Naïve Œuf 日本"));
        string d = Folder(), other = Folder();
        try
        {
            File.WriteAllText(Path.Combine(d, "E\u0301cole.txt"), ""); File.WriteAllText(Path.Combine(d, "école 2.txt"), "");
            File.WriteAllBytes(Path.Combine(other, "ecole 3.txt"), new byte[] { (byte)'u', (byte)'n', (byte)' ', 0xE9, (byte)'t', 0xE9 });
            var index = new SearchIndex(d, other);            // two folders in one index, like the drives of This PC
            index.BuildAsync(default).GetAwaiter().GetResult();
            Assert.Equal(3, index.Search("ecole", 10, default).Count);
            Assert.Equal(3, index.Search("école", 10, default).Count);
            Assert.Equal(other, index.Search("ecole 3", 10, default).Single().Dir);
            if (PreviewFiles.Ansi.CodePage == 1252) Assert.Equal("1: un été", SearchIndex.FindInFile(Path.Combine(other, "ecole 3.txt"), "été", default));
        }
        finally { Directory.Delete(d, true); Directory.Delete(other, true); }
    }

    [Fact]
    public void Dates_can_be_written_in_the_language_of_the_user()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fr-BE");
            Assert.Equal(new DateTime(2025, 2, 1), SearchQuery.Parse("date:>1/02/2025").From);
            Assert.Equal(new DateTime(2025, 2, 1), SearchQuery.Parse("date:>2025-02-01").From);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void Quick_filters_write_in_the_box()
    {
        Assert.Equal("cat type:image", QuickFilters.Toggle("cat", "type:image"));
        Assert.Equal("cat type:video", QuickFilters.Toggle("cat type:image", "type:video"));
        Assert.Equal("cat", QuickFilters.Toggle("cat type:video", "type:video"));
        Assert.Equal("type:video date:week", QuickFilters.Toggle("type:video", "date:week"));
        foreach (var (_, word) in QuickFilters.Choices().SelectMany(g => g)) Assert.True(SearchQuery.Parse(word).HasFilters, word);
    }

    [Fact]
    public void A_zip_is_walked_like_a_folder_and_never_leaves_its_folder()
    {
        string d = Folder(), zip = Path.Combine(d, "a.zip"), outside = Path.Combine(d, "out");
        try
        {
            using (var za = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                foreach (var name in new[] { "docs/sub/b.txt", "docs/c.txt", "été.txt", "../evil.txt", "empty/" })
                {
                    var e = za.CreateEntry(name);
                    if (name.EndsWith('/')) continue;
                    using var w = new StreamWriter(e.Open());
                    w.Write(name);
                }
            Assert.True(FolderReader.IsVirtual(zip)); Assert.True(ZipFolder.Is(zip + "\\docs")); Assert.False(ZipFolder.Is(d)); Assert.False(ZipFolder.Is(Path.Combine(d, "none.zip")));
            string Names(string path) => string.Join(",", ZipFolder.List(path, default).Select(i => i.Name + (i.IsDir ? "/" : "")).OrderBy(n => n, StringComparer.Ordinal));
            Assert.Equal("docs/,empty/,été.txt", Names(zip));
            Assert.Equal("c.txt,sub/", Names(zip + "\\docs"));
            Assert.Equal("", Names(zip + "\\empty"));
            Assert.Throws<DirectoryNotFoundException>(() => ZipFolder.List(zip + "\\nothing", default));
            Assert.Equal(20, ZipFolder.List(zip, default).Single(i => i.Name == "docs").FolderSize - 4);
            var damaged = new System.Collections.Generic.List<string>();
            Assert.Equal(1, ZipFolder.ExtractTo(zip + "\\docs", new[] { "sub" }, outside, damaged));
            Assert.Equal("docs/sub/b.txt", File.ReadAllText(Path.Combine(outside, "sub", "b.txt")));
            Assert.Empty(damaged);
            Assert.False(File.Exists(Path.Combine(d, "evil.txt")));
            Assert.Throws<InvalidDataException>(() => ZipFolder.ExtractTo(zip, null, Path.Combine(d, "all"), damaged));
            Assert.False(File.Exists(Path.Combine(d, "evil.txt")));
        }
        finally { Directory.Delete(d, true); }
    }

    [Fact]
    public void Media_clock() => Assert.Equal(("0:07", "12:05", "1:02:03"), (MediaView.Clock(TimeSpan.FromSeconds(7)), MediaView.Clock(new TimeSpan(0, 12, 5)), MediaView.Clock(new TimeSpan(1, 2, 3))));
}
