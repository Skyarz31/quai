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
