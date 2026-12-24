using System.Runtime.InteropServices;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Wander.Core;
using Wander.Services;
using Wander.Views;
using Xunit;
using static Wander.Services.Loc;

namespace Wander.Tests;

public class LocalizationTests
{
    private static string SourceDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "Wander.sln"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src", "Wander");
    }

    private static Dictionary<string, string> French() =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(SourceDir(), "Locales", "fr.json")))!;

    private static string Unescape(string s) => s.Replace("\\\"", "\"").Replace("\\\\", "\\").Replace("\\n", "\n");

    /// <summary>Every English literal given to Tr(...), Plural(...) or Format.Count(...) in the source.</summary>
    private static HashSet<string> Keys()
    {
        var keys = new HashSet<string>();
        var lit = "\"((?:[^\"\\\\]|\\\\.)*)\"";
        var tr = new Regex(@"\b(?:Tr|TrLater)\(\s*" + lit);
        var plural = new Regex(@"\bPlural\([^,]+,\s*" + lit + @"\s*,\s*" + lit);
        var count = new Regex(@"Format\.Count\([^,]+,\s*" + lit + @"\s*,\s*" + lit);
        var palette = new Regex(@"\b[Cc]\(\s*" + lit + @"\s*,\s*" + lit);   // command palette: title, group
        foreach (var f in Directory.EnumerateFiles(SourceDir(), "*.cs", SearchOption.AllDirectories))
        {
            if (f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
            string s = File.ReadAllText(f);
            foreach (Match m in tr.Matches(s)) keys.Add(Unescape(m.Groups[1].Value));
            foreach (Match m in plural.Matches(s)) { keys.Add(Unescape(m.Groups[1].Value)); keys.Add(Unescape(m.Groups[2].Value)); }
            foreach (Match m in count.Matches(s)) { keys.Add(Unescape(m.Groups[1].Value)); keys.Add(Unescape(m.Groups[2].Value)); }
            foreach (Match m in palette.Matches(s)) { keys.Add(Unescape(m.Groups[1].Value)); keys.Add(Unescape(m.Groups[2].Value)); }
        }
        return keys;
    }

    private static int Placeholders(string s) => Regex.Matches(s, @"\{\d+").Select(m => m.Value).Distinct().Count();

    // Words that are the same in both languages need no entry.
    private static readonly HashSet<string> SameInFrench = new() { "Wander", "Orange", "Navigation", "Documents", "Dimensions", "Type", "Compact", "Auto", "Extension", "Pause", "OK", "archive", "h", "min", "s", "Vice City", "Windows", "Tools", "(None)", "Win+R", "Wander {0}", "Versions" };

    // Units, names and the like, written the same way in every language.
    private static readonly HashSet<string> SameEverywhere = new() { "Wander", "Wander {0}", "Windows", "Vice City", "OK", "Win+R", "B", "KB", "MB", "GB", "TB", "PB" };

    [Fact]
    public void Every_Tr_string_has_a_French_translation()
    {
        var fr = French();
        var missing = Keys().Where(k => k.Trim().Length > 0 && !fr.ContainsKey(k) && !SameInFrench.Contains(k) && !Regex.IsMatch(k, @"^[^A-Za-z]*$")).OrderBy(k => k).ToList();
        Assert.True(missing.Count == 0, "Missing French entries:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void French_entries_keep_the_same_placeholders()
    {
        var bad = French().Where(kv => Placeholders(kv.Key) != Placeholders(kv.Value) && !kv.Key.Contains("(s)") && !kv.Value.Contains("(s)")).Select(kv => kv.Key).ToList();
        Assert.True(bad.Count == 0, "Placeholder mismatch:\n" + string.Join("\n", bad));
    }

    [Fact]
    public void Every_language_has_a_file_with_matching_placeholders_and_known_keys()
    {
        var english = Keys();
        foreach (var (code, _) in Loc.Languages.Where(l => l.Code != "en"))
        {
            string file = Path.Combine(SourceDir(), "Locales", code + ".json");
            Assert.True(File.Exists(file), "Missing Locales/" + code + ".json");
            var table = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            Assert.NotEmpty(table);
            foreach (var (k, v) in table)
            {
                Assert.False(string.IsNullOrWhiteSpace(v), code + ": empty translation for " + k);
                if (!k.Contains("(s)") && !v.Contains("(s)")) Assert.True(Placeholders(k) == Placeholders(v), code + ": placeholders differ for " + k);
            }
            // No language may fall behind: everything Wander says is translated, units and names aside.
            if (code == "fr") continue;
            var missing = english.Where(k => k.Trim().Length > 0 && !table.ContainsKey(k) && !SameEverywhere.Contains(k) && !Regex.IsMatch(k, @"^[^A-Za-z]*$")).OrderBy(k => k).ToList();
            Assert.True(missing.Count == 0, code + " has no translation for:\n" + string.Join("\n", missing));
        }
    }

    [Fact]
    public void French_has_no_unused_entry()
    {
        var keys = Keys();
        var unused = French().Keys.Where(k => !keys.Contains(k)).OrderBy(k => k).ToList();
        // A few keys are built from enum names or tables rather than literals.
        var allowed = new HashSet<string> { "Recycle", "Delete", "Copy", "Move", "Resume", "Cancel", "Red", "Yellow", "Green", "Blue", "Purple", "Gray", "None", "Orange" };
        unused = unused.Where(k => !allowed.Contains(k)).ToList();
        Assert.True(unused.Count == 0, "Unused French entries (remove or use them):\n" + string.Join("\n", unused));
    }

    [Theory]
    [InlineData("auto", "fr-FR", "fr")]
    [InlineData("auto", "FR", "fr")]
    [InlineData("auto", "de-DE", "de")]
    [InlineData("auto", "pt-PT", "pt-BR")]
    [InlineData("auto", "zh-TW", "zh-Hant")]
    [InlineData("auto", "zh-CN", "zh-Hans")]
    [InlineData("auto", "zh-Hant-HK", "zh-Hant")]
    [InlineData("auto", "sv-SE", "en")]
    [InlineData("en", "fr-FR", "en")]
    [InlineData("ko", "en-US", "ko")]
    [InlineData("xx", "en-US", "en")]
    [InlineData("", "fr-FR", "fr")]
    public void Language_resolution(string setting, string system, string expected) => Assert.Equal(expected, Loc.Resolve(setting, system));

}

public class SearchQueryTests
{
    private static readonly DateTime Now = new(2026, 12, 17, 15, 0, 0);

    [Fact]
    public void Plain_words_are_kept_lowercase()
    {
        var q = SearchQuery.Parse("Holiday  Report");
        Assert.Equal(new[] { "holiday", "report" }, q.Words);
        Assert.False(q.HasFilters);
    }

    [Fact]
    public void Type_and_ext_filters()
    {
        var q = SearchQuery.Parse("type:image cat", Now);
        Assert.Contains("png", q.Extensions);
        Assert.True(q.FilesOnly);
        Assert.Equal(new[] { "cat" }, q.Words);
        Assert.True(q.Accepts("a.png", false, 10, Now));
        Assert.False(q.Accepts("a.txt", false, 10, Now));
        Assert.False(q.Accepts("photos", true, 0, Now));
        var e = SearchQuery.Parse("ext:.pdf,docx");
        Assert.True(e.Accepts("x.docx", false, 1, Now));
        Assert.True(SearchQuery.Parse("type:folder").Accepts("d", true, 0, Now));
    }

    [Theory]
    [InlineData("size:>10mb", 11L << 20, true)]
    [InlineData("size:>10mb", 9L << 20, false)]
    [InlineData("size:<1kb", 100, true)]
    [InlineData("size:<1kb", 5000, false)]
    [InlineData("size:1mb..5mb", 2L << 20, true)]
    [InlineData("size:1mb..5mb", 6L << 20, false)]
    public void Size_filters(string text, long size, bool accepted) => Assert.Equal(accepted, SearchQuery.Parse(text).Accepts("f.bin", false, size, Now));

    [Theory]
    [InlineData("date:today", "2026-12-17 08:00", true)]
    [InlineData("date:today", "2026-12-16 23:00", false)]
    [InlineData("date:yesterday", "2026-12-16 12:00", true)]
    [InlineData("date:week", "2026-12-12 12:00", true)]
    [InlineData("date:week", "2026-12-01 12:00", false)]
    [InlineData("date:2026", "2026-03-01 12:00", true)]
    [InlineData("date:2025", "2026-03-01 12:00", false)]
    [InlineData("date:>2026-12-01", "2026-12-10 00:00", true)]
    [InlineData("date:<2026-12-01", "2026-12-10 00:00", false)]
    public void Date_filters(string text, string when, bool accepted) =>
        Assert.Equal(accepted, SearchQuery.Parse(text, Now).Accepts("f.txt", false, 1, DateTime.Parse(when, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Content_filter_keeps_quoted_phrases()
    {
        Assert.Equal("two words", SearchQuery.Parse("content:\"two words\" notes").Content);
        Assert.Equal(new[] { "notes" }, SearchQuery.Parse("content:\"two words\" notes").Words);
        Assert.Equal(new[] { "my file" }, SearchQuery.Parse("\"my file\"").Words);
    }

    [Fact]
    public void An_invalid_filter_becomes_a_plain_word()
    {
        var q = SearchQuery.Parse("size:huge date:never");
        Assert.False(q.HasFilters);
        Assert.Equal(2, q.Words.Count);
    }

    [Theory]
    [InlineData("10mb", 10L << 20)]
    [InlineData("1,5 GB", 1610612736L)]
    [InlineData("2k", 2048)]
    [InlineData("500", 500)]
    public void Size_parsing(string text, long expected) { Assert.True(SearchQuery.TryParseSize(text, out long v)); Assert.Equal(expected, v); }
}

public class GroupingTests
{
    private static readonly DateTime Now = new(2026, 12, 17, 15, 0, 0); // a Thursday

    private static FileItem File(string name, long size = 1, DateTime? modified = null)
    {
        var f = new FileItem("C:\\x", name, false) { Size = size };
        if (modified != null) f.Modified = modified.Value;
        return f;
    }

    [Fact]
    public void By_type_puts_folders_first_then_extensions()
    {
        Assert.Equal(0, Grouping.Of(new FileItem("C:\\x", "d", true), "type", Now).Rank);
        Assert.Equal("PNG files", Grouping.Of(File("a.png"), "type", Now).Label);
        Assert.Equal("Files without extension", Grouping.Of(File("README"), "type", Now).Label);
    }

    [Theory]
    [InlineData(0, "Empty")]
    [InlineData(100, "Tiny (under 16 KB)")]
    [InlineData(100_000, "Small (under 1 MB)")]
    [InlineData(10L << 20, "Medium (under 128 MB)")]
    [InlineData(500L << 20, "Large (under 1 GB)")]
    [InlineData(5L << 30, "Huge (1 GB and more)")]
    public void By_size_buckets(long size, string label) => Assert.Equal(label, Grouping.Of(File("f", size), "size", Now).Label);

    [Theory]
    [InlineData("2026-12-17 09:00", "Today")]
    [InlineData("2026-12-16 09:00", "Yesterday")]
    [InlineData("2026-12-14 09:00", "Earlier this week")]
    [InlineData("2026-12-09 09:00", "Last week")]
    [InlineData("2026-12-01 09:00", "Earlier this month")]
    [InlineData("2026-11-20 09:00", "Last month")]
    [InlineData("2026-03-01 09:00", "Earlier this year")]
    [InlineData("2019-03-01 09:00", "A long time ago")]
    public void By_date_buckets(string when, string label) =>
        Assert.Equal(label, Grouping.Of(File("f", 1, DateTime.Parse(when, System.Globalization.CultureInfo.InvariantCulture)), "date", Now).Label);

    [Fact]
    public void No_grouping_yields_a_single_group()
    {
        Assert.False(Grouping.IsActive("none"));
        Assert.Equal(0, Grouping.Compare(File("a.txt"), File("b.png"), "none"));
    }
}

public class KeyMapTests
{
    [Theory]
    [InlineData("Ctrl+Shift+B", ModifierKeys.Control | ModifierKeys.Shift, Key.B)]
    [InlineData("alt+left", ModifierKeys.Alt, Key.Left)]
    [InlineData("F6", ModifierKeys.None, Key.F6)]
    [InlineData("Ctrl+1", ModifierKeys.Control, Key.D1)]
    public void Gestures_parse(string text, ModifierKeys mods, Key key)
    {
        Assert.True(KeyMap.TryParse(text, out var m, out var k));
        Assert.Equal(mods, m); Assert.Equal(key, k);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Banana+A")]
    [InlineData("Ctrl+NotAKey")]
    public void Bad_gestures_are_rejected(string text) => Assert.False(KeyMap.TryParse(text, out _, out _));

    [Fact]
    public void A_keys_file_maps_gestures_to_command_names()
    {
        using var t = new TempDir();
        string f = t.Write("keys.json", "{ \"Rename in bulk\": \"Ctrl+Shift+B\", \"broken\": \"???\" }");
        var map = KeyMap.Load(f);
        Assert.Equal(1, map.Count);
        Assert.True(map.TryMatch(ModifierKeys.Control | ModifierKeys.Shift, Key.B, out var cmd));
        Assert.Equal("Rename in bulk", cmd);
        Assert.False(map.TryMatch(ModifierKeys.Control, Key.B, out _));
    }
}

public class QueueJournalTests
{
    [Fact]
    public void Jobs_of_dead_processes_are_offered_and_live_ones_ignored()
    {
        using var t = new TempDir();
        string dir = t.Combine("queue");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "111.json"), "[{\"Id\":\"a\",\"Kind\":\"Copy\",\"Sources\":[\"C:\\\\x\"],\"DestDir\":\"D:\\\\y\"}]");
        File.WriteAllText(Path.Combine(dir, "222.json"), "[{\"Id\":\"b\",\"Kind\":\"Move\",\"Sources\":[\"C:\\\\z\"],\"DestDir\":\"D:\\\\y\"}]");
        var j = new QueueJournal(dir, pid => pid == 222);
        Assert.Single(j.Previous);
        Assert.Equal("a", j.Previous[0].Id);
        j.Reset();
        Assert.False(File.Exists(Path.Combine(dir, "111.json")));
        Assert.True(File.Exists(Path.Combine(dir, "222.json")));
    }

    [Fact]
    public void Added_jobs_are_written_and_removed_when_done()
    {
        using var t = new TempDir();
        var j = new QueueJournal(t.Path, _ => false);
        j.Add(new JournalEntry("1", "Copy", new List<string> { "C:\\a" }, "D:\\"));
        string mine = Path.Combine(t.Path, Environment.ProcessId + ".json");
        Assert.Contains("\"1\"", File.ReadAllText(mine));
        j.Remove("1");
        Assert.False(File.Exists(mine));   // nothing left to resume: the file goes away
    }

    [Fact]
    public void A_disabled_journal_writes_nothing()
    {
        using var t = new TempDir();
        var j = new QueueJournal(t.Combine("q"), _ => false) { Enabled = false };
        j.Add(new JournalEntry("1", "Copy", new List<string>(), ""));
        Assert.False(Directory.Exists(t.Combine("q")) && Directory.GetFiles(t.Combine("q")).Length > 0);
    }
}

public class DiskUsageTests
{
    [Fact]
    public void Sizes_are_summed_per_folder_and_largest_files_found()
    {
        using var t = new TempDir();
        t.Write("a/one.bin", new string('x', 1000));
        t.Write("a/two.bin", new string('x', 3000));
        t.Write("b/three.bin", new string('x', 500));
        var r = DiskUsage.Scan(t.Path, default);
        Assert.Equal(4500, r.Root.Size);
        Assert.Equal("two.bin", Path.GetFileName(r.Largest[0].Path));
        var a = r.Root.Children.Single(c => c.Name == "a");
        Assert.Equal(4000, a.Size);
    }

    [Fact]
    public void Duplicates_need_identical_content_not_just_size()
    {
        using var t = new TempDir();
        string big = new string('a', 100_000), other = new string('b', 100_000);
        t.Write("1/copy.txt", big); t.Write("2/copy.txt", big); t.Write("3/different.txt", other);
        t.Write("4/small.txt", "tiny"); t.Write("5/small.txt", "tiny");   // under the 64 KB threshold: ignored
        var groups = DiskUsage.FindDuplicates(DiskUsage.Scan(t.Path, default), default);
        Assert.Single(groups);
        Assert.Equal(2, groups[0].Paths.Count);
    }
}

public class SelectionAndHistoryTests
{
    [Fact]
    public void Glob_matches_whole_names()
    {
        // Callers lower-case both sides (see SelectByPattern), so the matcher itself is case-sensitive.
        Assert.True(SearchIndex.Glob("photo.jpg", "*.jpg"));
        Assert.True(SearchIndex.Glob("img_07.png", "img_??.png"));
        Assert.False(SearchIndex.Glob("photo.jpeg", "*.jpg"));
        Assert.False(SearchIndex.Glob("a.jpg.bak", "*.jpg"));
    }

    [Fact]
    public void Jump_walks_several_steps_through_the_history()
    {
        var tab = new TabState { Path = "C:\\a" };
        tab.Navigate("C:\\b"); tab.Navigate("C:\\c"); tab.Navigate("C:\\d");
        Assert.Equal("C:\\b", tab.Jump(true, 2));
        Assert.Equal("C:\\b", tab.Path);
        Assert.Equal("C:\\d", tab.Jump(false, 2));
        Assert.Null(tab.Jump(false, 1));
    }
}

public class VersionFormatTests
{
    [Theory]
    [InlineData(-1, "")]
    [InlineData(0, "0 B")]
    [InlineData(5, "5 B")]
    [InlineData(2048, "2 KB")]
    [InlineData(24L * 1024 * 1024, "24 MB")]
    public void Size_text(long bytes, string expected) { Loc.Init("en"); Assert.Equal(expected, Format.Size(bytes)); }

    [Theory]
    [InlineData(5, "5 s")]
    [InlineData(65, "1 min 05 s")]
    [InlineData(3700, "1 h 01 min")]
    public void Duration_text(double seconds, string expected) { Loc.Init("en"); Assert.Equal(expected, Format.Duration(seconds)); }
}

public class UpdaterTests
{
    [Fact]
    public void New_versions_are_looked_for_every_ten_minutes()
    {
        var now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(VersionsWindow.Due(0, now));                                    // never checked
        Assert.False(VersionsWindow.Due(now.AddMinutes(-5).Ticks, now));
        Assert.True(VersionsWindow.Due(now.AddMinutes(-10).Ticks, now));
        Assert.True(VersionsWindow.Due(now.AddDays(3).Ticks, now));                 // the clock was wrong, then set right
    }

    private const string Sums = "SHA256SUMS.txt";

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Dictionary<string, (HttpStatusCode Code, byte[] Body)> Routes { get; } = new();
        public List<string> Requests { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString();
            Requests.Add(url);
            if (!Routes.TryGetValue(url, out var r)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var resp = new HttpResponseMessage(r.Code) { Content = new ByteArrayContent(r.Body), RequestMessage = request };
            return Task.FromResult(resp);
        }
    }

    private static string Release(string tag, bool draft = false, bool pre = false, string assets = "", string body = "Notes") =>
        $"{{\"tag_name\":\"{tag}\",\"name\":\"{tag}\",\"draft\":{draft.ToString().ToLower()},\"prerelease\":{pre.ToString().ToLower()},\"published_at\":\"2026-12-01T10:00:00Z\",\"html_url\":\"https://github.com/Skyarz31/wander/releases/tag/{tag}\",\"body\":\"{body}\",\"assets\":[{assets}]}}";

    private static string Asset(string name, long size, string url, string? digest = null) =>
        $"{{\"name\":\"{name}\",\"size\":{size},\"browser_download_url\":\"{url}\"" + (digest != null ? $",\"digest\":\"sha256:{digest}\"" : "") + "}";

    [Fact]
    public void Releases_are_stable_only_sorted_newest_first()
    {
        string json = "[" + string.Join(",",
            Release("v0.2.0", assets: Asset("Wander.exe", 100, "https://github.com/Skyarz31/wander/releases/download/v0.2.0/Wander.exe")),
            Release("v0.10.0", assets: Asset("Wander.exe", 100, "https://github.com/Skyarz31/wander/releases/download/v0.10.0/Wander.exe")),
            Release("v0.9.0", pre: true), Release("v0.8.0", draft: true), Release("nightly"), Release("v0.3.0")) + "]";
        var list = Updater.ParseReleases(json, "Wander.exe");
        Assert.Equal(new[] { "0.10.0", "0.3.0", "0.2.0" }, list.Select(r => r.Version.ToString()));
        Assert.False(list[1].HasAsset);
        Assert.True(list[0].HasAsset);
        Assert.Equal(100, list[0].AssetSize);
    }

    [Fact]
    public void Assets_on_unknown_hosts_are_ignored_and_digest_is_read()
    {
        string json = "[" + Release("v1.0.0", assets: Asset("Wander.exe", 10, "https://evil.example.com/Wander.exe") + "," + Asset("Wander-autonome.exe", 10, "https://github.com/x/Wander-autonome.exe", "ABCD")) + "]";
        Assert.False(Updater.ParseReleases(json, "Wander.exe")[0].HasAsset);
        var r = Updater.ParseReleases(json, "Wander-autonome.exe")[0];
        Assert.True(r.HasAsset);
        Assert.Equal("abcd", r.AssetDigest);
    }

    [Theory]
    [InlineData("https://github.com/a/b", true)]
    [InlineData("https://api.github.com/repos/a/b/releases", true)]
    [InlineData("https://objects.githubusercontent.com/x", true)]
    [InlineData("https://release-assets.githubusercontent.com/x", true)]
    [InlineData("http://github.com/a/b", false)]
    [InlineData("https://github.com.evil.example/a", false)]
    [InlineData("https://example.com/github.com", false)]
    [InlineData("https://notgithubusercontent.com/x", false)]
    public void Host_allow_list(string url, bool ok) => Assert.Equal(ok, Updater.IsAllowedUrl(new Uri(url)));

    [Fact]
    public void Current_version_is_a_real_version() => Assert.True(Updater.Current > new Version(0, 2, 0));

    private static (Updater Updater, FakeHandler Handler, ReleaseInfo Release, byte[] Exe) Setup(Func<byte[], byte[]>? tamper = null, long? sizeOverride = null, bool withDigest = true)
    {
        // The test host's own Wander.dll is a genuine PE file whose product version is the current one.
        byte[] exe = File.ReadAllBytes(typeof(Updater).Assembly.Location);
        string hash = Convert.ToHexString(SHA256.HashData(exe)).ToLowerInvariant();
        string url = "https://github.com/Skyarz31/wander/releases/download/v9.9.9/Wander.exe";
        var h = new FakeHandler();
        h.Routes[url] = (HttpStatusCode.OK, tamper?.Invoke(exe) ?? exe);
        var rel = new ReleaseInfo(Updater.Current, "v" + Updater.Current, "x", DateTime.Now, "", "", url, sizeOverride ?? exe.Length, withDigest ? hash : null, withDigest ? null : "https://github.com/Skyarz31/wander/releases/download/v9.9.9/" + Sums, null);
        if (!withDigest) h.Routes[rel.ChecksumsUrl!] = (HttpStatusCode.OK, Encoding.UTF8.GetBytes($"{hash} *Wander.exe\n{new string('0', 64)} *Wander-autonome.exe\n"));
        return (new Updater(h), h, rel, exe);
    }

    [Fact]
    public async Task A_verified_download_is_written_next_to_the_target()
    {
        using var t = new TempDir();
        var (u, _, rel, exe) = Setup();
        var progress = new List<long>();
        string file = await u.DownloadAsync(rel, t.Combine("Wander.exe"), new Progress<(long, long)>(p => progress.Add(p.Item1)), default);
        Assert.Equal(exe.Length, new FileInfo(file).Length);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task The_checksum_can_come_from_SHA256SUMS()
    {
        using var t = new TempDir();
        var (u, _, rel, _) = Setup(withDigest: false);
        Assert.True(File.Exists(await u.DownloadAsync(rel, t.Combine("Wander.exe"), null, default)));
    }

    [Fact]
    public async Task A_corrupted_download_is_refused_and_leaves_nothing_behind()
    {
        using var t = new TempDir();
        var (u, _, rel, _) = Setup(tamper: b => { var c = (byte[])b.Clone(); c[c.Length / 2] ^= 0xFF; return c; });
        await Assert.ThrowsAsync<InvalidDataException>(() => u.DownloadAsync(rel, t.Combine("Wander.exe"), null, default));
        Assert.Empty(Directory.GetFiles(t.Path));
    }

    [Fact]
    public async Task A_size_different_from_the_published_one_is_refused()
    {
        using var t = new TempDir();
        var (u, _, rel, _) = Setup(sizeOverride: 12345);
        await Assert.ThrowsAsync<InvalidDataException>(() => u.DownloadAsync(rel, t.Combine("Wander.exe"), null, default));
        Assert.Empty(Directory.GetFiles(t.Path));
    }

    [Fact]
    public async Task A_release_without_any_checksum_cannot_be_installed()
    {
        using var t = new TempDir();
        var (u, _, rel, _) = Setup();
        rel = rel with { AssetDigest = null, ChecksumsUrl = null };
        await Assert.ThrowsAsync<InvalidDataException>(() => u.DownloadAsync(rel, t.Combine("Wander.exe"), null, default));
    }

    [Fact]
    public async Task A_program_reporting_another_version_is_refused()
    {
        using var t = new TempDir();
        var (u, _, rel, _) = Setup();
        rel = rel with { Version = new Version(9, 9, 9) };
        await Assert.ThrowsAsync<InvalidDataException>(() => u.DownloadAsync(rel, t.Combine("Wander.exe"), null, default));
        Assert.Empty(Directory.GetFiles(t.Path));
    }

    [Fact]
    public void A_text_file_is_not_a_program()
    {
        using var t = new TempDir();
        string f = t.Write("fake.exe", "not a program");
        Assert.Throws<InvalidDataException>(() => Updater.VerifyExecutable(f, Updater.Current));
    }

    [Fact]
    public async Task The_release_list_comes_from_the_api_and_notes_fall_back_to_English()
    {
        var h = new FakeHandler();
        string api = "https://api.github.com/repos/Skyarz31/wander/releases?per_page=100";
        string notesUrl = "https://github.com/Skyarz31/wander/releases/download/v1.0.0/release-notes.json";
        h.Routes[api] = (HttpStatusCode.OK, Encoding.UTF8.GetBytes("[" + Release("v1.0.0", assets: Asset("release-notes.json", 10, notesUrl), body: "English body") + "]"));
        h.Routes[notesUrl] = (HttpStatusCode.OK, Encoding.UTF8.GetBytes("{\"en\":\"English\",\"fr\":\"Français\"}"));
        var u = new Updater(h);
        var list = await u.ListReleasesAsync();
        Assert.Single(list);
        Assert.Equal("Français", await u.NotesAsync(list[0], "fr"));
        Assert.Equal("English body", await u.NotesAsync(list[0], "en"));
        Assert.Equal("English body", await u.NotesAsync(list[0], "de"));   // no German entry
    }

    [Fact]
    public async Task Rate_limits_and_missing_repositories_give_readable_errors()
    {
        var h = new FakeHandler();
        var u = new Updater(h);
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => u.ListReleasesAsync());
        Assert.Contains("404", ex.Message);
        Assert.Contains("private", ex.Message);
        h.Routes["https://api.github.com/repos/Skyarz31/wander/releases?per_page=100"] = (HttpStatusCode.Forbidden, Array.Empty<byte>());
        ex = await Assert.ThrowsAsync<InvalidDataException>(() => u.ListReleasesAsync());
        Assert.Contains("limiting", ex.Message);
    }

    [Fact]
    public void Install_swaps_the_files_and_cleanup_removes_the_old_one()
    {
        using var t = new TempDir();
        string exe = t.Write("Wander.exe", "old"), fresh = t.Write("Wander.exe.download", "new");
        Updater.Install(fresh, exe);
        Assert.Equal("new", File.ReadAllText(exe));
        Assert.Equal("old", File.ReadAllText(exe + ".old"));
        Updater.CleanupOld(exe);
        Assert.False(File.Exists(exe + ".old"));
    }

    [Fact]
    public void Install_puts_the_old_exe_back_when_the_swap_fails()
    {
        using var t = new TempDir();
        string exe = t.Write("Wander.exe", "old");
        Assert.ThrowsAny<Exception>(() => Updater.Install(t.Combine("missing.download"), exe));
        Assert.Equal("old", File.ReadAllText(exe));
    }

    [Fact]
    public void Writability_probe_leaves_no_trace()
    {
        using var t = new TempDir();
        Assert.True(Updater.CanWriteNextTo(t.Combine("Wander.exe")));
        Assert.Empty(Directory.GetFiles(t.Path));
        Assert.False(Updater.CanWriteNextTo(Path.Combine(t.Path, "no-such-folder", "Wander.exe")));
    }
}

public class ThroughputTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _out;
    public ThroughputTests(Xunit.Abstractions.ITestOutputHelper output) => _out = output;

    private static string MakeTree(TempDir t, string name, int folders, int filesPerFolder, int bytes)
    {
        string root = t.Combine(name);
        var payload = new byte[bytes];
        new Random(1).NextBytes(payload);
        for (int d = 0; d < folders; d++)
        {
            string dir = Path.Combine(root, "d" + d);
            Directory.CreateDirectory(dir);
            for (int f = 0; f < filesPerFolder; f++) File.WriteAllBytes(Path.Combine(dir, "f" + f + ".dat"), payload);
        }
        return root;
    }

    private static long Hash(string dir) =>
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) * 31 + Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Count();

    [Fact]
    public void Many_small_files_copy_move_and_delete_correctly_and_fast()
    {
        using var t = new TempDir();
        string src = MakeTree(t, "src", 100, 100, 3000);       // 10,000 files
        long expected = Hash(src);

        var copy = new OperationJob(OpKind.Copy, new[] { src }, t.Combine("out"));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        FileOperations.Run(copy);
        long copyMs = sw.ElapsedMilliseconds;
        Assert.Equal(JobState.Done, copy.State);
        Assert.Equal(expected, Hash(t.Combine("out", "src")));
        Assert.Equal(10_000 + 101, copy.DoneItems);

        string moveTo = t.Combine("moved"); 
        var move = new OperationJob(OpKind.Move, new[] { t.Combine("out", "src") }, moveTo);
        sw.Restart();
        FileOperations.Run(move);
        long moveMs = sw.ElapsedMilliseconds;
        Assert.Equal(JobState.Done, move.State);

        // Cross-volume style move is a copy then delete; here the same-volume rename path is used. Delete the original tree for real.
        var del = new OperationJob(OpKind.Delete, new[] { src }, "");
        sw.Restart();
        FileOperations.Run(del);
        long delMs = sw.ElapsedMilliseconds;
        Assert.Equal(JobState.Done, del.State);
        Assert.False(Directory.Exists(src));
        _out.WriteLine($"PERF copy 10k small files: {copyMs} ms · move (same volume): {moveMs} ms · delete: {delMs} ms");
    }

    [Fact]
    public void A_move_between_trees_that_cannot_be_renamed_keeps_every_file()
    {
        using var t = new TempDir();
        string src = MakeTree(t, "src", 20, 50, 1000);
        long expected = Hash(src);
        // Merge into an existing folder of the same name: forces file-by-file moves instead of a folder rename.
        Directory.CreateDirectory(t.Combine("dest", "src"));
        var job = new OperationJob(OpKind.Move, new[] { src }, t.Combine("dest"));
        FileOperations.Run(job);
        Assert.Equal(JobState.Done, job.State);
        Assert.Equal(expected, Hash(t.Combine("dest", "src")));
        Assert.False(Directory.Exists(src));
    }

    [Fact]
    public void Deleting_a_tree_with_read_only_files_and_nesting_works()
    {
        using var t = new TempDir();
        string root = MakeTree(t, "tree", 30, 30, 100);
        File.SetAttributes(Path.Combine(root, "d3", "f3.dat"), FileAttributes.ReadOnly);
        Directory.CreateDirectory(Path.Combine(root, "d1", "a", "b", "c"));
        File.WriteAllText(Path.Combine(root, "d1", "a", "b", "c", "deep.txt"), "x");
        FileOperations.DeleteTree(root);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async System.Threading.Tasks.Task Search_index_of_a_big_tree_builds_fast_and_finds_everything()
    {
        using var t = new TempDir();
        string root = MakeTree(t, "big", 200, 50, 10);        // 10,000 files in 200 folders
        File.WriteAllText(Path.Combine(root, "d7", "needle-file.txt"), "x");
        var idx = new SearchIndex(root);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await idx.BuildAsync(default);
        long build = sw.ElapsedMilliseconds;
        sw.Restart();
        var hits = idx.Search("needle", 10, default);
        long search = sw.ElapsedMilliseconds;
        Assert.Single(hits);
        Assert.Equal(10_000 + 200 + 1, idx.Count);
        _out.WriteLine($"PERF index 10k files: {build} ms · search: {search} ms");
    }
}

public class RealTreeIndexTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _out;
    public RealTreeIndexTests(Xunit.Abstractions.ITestOutputHelper output) => _out = output;

    /// <summary>Set WANDER_PERF_DIR to a big folder (for example C:\Windows) to time the index on real data; otherwise the test does nothing.</summary>
    [Fact]
    public async System.Threading.Tasks.Task Index_a_real_folder_when_asked()
    {
        string? dir = Environment.GetEnvironmentVariable("WANDER_PERF_DIR");
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
        var idx = new SearchIndex(dir);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await idx.BuildAsync(default);
        long build = sw.ElapsedMilliseconds;
        sw.Restart();
        var hits = idx.Search("dll", 50, default);
        _out.WriteLine($"PERF real index {dir}: {idx.Count:N0} entries in {build} ms · search 'dll': {sw.ElapsedMilliseconds} ms ({hits.Count} shown)");
    }
}

public class IndependenceTests
{
    [Fact]
    public void Wander_never_opens_a_file_window_of_Windows()
    {
        using var pe = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(typeof(Wander.App).Assembly.Location));
        var md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
        var used = md.TypeReferences.Select(h => md.GetTypeReference(h)).Select(t => md.GetString(t.Namespace) + "." + md.GetString(t.Name));
        Assert.DoesNotContain(used, n => n.StartsWith("Microsoft.Win32.") && n.EndsWith("Dialog") || n.StartsWith("System.Windows.Forms.") && n.EndsWith("Dialog"));
        var native = md.MethodDefinitions.Select(h => md.GetMethodDefinition(h).GetImport()).Where(i => !i.Name.IsNil).Select(i => md.GetString(i.Name));
        Assert.DoesNotContain(native, n => n is "SHOpenWithDialog" or "GetOpenFileNameW" or "GetSaveFileNameW" or "SHBrowseForFolderW");
    }

    [Fact]
    public void An_app_kept_for_a_type_opens_it_in_Wander()
    {
        var kept = Wander.Core.AppSettings.Current.OpenWith;
        string exe = Path.Combine(Environment.SystemDirectory, "notepad.exe"), file = @"C:\x\My File.ZZQ";
        var seen = new List<string>();
        try
        {
            Assert.False(OpenWithApps.LaunchKept(file));
            kept[".zzq"] = exe;
            var t = new Thread(() =>
            {
                OpenWithApps.LaunchHook = (a, p) => seen.Add(a.Id + "|" + p + "|" + a.IsDefault);
                seen.Add(OpenWithApps.LaunchKept(file).ToString());
                kept[".zzq"] = @"C:\gone\app.exe";      // removed from the PC: Windows decides again
                seen.Add(OpenWithApps.LaunchKept(file).ToString());
            });
            t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
            Assert.Equal(new[] { exe + "|" + file + "|True", "True", "False" }, seen);
        }
        finally { OpenWithApps.LaunchHook = null; kept.Remove(".zzq"); }
        Assert.False(OpenWithApps.CanKeep(".exe") || OpenWithApps.CanKeep(".lnk") || OpenWithApps.CanKeep(""));
    }

    private static byte[] Record(long version, string path, long size = 1234)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(version); w.Write(size); w.Write(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).ToFileTimeUtc());
        if (version == 2) { w.Write(path.Length + 1); w.Write(Encoding.Unicode.GetBytes(path + "\0")); }
        else { var b = new byte[520]; Encoding.Unicode.GetBytes(path + "\0").CopyTo(b, 0); w.Write(b); }
        return ms.ToArray();
    }

    [Theory]
    [InlineData(1L)]
    [InlineData(2L)]
    public void Recycle_Bin_records_are_read_in_both_formats(long version)
    {
        using var t = new TempDir();
        string info = Path.Combine(t.Path, "$IABC.txt");
        File.WriteAllBytes(info, Record(version, @"C:\Users\x\Documents\notes.txt"));
        var r = RecycleBinStore.ReadRecord(info);
        Assert.NotNull(r);
        Assert.Equal(@"C:\Users\x\Documents\notes.txt", r!.Value.Path);
        Assert.Equal(1234, r.Value.Size);
        Assert.Equal(2026, r.Value.Deleted.Year);
    }

    [Fact]
    public void Garbage_record_is_ignored()
    {
        using var t = new TempDir();
        string info = Path.Combine(t.Path, "$IBAD");
        File.WriteAllBytes(info, new byte[10]);
        Assert.Null(RecycleBinStore.ReadRecord(info));
        File.WriteAllBytes(info, Record(7, "x"));
        Assert.Null(RecycleBinStore.ReadRecord(info));
    }

    [Fact]
    public void Restore_puts_the_item_back_and_never_overwrites()
    {
        using var t = new TempDir();
        string bin = Path.Combine(t.Path, "bin"); Directory.CreateDirectory(bin);
        string original = Path.Combine(t.Path, "docs", "deep", "a.txt");   // the folder no longer exists: it is recreated
        File.WriteAllText(Path.Combine(bin, "$RAAA.txt"), "first");
        File.WriteAllBytes(Path.Combine(bin, "$IAAA.txt"), Record(2, original));
        var info = new BinInfo { Original = original, DataPath = Path.Combine(bin, "$RAAA.txt"), InfoPath = Path.Combine(bin, "$IAAA.txt") };
        Assert.Empty(RecycleBinStore.Restore(new[] { info }));
        Assert.Equal("first", File.ReadAllText(original));
        Assert.False(File.Exists(info.InfoPath));

        // same name deleted again, original now occupied: restored next to it, the existing file is untouched
        File.WriteAllText(Path.Combine(bin, "$RBBB.txt"), "second");
        File.WriteAllBytes(Path.Combine(bin, "$IBBB.txt"), Record(2, original));
        var again = new BinInfo { Original = original, DataPath = Path.Combine(bin, "$RBBB.txt"), InfoPath = Path.Combine(bin, "$IBBB.txt") };
        Assert.Empty(RecycleBinStore.Restore(new[] { again }));
        Assert.Equal("first", File.ReadAllText(original));
        Assert.Equal("second", File.ReadAllText(Path.Combine(Path.GetDirectoryName(original)!, "a (restored).txt")));
    }

    [Theory]
    [InlineData("::thispc", true)]
    [InlineData("::recyclebin", true)]
    [InlineData("::network", true)]
    [InlineData(@"\\server", true)]
    [InlineData(@"\\server\", true)]
    [InlineData(@"\\server\share", false)]
    [InlineData(@"\\server\share\dir", false)]
    [InlineData(@"C:\Windows", false)]
    [InlineData(@"\\?\C:\Windows", false)]
    public void Virtual_places_are_recognised(string path, bool expected) => Assert.Equal(expected, FolderReader.IsVirtual(path));

    [Fact]
    public void Windows_places_open_in_Wander_not_in_the_Explorer()
    {
        Assert.Equal(FolderReader.RecycleBin, ShellFolders.Resolve("shell:RecycleBinFolder"));
        Assert.Equal(FolderReader.Network, ShellFolders.Resolve("shell:NetworkPlacesFolder"));
        Assert.Equal(FolderReader.ThisPc, ShellFolders.Resolve("shell:MyComputerFolder"));
        string? startup = ShellFolders.Resolve("shell:startup");
        Assert.NotNull(startup);
        Assert.True(Directory.Exists(startup));
        Assert.Equal(RunKind.Folder, RunCommand.Resolve("shell:startup", @"C:\").Kind);
        Assert.Equal(RunKind.Folder, RunCommand.Resolve("shell:RecycleBinFolder", @"C:\").Kind);
        Assert.Equal(RunKind.Unsupported, RunCommand.Resolve("shell:::{26EE0668-A00A-44D7-9371-BEB064C98683}", @"C:\").Kind);
        Assert.Null(ShellFolders.Resolve("shell:definitely-not-a-place"));
    }

    [Fact]
    public void Recycle_Bin_columns_replace_the_date_columns_only_inside_the_bin()
    {
        var date = ColumnModel.Get("date"); var orig = ColumnModel.Get("orig");
        ColumnModel.SetBinMode(false);
        Assert.True(date.Shown); Assert.False(orig.Shown);
        ColumnModel.SetBinMode(true);
        try { Assert.False(date.Shown); Assert.True(orig.Shown); Assert.True(ColumnModel.Get("deleted").Shown); }
        finally { ColumnModel.SetBinMode(false); }
    }

    [Fact]
    public void Bin_items_sort_by_deletion_date()
    {
        FileItem Make(string n, int day) => new("C:\\x", n, false) { Bin = new BinInfo { Original = "C:\\x\\" + n, Deleted = new DateTime(2026, 1, day) } };
        var list = new List<FileItem> { Make("b", 3), Make("a", 1), Make("c", 2) };
        Sorting.Sort(list, "deleted", false);
        Assert.Equal(new[] { "a", "c", "b" }, list.Select(i => i.Name));
        Sorting.Sort(list, "deleted", true);
        Assert.Equal(new[] { "b", "c", "a" }, list.Select(i => i.Name));
    }

    [Fact]
    public void Real_Recycle_Bin_round_trip_without_the_Explorer()
    {
        if (RecycleBinStore.Folders().Count == 0) return;   // no Recycle Bin on this machine
        using var t = new TempDir();
        string file = Path.Combine(t.Path, "wander-bin-test-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(file, "bin test");
        // the same call the app uses when the user presses Delete
        var failed = Wander.Services.FileOperations.RecycleNow(new[] { file });
        Assert.Empty(failed);
        Assert.False(File.Exists(file));
        var item = RecycleBinStore.List().FirstOrDefault(i => string.Equals(i.Bin?.Original, file, StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(item);
        Assert.Equal(Path.GetFileName(file), item!.Name);
        Assert.Equal(8, item.Size);
        Assert.True(File.Exists(item.FullPath));
        Assert.Empty(RecycleBin.Restore(new[] { file }));   // the undo path
        Assert.Equal("bin test", File.ReadAllText(file));
        Assert.DoesNotContain(RecycleBinStore.List(), i => string.Equals(i.Bin?.Original, file, StringComparison.OrdinalIgnoreCase));
    }
}

public class CloudSyncTests
{
    // (attributes, is a placeholder, in sync, pin state, name) -> state; values read from real OneDrive items.
    [Theory]
    [InlineData(0x400020u, true, true, 0, "report.xlsx", CloudState.OnlineOnly)]   // file, cloud only (recall on data access)
    [InlineData(0x10u, true, true, 0, "Documents", CloudState.Synced)]             // folder in sync
    [InlineData(0x20u, true, true, 0, "photo.jpg", CloudState.Synced)]             // file in sync, on this device
    [InlineData(0x20u, true, true, 1, "kept.pdf", CloudState.Pinned)]              // always keep on this device
    [InlineData(0x20u, true, false, 0, "edited.txt", CloudState.Pending)]          // placeholder changed here, not uploaded yet
    [InlineData(0x20u, false, false, 0, "plain.txt", CloudState.Pending)]          // plain file in a synced folder
    [InlineData(0x180026u, false, false, 0, "desktop.ini", CloudState.None)]       // hidden/system file OneDrive ignores
    [InlineData(0x20u, false, false, 0, "~$lock.docx", CloudState.None)]           // Office lock file
    [InlineData(0x180020u, true, true, 3, "Coffre-fort.lnk", CloudState.None)]     // Personal Vault shortcut (excluded)
    public void ClassifiesLikeOneDrive(uint attrs, bool placeholder, bool inSync, int pin, string name, CloudState expected) =>
        Assert.Equal(expected, CloudSync.Classify(attrs, placeholder, inSync, pin, name));

    [Fact]
    public void FilesOutsideOneDriveHaveNoRoot() => Assert.Null(CloudSync.RootOf(System.IO.Path.GetTempPath()));

    [Fact]
    public void ReadsTheRealOneDriveFolderWithoutDownloading()
    {
        var root = CloudSync.Roots.FirstOrDefault();
        if (root == null) return;   // no OneDrive on this machine
        foreach (var e in System.IO.Directory.EnumerateFileSystemEntries(root).Take(5))
            Assert.True(Enum.IsDefined(CloudSync.Read(e)));
    }
}

public class FileProblemTests
{
    [Fact]
    public void A_file_held_open_is_explained_with_the_program_that_holds_it()
    {
        using var t = new TempDir();
        string f = t.Write("locked.txt", "x");
        using var hold = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None);
        var ex = Assert.ThrowsAny<IOException>(() => File.Delete(f));
        var p = FileProblem.Diagnose(f, ex);
        Assert.Contains("testhost", string.Join(",", p.UsedBy), StringComparison.OrdinalIgnoreCase);
        Assert.False(p.AdminMayHelp);
        Assert.Equal(32, FileProblem.ProbeDelete(f));
    }

    [Fact]
    public void A_folder_that_cannot_be_renamed_tells_which_program_uses_it()
    {
        using var t = new TempDir();
        string folder = t.Combine("project"), deep = Path.Combine(folder, "a", "b");
        Directory.CreateDirectory(deep);
        File.WriteAllText(Path.Combine(deep, "open.txt"), "x");
        Assert.Empty(RunningPrograms.Holders(folder));

        // a program that only works in a folder inside: nothing of it is open there, and it does not run from there
        using (var other = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 60 127.0.0.1")
            { WorkingDirectory = deep, CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
        {
            try
            {
                for (int i = 0; i < 2; i++) other.StandardOutput.ReadLine();   // it is well started: it has entered its folder
                Assert.NotNull(FileOperations.Rename(folder, "renamed"));
                Assert.True(FileOperations.Held);
                Assert.Contains(RunningPrograms.Holders(folder), r => r.Pid == other.Id && r.Name.Equals("ping.exe", StringComparison.OrdinalIgnoreCase));
                var ex = Assert.ThrowsAny<IOException>(() => Directory.Move(folder, t.Combine("moved")));
                Assert.Equal(5, FileProblem.Win32Code(ex));
                var p = FileProblem.Diagnose(folder, ex);
                Assert.Contains("ping.exe", p.UsedBy, StringComparer.OrdinalIgnoreCase);
                Assert.False(p.AdminMayHelp);
            }
            finally { other.Kill(); other.WaitForExit(); }
        }
        // a program that has a file open
        using (new FileStream(Path.Combine(deep, "open.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            Assert.NotNull(FileOperations.Rename(folder, "renamed"));
            Assert.Contains(RunningPrograms.Holders(folder), r => r.Pid == Environment.ProcessId && !r.CanClose);
        }
        Assert.Null(FileOperations.Rename(folder, "renamed"));
        Assert.False(FileOperations.Held);
    }

    [Fact]
    public void A_vanished_item_is_reported_as_gone()
    {
        using var t = new TempDir();
        var p = FileProblem.Diagnose(t.Combine("nothing.txt"), null);
        Assert.Equal(Tr("It no longer exists"), p.Reason);
    }

    [Fact]
    public void Access_denied_in_Windows_is_protected_and_never_offers_administrator()
    {
        var p = FileProblem.Diagnose(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe"), new UnauthorizedAccessException());
        Assert.Equal(Tr("Protected by Windows"), p.Reason);
        Assert.False(p.AdminMayHelp);
    }

    [Fact]
    public void Access_denied_elsewhere_offers_administrator_unless_already_elevated()
    {
        using var t = new TempDir();
        var p = FileProblem.Diagnose(t.Write("a.txt", "x"), new UnauthorizedAccessException());
        Assert.Equal(!FileProblem.IsElevated(), p.AdminMayHelp);
    }

    [Fact]
    public void Deleting_a_tree_goes_on_past_a_locked_file_and_reports_only_that_file()
    {
        using var t = new TempDir();
        string dir = t.Combine("tree"); Directory.CreateDirectory(Path.Combine(dir, "sub"));
        File.WriteAllText(Path.Combine(dir, "a.txt"), "a"); File.WriteAllText(Path.Combine(dir, "sub", "b.txt"), "b");
        string locked = Path.Combine(dir, "sub", "locked.txt"); File.WriteAllText(locked, "l");
        var failed = new List<string>();
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            FileOperations.DeleteTree(dir, default, null, null, (p, _) => { lock (failed) failed.Add(p); });
        Assert.Single(failed);
        Assert.EndsWith("locked.txt", failed[0]);
        Assert.False(File.Exists(Path.Combine(dir, "a.txt")));
        Assert.False(File.Exists(Path.Combine(dir, "sub", "b.txt")));
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Windows\System32\drivers\etc\hosts")]
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\System Volume Information")]
    public void The_administrator_helper_refuses_system_places(string path) => Assert.True(AdminOps.IsProtected(path));

    [Fact]
    public void The_administrator_helper_deletes_an_ordinary_file_in_a_temporary_folder()
    {
        using var t = new TempDir();
        Assert.False(AdminOps.IsProtected(t.Combine("leftover")));
        string f = t.Write("gone.txt", "x");
        Assert.Equal(0, AdminOps.Delete(new[] { f }));
        Assert.False(File.Exists(f));
    }
}

public class IconPrefetchTests
{
    [Fact]
    public void A_prefetched_icon_is_handed_over_once_then_read_again()
    {
        string dir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        IconCache.PrefetchPaths(new[] { dir });
        var first = IconCache.ForPath(dir);
        var second = IconCache.ForPath(dir);
        Assert.NotNull(first);
        Assert.True(first!.IsFrozen);
        Assert.NotNull(second);
        Assert.NotSame(first, second);
    }
}

public class CellTextTests
{
    [Fact]
    public void A_short_text_is_drawn_whole_and_a_long_one_ends_with_an_ellipsis_inside_its_cell()
    {
        var whole = Wander.Views.CellText.Layout("22-12-26 04:26", 200)!.Value;
        Assert.Equal(14, whole.Glyphs.Length);
        var cut = Wander.Views.CellText.Layout("Chrome HTML Document", 80)!.Value;
        Assert.True(cut.Width <= 80 && cut.Glyphs.Length < 20);
        Assert.Equal(cut.Width, cut.Widths.Sum(), 6);
    }

    [Theory]
    [InlineData("数据")]
    [InlineData("عربي")]
    [InlineData("🎉")]
    [InlineData("e\u0301")]
    public void Other_scripts_are_left_to_the_text_engine(string text) => Assert.Null(Wander.Views.CellText.Layout(text, 200));
}

public class BigCopyTests
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateFileW(string n, uint a, uint s, IntPtr x, uint d, uint f, IntPtr t);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    /// <summary>Everything through the disk, a part of it, nothing: with the source in memory or not, and a size that is a whole number of pieces or not.</summary>
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 12345, false)]
    [InlineData(0, 12345, true)]
    [InlineData(40, 12345, false)]
    [InlineData(40, 0, true)]
    [InlineData(4000, 4097, true)]
    [InlineData(4000, 4097, false)]
    [InlineData(0, 12345, true, true)]
    [InlineData(40, 12345, true, true)]
    [InlineData(4000, 0, true, true)]
    [InlineData(40, 4097, false, true)]
    public void Every_way_of_copying_a_big_file_gives_the_same_bytes(int roomMb, int extra, bool cold, bool hardDisk = false)
    {
        string dir = Directory.CreateTempSubdirectory("wander-big-").FullName;
        try
        {
            string a = Path.Combine(dir, "a.bin"), b = Path.Combine(dir, "b.bin");
            var data = new byte[(300 << 20) + extra];
            new Random(roomMb + extra).NextBytes(data);
            using (var w = new FileStream(a, FileMode.CreateNew)) { w.Write(data); w.Flush(true); }
            if (cold) CloseHandle(CreateFileW(a, 0x80000000, 1, IntPtr.Zero, 3, 0x20000000, IntPtr.Zero));     // Windows forgets its copy in memory
            FastCopy.RoomForTests = (long)roomMb << 20;
            FastCopy.HardDisksForTests = hardDisk;
            long told = 0;
            bool used;
            try { used = FastCopy.TryCopy(a, b, data.Length, default, () => { }, n => Interlocked.Add(ref told, n)); }
            finally { FastCopy.RoomForTests = null; FastCopy.HardDisksForTests = false; }
            if (!used) return;      // a PC without an internal NTFS drive
            Assert.Equal(data.Length, told);
            Assert.True(File.ReadAllBytes(b).AsSpan().SequenceEqual(data));
            CloseHandle(CreateFileW(b, 0x80000000, 7, IntPtr.Zero, 3, 0x20000000, IntPtr.Zero));
            Assert.True(File.ReadAllBytes(b).AsSpan().SequenceEqual(data));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>While Windows is still writing the copy, it can be renamed, opened by a program that shares nothing, changed and deleted.</summary>
    [Fact]
    public void A_copy_can_be_used_and_deleted_at_once()
    {
        string dir = Directory.CreateTempSubdirectory("wander-big-").FullName;
        try
        {
            string a = Path.Combine(dir, "a.bin"), b = Path.Combine(dir, "b.bin"), c = Path.Combine(dir, "c.bin");
            using (var w = new FileStream(a, FileMode.CreateNew)) { var part = new byte[1 << 20]; new Random(1).NextBytes(part); for (int i = 0; i < 900; i++) w.Write(part); }
            File.WriteAllText(b, "replaced");
            FileOperations.CopyFile(new OperationJob(OpKind.Copy, new[] { a }, dir), a, b, true);
            Assert.Equal(900 << 20, new FileInfo(b).Length);
            File.Move(b, c);
            using (var alone = new FileStream(c, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) alone.WriteByte(7);
            using (var add = new FileStream(c, FileMode.Append)) add.WriteByte(7);
            File.Delete(c);
            Assert.False(File.Exists(c));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class UpdateWhileOldOnesRunTests
{
    /// <summary>A Wander started before the last update still runs from Wander.exe.old: Windows lets nobody delete or replace that file.</summary>
    [Fact]
    public void An_update_installs_even_when_the_previous_exe_is_still_running()
    {
        string dir = Directory.CreateTempSubdirectory("wander-upd-").FullName;
        try
        {
            string exe = Path.Combine(dir, "Wander.exe");
            for (int round = 1; round <= 3; round++)
            {
                File.WriteAllText(exe, "current"); File.WriteAllText(exe + ".download", "new " + round);
                if (round == 1) File.WriteAllText(exe + ".old", "running");
                using var running = new FileStream(exe + ".old", FileMode.Open, FileAccess.Read, FileShare.Read);
                Updater.Install(exe + ".download", exe);
                Assert.Equal("new " + round, File.ReadAllText(exe));
            }
            Updater.CleanupOld(exe);
            Assert.Equal(new[] { exe }, Directory.GetFiles(dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}

/// <summary>Moves cut at every point by a power failure: whatever happens, one whole copy of the file is left, under its name.</summary>
public sealed class KeptOriginalTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("wander-kept-").FullName;
    private readonly List<string> _discarded = new(), _back = new();
    private readonly byte[] _data = new byte[3_000_001];
    private readonly DateTime _date = new(2021, 2, 3, 4, 5, 6, DateTimeKind.Utc);
    private string Original => Path.Combine(_dir, "from", "sub", "film.bin");
    private string Dest => Path.Combine(_dir, "to", "film.bin");
    private readonly Action<string> _discard = KeptOriginals.Discard;

    public KeptOriginalTests()
    {
        new Random(3).NextBytes(_data);
        foreach (var f in new[] { Original, Dest }) { Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllBytes(f, _data); File.SetLastWriteTimeUtc(f, _date); }
        KeptOriginals.DirForTests = Path.Combine(_dir, "notes");
        KeptOriginals.BootForTests = 1_000_000;
        KeptOriginals.Discard = p => { _discarded.Add(p); File.Delete(p); };
        KeptOriginals.PutBack += _back.Add;
        KeptOriginals.Enabled = true;
    }

    public void Dispose()
    {
        KeptOriginals.Enabled = false; KeptOriginals.PutBack -= _back.Add; KeptOriginals.Discard = _discard;
        KeptOriginals.DirForTests = null; KeptOriginals.BootForTests = null;
        foreach (var f in Directory.GetFiles(_dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_dir, true);
    }

    private string[] Hidden => Directory.GetFiles(_dir, "*.moving");
    private int Notes => KeptOriginals.Notes().Count;
    private bool Whole(string f) => File.Exists(f) && File.ReadAllBytes(f).AsSpan().SequenceEqual(_data);

    /// <summary>The state right after a power failure: the original is hidden and noted, and the PC has started again.</summary>
    private KeptOriginal Cut(bool hidden = true)
    {
        // held open so that the background cannot finish: that is the moment of the failure
        KeptOriginal k;
        using (new FileStream(Dest, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.True(KeptOriginals.Keep(Original, Dest, _dir));
            k = Assert.Single(KeptOriginals.Notes());
            KeptOriginals.Enabled = false;
        }
        // the background thread of this test is still alive: work on a second note about the same files, under another name
        var mine = k with { Id = "cut", Hidden = Path.Combine(_dir, "film.bin.wander-cut.moving") };
        for (int i = 0; i < 100 && Notes > 0; i++) Thread.Sleep(50);
        Assert.Empty(Hidden);      // finished by itself once the copy could be written
        File.WriteAllBytes(hidden ? mine.Hidden : Original, _data);
        File.SetLastWriteTimeUtc(hidden ? mine.Hidden : Original, _date);
        KeptOriginals.BootForTests = 9_000_000;
        return mine;
    }

    [Fact]
    public void The_original_goes_once_the_copy_is_on_the_disk_even_if_the_copy_was_renamed()
    {
        string other = Path.Combine(_dir, "to", "renamed.bin");
        using (var busy = new FileStream(Dest, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))      // nobody may write: the disk cannot be asked yet
        {
            Assert.True(KeptOriginals.Keep(Original, Dest, _dir));
            Assert.False(File.Exists(Original));
            Assert.True(File.GetAttributes(Assert.Single(Hidden)).HasFlag(FileAttributes.Hidden));
            Assert.Equal(1, Notes);
            File.Move(Dest, other);
            Thread.Sleep(300);
            Assert.Single(Hidden);
        }
        for (int i = 0; i < 100 && Notes > 0; i++) Thread.Sleep(100);
        Assert.Empty(Hidden); Assert.Equal(0, Notes); Assert.Empty(_back);
        Assert.True(Whole(other));
    }

    [Fact]
    public void Power_cut_with_the_copy_complete_the_move_is_finished()
    {
        KeptOriginals.ResumeOne(Cut());
        Assert.True(Whole(Dest)); Assert.Empty(Hidden); Assert.False(File.Exists(Original)); Assert.Empty(_back); Assert.Empty(_discarded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Power_cut_with_a_damaged_copy_the_original_comes_back(bool folderGone)
    {
        var k = Cut();
        using (var f = new FileStream(Dest, FileMode.Open)) { f.Position = 2_000_000; f.Write(new byte[1_000_001]); }     // what Windows had not written reads as zeros
        File.SetLastWriteTimeUtc(Dest, _date);
        if (folderGone) Directory.Delete(Path.Combine(_dir, "from"), true);
        KeptOriginals.ResumeOne(k);
        Assert.True(Whole(Original)); Assert.Empty(Hidden); Assert.Equal(new[] { Original }, _back); Assert.Equal(new[] { Dest }, _discarded);
        Assert.False(File.GetAttributes(Original).HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void Power_cut_with_the_copy_gone_the_original_comes_back()
    {
        var k = Cut();
        File.Delete(Dest);
        KeptOriginals.ResumeOne(k);
        Assert.True(Whole(Original)); Assert.Empty(Hidden); Assert.Empty(_discarded);
    }

    [Fact]
    public void Power_cut_and_a_copy_changed_by_someone_both_are_kept()
    {
        var k = Cut();
        File.WriteAllText(Dest, "changed by the user");
        KeptOriginals.ResumeOne(k);
        Assert.True(Whole(Original)); Assert.Equal("changed by the user", File.ReadAllText(Dest)); Assert.Empty(_discarded);
    }

    [Fact]
    public void Power_cut_just_before_the_original_is_hidden_nothing_is_lost()
    {
        var k = Cut(hidden: false);
        using (var f = new FileStream(Dest, FileMode.Open)) f.Write(new byte[500_000]);
        File.SetLastWriteTimeUtc(Dest, _date);
        KeptOriginals.ResumeOne(k);
        Assert.True(Whole(Original)); Assert.Equal(new[] { Dest }, _discarded);
    }

    [Fact]
    public void An_original_never_replaces_a_file_that_took_its_name()
    {
        var k = Cut();
        File.Delete(Dest);
        Directory.CreateDirectory(Path.GetDirectoryName(Original)!);
        File.WriteAllText(Original, "another file");
        KeptOriginals.ResumeOne(k);
        Assert.Equal("another file", File.ReadAllText(Original));
        Assert.True(Whole(Assert.Single(_back))); Assert.Empty(Hidden);
    }

    [Fact]
    public void A_missing_drive_or_an_original_in_use_changes_nothing()
    {
        var k = Cut();
        string free = Enumerable.Range('E', 22).Select(c => (char)c + @":\").First(d => !Directory.Exists(d));
        KeptOriginals.ResumeOne(k with { Dest = free + "film.bin" });
        Assert.Single(Hidden); Assert.True(Whole(Dest));
        KeptOriginals.Enabled = true;
        File.WriteAllBytes(Original, _data);
        using (new FileStream(Original, FileMode.Open, FileAccess.Read, FileShare.Read)) Assert.False(KeptOriginals.Keep(Original, Dest, _dir));
        Assert.True(Whole(Original)); Assert.Equal(0, Notes);
    }
}

/// <summary>Changes the language of the whole program: a sort by type running at that moment would see its group names change.</summary>
[Collection("alone")]
public class LanguageSwitchTests
{
    [Fact]
    public void Tr_falls_back_to_English_and_formats()
    {
        Loc.Init("en");
        Assert.Equal("Open", Tr("Open"));
        Assert.Equal("3 files in this folder", Tr("{0} files in this folder", 3));
        Loc.Init("fr");
        try
        {
            Assert.Equal("Annuler", Tr("Cancel"));
            Assert.Equal("Not translated yet", Tr("Not translated yet"));
            Assert.Equal("5 fichiers dans ce dossier", Tr("{0} files in this folder", 5));
            Assert.Equal("1 élément", Format.Count(1, "item", "items"));
        }
        finally { Loc.Init("en"); }
    }
}
