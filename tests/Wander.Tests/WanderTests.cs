using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Win32;
using Wander.Core;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

[Collection("companion")]
public sealed class WanderTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "wander-t-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly string _reg = @"Software\WanderTest-" + Guid.NewGuid().ToString("N");
    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(_reg, false); } catch { }
    }

    private string Big(int extra)
    {
        string f = Path.Combine(_dir, "big.bin");
        var b = new byte[(int)CopyPool.MediumFile + 1 + extra];
        new Random(5).NextBytes(b);
        File.WriteAllBytes(f, b);
        return f;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4_194_303)]
    public void A_big_file_is_copied_exactly_with_its_date_attributes_and_download_mark(int extra)
    {
        string src = Big(extra), dest = Path.Combine(_dir, "copy.bin");
        File.WriteAllText(src + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3");
        var date = new DateTime(2020, 5, 4, 3, 2, 1, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(src, date);
        File.SetAttributes(src, FileAttributes.ReadOnly | FileAttributes.Hidden);
        long total = 0;
        bool used = FastCopy.TryCopy(src, dest, new FileInfo(src).Length, default, () => { }, n => Interlocked.Add(ref total, n));
        if (!used) { Assert.False(File.Exists(dest)); FileOperations.CopyFile(new OperationJob(OpKind.Copy, new[] { src }, _dir), src, dest, false); }   // no SSD here
        else Assert.Equal(new FileInfo(src).Length, total);
        Assert.Equal(SHA256.HashData(File.ReadAllBytes(src)), SHA256.HashData(File.ReadAllBytes(dest)));
        Assert.Equal(date, File.GetLastWriteTimeUtc(dest));
        Assert.True(File.GetAttributes(dest).HasFlag(FileAttributes.ReadOnly | FileAttributes.Hidden));
        Assert.Contains("ZoneId=3", File.ReadAllText(dest + ":Zone.Identifier"));
        foreach (var f in new[] { src, dest }) File.SetAttributes(f, FileAttributes.Normal);
    }

    [Fact]
    public void A_cancelled_big_copy_leaves_nothing_behind_and_an_existing_file_is_never_touched()
    {
        string src = Big(0), dest = Path.Combine(_dir, "copy.bin");
        if (!FastCopy.IsSolidState(src)) return;
        using var cts = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => FastCopy.TryCopy(src, dest, new FileInfo(src).Length, cts.Token, () => { }, _ => cts.Cancel()));
        Assert.False(File.Exists(dest));
        File.WriteAllText(dest, "mine");
        Assert.ThrowsAny<IOException>(() => FastCopy.TryCopy(src, dest, new FileInfo(src).Length, default, () => { }, _ => { }));
        Assert.Equal("mine", File.ReadAllText(dest));
    }

    [Fact]
    public void Settings_of_Quai_are_copied_once_and_the_old_folder_stays()
    {
        string old = Path.Combine(_dir, "Quai"), now = Path.Combine(_dir, "Wander");
        Assert.False(FormerName.CopyData(old, now));                                  // never installed: nothing is created
        Assert.False(Directory.Exists(now));
        Directory.CreateDirectory(Path.Combine(old, "queue"));
        File.WriteAllText(Path.Combine(old, "settings.json"), "{\"QuaiFileDialogs\": false, \"Theme\": \"dark\"}");
        File.WriteAllText(Path.Combine(old, "queue", "a.json"), "1");
        Assert.True(FormerName.CopyData(old, now));
        Assert.Contains("\"WanderFileDialogs\": false", File.ReadAllText(Path.Combine(now, "settings.json")));
        Assert.True(File.Exists(Path.Combine(now, "queue", "a.json")) && File.Exists(Path.Combine(old, "settings.json")));
        File.WriteAllText(Path.Combine(now, "settings.json"), "{}");
        Assert.False(FormerName.CopyData(old, now));                                  // never over newer settings
        Assert.Equal("{}", File.ReadAllText(Path.Combine(now, "settings.json")));
    }

    [Fact]
    public void Folders_opened_by_Quai_are_handed_to_Wander_and_everything_comes_back_when_turned_off()
    {
        string classes = _reg + @"\Classes";
        using (var k = Registry.CurrentUser.CreateSubKey(classes + @"\Directory\shell")) k.SetValue(null, "before");
        var old = new DefaultHandler(classes, _reg + @"\OldBackup", "Quai");
        var now = new DefaultHandler(classes, _reg + @"\Backup");
        Assert.False(FormerName.TakeOverFolders(old, now, @"C:\W\Wander.exe"));
        Assert.True(old.Enable(@"C:\W\Quai.exe"));
        Assert.True(FormerName.TakeOverFolders(old, now, @"C:\W\Wander.exe"));
        Assert.True(now.IsEnabled());
        Assert.False(old.IsEnabled());
        Assert.False(now.NamedVerbsNeedRepair(@"C:\W\Wander.exe"));
        using (var k = Registry.CurrentUser.OpenSubKey(classes + @"\Directory\shell\Quai")) Assert.Null(k);
        Assert.True(now.Disable());
        using (var k = Registry.CurrentUser.OpenSubKey(classes + @"\Directory\shell")) Assert.Equal("before", k!.GetValue(null));
        using (var k = Registry.CurrentUser.OpenSubKey(classes + @"\CLSID\{52205fd8-5dfb-447d-801a-d0b52f2e83e1}")) Assert.Null(k);
    }

    [Fact]
    public void Win_E_opens_Wander_and_an_existing_command_comes_back()
    {
        string classes = _reg + @"\Classes", key = classes + @"\CLSID\{52205fd8-5dfb-447d-801a-d0b52f2e83e1}\shell\opennewwindow\command";
        using (var k = Registry.CurrentUser.CreateSubKey(key)) { k.SetValue(null, "other.exe"); k.SetValue("DelegateExecute", "{1}"); }
        var h = new DefaultHandler(classes, _reg + @"\Backup");
        Assert.True(h.Enable(@"C:\W\Wander.exe"));
        using (var k = Registry.CurrentUser.OpenSubKey(key)) { Assert.Equal("\"C:\\W\\Wander.exe\"", k!.GetValue(null)); Assert.Equal("", k.GetValue("DelegateExecute")); }
        Assert.True(h.Disable());
        using (var k = Registry.CurrentUser.OpenSubKey(key)) { Assert.Equal("other.exe", k!.GetValue(null)); Assert.Equal("{1}", k.GetValue("DelegateExecute")); }
    }

    [Fact]
    public void Releases_named_Quai_can_still_be_installed_and_the_new_name_wins()
    {
        static string Rel(string tag, params string[] names) => $"{{\"tag_name\":\"{tag}\",\"assets\":[{string.Join(",", names.Select(n => $"{{\"name\":\"{n}\",\"size\":9,\"browser_download_url\":\"https://github.com/Skyarz31/wander/releases/download/{tag}/{n}\"}}"))}]}}";
        var list = Updater.ParseReleases("[" + Rel("v0.3.36", "Quai.exe", "Quai-autonome.exe") + "," + Rel("v0.4.0", "Quai.exe", "Wander.exe") + "," + Rel("v0.4.1", "Wander.exe", "Quai.exe") + "]", "Wander.exe");
        Assert.EndsWith("v0.4.1/Wander.exe", list[0].AssetUrl);
        Assert.EndsWith("v0.4.0/Wander.exe", list[1].AssetUrl);
        Assert.EndsWith("v0.3.36/Quai.exe", list[2].AssetUrl);
    }

    // ------------------------------------------------------------------------------------------------ administrator companion

    private static AdminRequest Ask(string kind, string path, string dest = "", string name = "x") => new() { Kind = kind, Paths = { path }, Dest = dest, Name = name };

    [Fact]
    public void The_companion_refuses_windows_drives_profiles_startup_and_itself()
    {
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows), profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var p in new[] { win, Path.Combine(win, "System32", "drivers"), win + @"\..\Windows\System32", Path.GetPathRoot(win)!, profile, AdminCompanion.Exe, @"\\server\share\a", "relative.txt", @"C:\Users\a.txt:stream" })
            foreach (var kind in new[] { "delete", "recycle", "move", "rename" })
                Assert.NotNull(AdminCompanion.Refusal(Ask(kind, p, _dir)));
        string file = Path.Combine(_dir, "a.txt"); File.WriteAllText(file, "a");
        foreach (var dest in new[] { win, Path.Combine(win, "System32"), AdminCompanion.Folder, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup) })
        {
            Assert.NotNull(AdminCompanion.Refusal(Ask("copy", file, dest)));
            Assert.NotNull(AdminCompanion.Refusal(new AdminRequest { Kind = "folder", Dest = dest, Name = "x" }));
        }
        Assert.NotNull(AdminCompanion.Refusal(Ask("run", file)));
        Assert.NotNull(AdminCompanion.Refusal(Ask("rename", file, name: @"..\b")));
        Assert.NotNull(AdminCompanion.Refusal(new AdminRequest { Kind = "delete", Paths = { file }, Version = 99 }));
        Assert.Null(AdminCompanion.Refusal(Ask("delete", file)));
        Assert.Null(AdminCompanion.Refusal(Ask("copy", file, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))));
    }

    [Fact]
    public void The_companion_is_not_fooled_by_a_link_to_the_windows_folder()
    {
        string link = Path.Combine(_dir, "innocent"), win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{win}\"") { UseShellExecute = false, CreateNoWindow = true })!) p.WaitForExit();
        Assert.True(Directory.Exists(Path.Combine(link, "System32")));
        try
        {
            Assert.NotNull(AdminCompanion.Refusal(Ask("delete", Path.Combine(link, "System32"))));
            Assert.NotNull(AdminCompanion.Refusal(Ask("rename", Path.Combine(link, "System32", "notepad.exe"))));
            Assert.NotNull(AdminCompanion.Refusal(new AdminRequest { Kind = "file", Dest = link, Name = "x" }));
        }
        finally { Directory.Delete(link); }   // the link only
    }

    [Fact]
    public async System.Threading.Tasks.Task The_companion_does_what_is_asked_over_its_channel_and_never_replaces_without_agreement()
    {
        AdminCompanion.TestSuffix = ".unit" + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource();
        try
        {
            AdminCompanion.Serve("", stop.Token);
            string src = Directory.CreateDirectory(Path.Combine(_dir, "src")).FullName, dst = Directory.CreateDirectory(Path.Combine(_dir, "dst")).FullName;
            File.WriteAllText(Path.Combine(src, "a.txt"), "new"); File.WriteAllText(Path.Combine(dst, "a.txt"), "old");
            Assert.True((await AdminCompanion.AskAsync(Ask("copy", Path.Combine(src, "a.txt"), dst)))!.Ok);
            Assert.Equal("old", File.ReadAllText(Path.Combine(dst, "a.txt")));                      // kept: both are there
            Assert.Equal(2, Directory.GetFiles(dst).Length);
            var replace = Ask("copy", Path.Combine(src, "a.txt"), dst); replace.Replace = true;
            Assert.True((await AdminCompanion.AskAsync(replace))!.Ok);
            Assert.Equal("new", File.ReadAllText(Path.Combine(dst, "a.txt")));
            Assert.True((await AdminCompanion.AskAsync(Ask("rename", Path.Combine(dst, "a.txt"), name: "b.txt")))!.Ok);
            Assert.True((await AdminCompanion.AskAsync(new AdminRequest { Kind = "folder", Dest = dst, Name = "made" }))!.Ok);
            Assert.True((await AdminCompanion.AskAsync(Ask("delete", Path.Combine(dst, "b.txt"))))!.Ok);
            Assert.False(File.Exists(Path.Combine(dst, "b.txt")));
            Assert.True(Directory.Exists(Path.Combine(dst, "made")));
            var no = await AdminCompanion.AskAsync(Ask("delete", Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
            Assert.False(no!.Ok);
        }
        finally { stop.Cancel(); AdminCompanion.TestSuffix = ""; }
    }

    [Fact]
    public void ABigCopyIsIdenticalAndKeepsItsDateOnceOnTheDisk()
    {
        string dir = Directory.CreateTempSubdirectory("wander-map").FullName;
        try
        {
            string a = Path.Combine(dir, "a.bin"), b = Path.Combine(dir, "b.bin");
            var data = new byte[(70 << 20) + 12345]; new Random(5).NextBytes(data); File.WriteAllBytes(a, data);
            var date = new DateTime(2020, 2, 3, 4, 5, 6, DateTimeKind.Utc); File.SetLastWriteTimeUtc(a, date);
            Assert.True(FastCopy.IsInternalNtfs(a) || !FastCopy.IsSolidState(a));
            long told = 0;
            if (!FastCopy.TryCopy(a, b, data.Length, default, () => { }, n => Interlocked.Add(ref told, n))) return;   // a PC without such a drive
            Assert.Equal(data.Length, told);
            using (var h = File.OpenHandle(b, FileMode.Open, FileAccess.ReadWrite)) RandomAccess.FlushToDisk(h);
            Assert.Equal(date, File.GetLastWriteTimeUtc(b));
            Assert.True(File.ReadAllBytes(b).AsSpan().SequenceEqual(data));
            FileOperations.DeleteTree(b);
            Assert.False(File.Exists(b));
            File.WriteAllText(b, "the name is free at once");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ABinRecordIsReadBackAndARefusedRenameLeavesNothing()
    {
        string dir = Directory.CreateTempSubdirectory("wander-bin").FullName;
        try
        {
            string bin = Directory.CreateDirectory(Path.Combine(dir, "bin")).FullName, file = Path.Combine(dir, "été 1.txt");
            File.WriteAllText(file, "hello");
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) Assert.False(FastRecycle.Store(file, 5, bin));
            Assert.Empty(Directory.GetFileSystemEntries(bin)); Assert.True(File.Exists(file));

            Assert.True(FastRecycle.Store(file, 5, bin));
            Assert.False(File.Exists(file));
            string info = Assert.Single(Directory.GetFiles(bin, "$I*.txt")), data = info.Replace("$I", "$R");
            Assert.Equal("hello", File.ReadAllText(data));
            var r = RecycleBinStore.ReadRecord(info)!.Value;
            Assert.Equal((file, 5L), (r.Path, r.Size));
            Assert.InRange((DateTime.Now - r.Deleted).TotalSeconds, -5, 60);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_desktop_menu_only_takes_what_is_really_on_the_desktop()
    {
        string[] desks = { @"C:\Users\Ann\Desktop", @"C:\Users\Public\Desktop" };
        Assert.True(DesktopIcons.AllOnDesktop(new[] { @"C:\Users\Ann\Desktop\Game.lnk", @"c:\users\public\desktop\b.txt" }, desks));
        Assert.False(DesktopIcons.AllOnDesktop(new[] { @"C:\Users\Ann" }, desks));                                    // the icon of the user folder
        Assert.False(DesktopIcons.AllOnDesktop(new[] { @"C:\Users\Ann\Desktop\a.txt", @"C:\Users\Ann" }, desks));
        Assert.False(DesktopIcons.AllOnDesktop(new[] { "::{645FF040-5081-101B-9F08-00AA002F954E}" }, desks));       // the Recycle Bin
        Assert.False(DesktopIcons.AllOnDesktop(System.Array.Empty<string>(), desks));
        Assert.False(DesktopClicks.IsDrag(10, 10, 14, 7));
        Assert.True(DesktopClicks.IsDrag(10, 10, 10, 17));
    }

    [Fact]
    public void Only_Win_E_alone_is_taken_and_watching_can_stop_and_start_again()
    {
        Assert.True(WinEKey.IsWinE(true, false, false, false));
        Assert.False(WinEKey.IsWinE(false, false, false, false));
        Assert.False(WinEKey.IsWinE(true, true, false, false));
        Assert.False(WinEKey.IsWinE(true, false, true, false));
        Assert.False(WinEKey.IsWinE(true, false, false, true));
        for (int i = 0; i < 2; i++)
        {
            ExplorerCatcher.Start(); Assert.True(ExplorerCatcher.Running);
            ExplorerCatcher.Stop(); Assert.False(ExplorerCatcher.Running);
        }
    }

    [Fact]
    public void Every_launch_looks_for_the_open_window_under_the_same_name() =>
        Assert.Equal("Wander.78518892C5E7F006", SingleInstance.NameFor("Sample user"));   // a fixed value: it failed with a hash that changes in every process
}

/// <summary>Reading a tree with several threads: folder sizes, disk usage, the counts before a copy or a deletion.</summary>
public class TreeWalkTests
{
    /// <summary>300 folders, 1,500 files of different sizes, a path past 260 characters, and a junction to a folder outside (not counted, not followed).</summary>
    private static (long Bytes, int Files, int Folders) Build(string root, string outside)
    {
        long bytes = 0; int files = 0, folders = 0;
        Directory.CreateDirectory(outside); File.WriteAllText(Path.Combine(outside, "keep.txt"), "keep me");
        void Folder(string d, int depth)
        {
            Directory.CreateDirectory(PathUtil.ToLong(d)); folders++;
            for (int i = 0; i < 5; i++) { int n = (files * 37) % 900 + 1; File.WriteAllBytes(PathUtil.ToLong(Path.Combine(d, $"f{i}.bin")), new byte[n]); bytes += n; files++; }
            if (depth > 0) for (int i = 0; i < 6; i++) Folder(Path.Combine(d, "sub" + i), depth - 1);
        }
        Folder(root, 3);
        string deep = root;
        for (int i = 0; i < 6; i++) deep = Path.Combine(deep, new string((char)('a' + i), 60));
        for (string d = deep; d != root; d = Path.GetDirectoryName(d)!) folders++;
        Directory.CreateDirectory(@"\\?\" + deep); File.WriteAllBytes(@"\\?\" + Path.Combine(deep, "deep.bin"), new byte[1234]); bytes += 1234; files++;
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(root, "sub0", "link")}\" \"{outside}\"") { UseShellExecute = false, CreateNoWindow = true })!) p.WaitForExit();
        Assert.True(File.Exists(Path.Combine(root, "sub0", "link", "keep.txt")));
        return (bytes, files, folders);
    }

    [Fact]
    public void Sizes_and_counts_are_exact_and_links_are_not_followed()
    {
        using var t = new TempDir();
        string root = t.Combine("tree"), outside = t.Combine("outside");
        var (bytes, files, folders) = Build(root, outside);
        FolderSizes.Invalidate();
        Assert.Equal(bytes, FolderSizes.Compute(root, default));

        long last = 0;
        var usage = DiskUsage.Scan(root, default, n => Interlocked.Exchange(ref last, n));
        Assert.Equal((bytes, (long)files, (long)files, (long)files), (usage.Root.Size, usage.Root.Files, usage.Files, last));
        void Check(DuNode n)
        {
            Assert.Equal(n.OwnSize + n.Children.Sum(c => c.Size), n.Size);
            Assert.Equal(n.OwnFiles + n.Children.Sum(c => c.Files), n.Files);
            Assert.Equal(n.Children.OrderByDescending(c => c.Size).Select(c => c.Size), n.Children.Select(c => c.Size));
            foreach (var c in n.Children) { Assert.Same(n, c.Parent); Assert.Equal(Path.Combine(n.Path, c.Name), c.Path); Check(c); }
        }
        Check(usage.Root);

        // the totals of a copy, then the deletion: every item announced, read-only ones included, the target of the link untouched
        var job = new OperationJob(OpKind.Copy, new[] { root }, t.Combine("copy"));
        FileOperations.Run(job);
        Assert.Empty(job.Errors);
        Assert.Equal((bytes, bytes, files + folders + 1), (job.TotalBytes, job.DoneBytes, job.TotalItems));
        File.SetAttributes(Path.Combine(root, "sub1", "f0.bin"), FileAttributes.ReadOnly);
        int found = 0, deleted = 0;
        FileOperations.DeleteTree(root, default, n => found = n, () => Interlocked.Increment(ref deleted));
        Assert.Equal((files + folders + 1, files + folders + 1), (found, deleted));
        Assert.False(Directory.Exists(root));
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(outside, "keep.txt")));
    }

    [Fact]
    public void The_largest_files_are_found_wherever_they_are()
    {
        using var t = new TempDir();
        // more files than the list holds, the big one followed by middle ones in the same folder
        for (int i = 0; i < 230; i++) File.WriteAllBytes(t.Combine($"a{i:000}.bin"), new byte[10]);
        File.WriteAllBytes(t.Combine("b.bin"), new byte[9000]);
        for (int i = 0; i < 50; i++) File.WriteAllBytes(t.Combine($"c{i:00}.bin"), new byte[1000 + i]);
        var largest = DiskUsage.Scan(t.Path, default).Largest;
        Assert.Equal(DiskUsage.TopFiles, largest.Count);
        Assert.Equal(new long[] { 9000 }.Concat(Enumerable.Range(0, 50).Select(i => 1049L - i)), largest.Take(51).Select(f => f.Size));
        Assert.Equal(File.GetLastWriteTime(t.Combine("b.bin")), largest[0].Modified);
    }

    [Fact]
    public void A_canceled_count_deletes_nothing_and_an_error_reaches_the_caller()
    {
        using var t = new TempDir();
        string root = t.Combine("tree");
        var (_, files, _) = Build(root, t.Combine("outside"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => FileOperations.DeleteTree(root, cts.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => DiskUsage.Scan(root, cts.Token));
        Assert.Equal(files, DiskUsage.Scan(root, default).Files);

        // canceled, then failing, in the middle of the visit: no thread is left reading when the call returns
        int reading = 0, visited = 0;
        void Visit(int depth, Action<System.Collections.Generic.List<int>> add, Action act)
        {
            Interlocked.Increment(ref reading);
            try { if (Interlocked.Increment(ref visited) == 50) act(); Thread.Yield(); if (depth < 9) add(new System.Collections.Generic.List<int> { depth + 1, depth + 1 }); }
            finally { Interlocked.Decrement(ref reading); }
        }
        using var later = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => TreeWalk.Run<int>(0, (d, add) => Visit(d, add, later.Cancel), 8, later.Token));
        Assert.Equal(0, reading); Assert.InRange(visited, 50, 200);
        visited = 0;
        Assert.Throws<InvalidDataException>(() => TreeWalk.Run<int>(0, (d, add) => Visit(d, add, () => throw new InvalidDataException()), 8, default));
        Assert.Equal(0, reading);
        visited = 0;
        TreeWalk.Run<int>(0, (d, add) => Visit(d, add, () => { }), 8, default);
        Assert.Equal(1023, visited);
        Assert.Throws<DirectoryNotFoundException>(() => FolderSizes.Compute(t.Combine("missing"), default));
    }

    [Fact]
    public void Duplicates_are_grouped_the_same_with_several_threads()
    {
        using var t = new TempDir();
        for (int i = 0; i < 40; i++)
        {
            // same size and same first 64 KB for all; the end differs from one group of four to the next
            var data = new byte[200_000 + i % 2 * 1000]; data[^1] = (byte)(i / 4);
            t.Write($"d{i % 7}/x{i}.bin", ""); File.WriteAllBytes(t.Combine($"d{i % 7}", $"x{i}.bin"), data);
        }
        var scan = DiskUsage.Scan(t.Path, default);
        var steps = new System.Collections.Generic.List<int>();
        var groups = DiskUsage.FindDuplicates(scan, default, (done, all) => { steps.Add(done); Assert.Equal(2, all); });
        Assert.Equal(new[] { 1, 2 }, steps);
        Assert.Equal(20, groups.Count);
        Assert.All(groups, g => { Assert.Equal(2, g.Paths.Count); Assert.Equal(File.ReadAllBytes(g.Paths[0]), File.ReadAllBytes(g.Paths[1])); });
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => DiskUsage.FindDuplicates(scan, cts.Token));
    }

    [Fact]
    public void Verification_sees_one_changed_byte_anywhere_and_can_be_canceled()
    {
        using var t = new TempDir();
        var data = new byte[5_000_003]; new Random(3).NextBytes(data);
        string a = t.Combine("a.bin"), b = t.Combine("b.bin");
        File.WriteAllBytes(a, data); File.WriteAllBytes(b, data);
        var job = new OperationJob(OpKind.Copy, new[] { a }, t.Path);
        Assert.True(FileOperations.SameContent(job, a, b));
        foreach (int at in new[] { 0, (1 << 20) - 1, 1 << 20, 3_000_000, data.Length - 1 })
        {
            using (var f = File.OpenWrite(b)) { f.Position = at; f.WriteByte((byte)~data[at]); }
            Assert.False(FileOperations.SameContent(job, a, b));
            using (var f = File.OpenWrite(b)) { f.Position = at; f.WriteByte(data[at]); }
        }
        Assert.True(FileOperations.SameContent(job, a, b));
        File.WriteAllBytes(b, data[..^1]);
        Assert.False(FileOperations.SameContent(job, a, b));
        File.WriteAllBytes(a, Array.Empty<byte>()); File.WriteAllBytes(b, Array.Empty<byte>());
        Assert.True(FileOperations.SameContent(job, a, b));
        File.WriteAllBytes(a, data); File.WriteAllBytes(b, data);
        job.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => FileOperations.SameContent(job, a, b));
    }
}
