using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Wander.Core;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

/// <summary>What 1.2.4 adds: a stricter administrator companion, unfinished copies, settings shared by two windows.</summary>
[Collection("companion")]
public class HardeningTests
{
    private static AdminRequest Ask(string kind, string path, string dest = "") => new() { Kind = kind, Paths = { path }, Dest = dest, Name = "x" };
    private static string Windows => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    [Fact]
    public void The_checksum_is_the_one_of_zip()
    {
        Assert.Equal(0xCBF43926u, Crc32.Add(0, "123456789"u8));
        Assert.Equal(0xCBF43926u, Crc32.Add(Crc32.Add(0, "1234"u8), "56789"u8));
    }

    [Fact]
    public void The_companion_does_not_hand_out_protected_files()
    {
        using var t = new TempDir();
        Assert.NotNull(AdminCompanion.Refusal(Ask("copy", Path.Combine(Windows, @"System32\config\SAM"), t.Path)));
        Assert.NotNull(AdminCompanion.Refusal(Ask("copy", NoLossTests.Net(Path.Combine(Windows, @"System32\config\SAM")), t.Path)));
        Assert.Null(AdminCompanion.Refusal(Ask("copy", t.Write("a.txt", "a"), t.Path)));
    }

    [Fact]
    public void The_folders_of_a_request_cannot_be_swapped_while_it_runs()
    {
        using var t = new TempDir();
        string f = t.Write(@"a\b\f.txt", "x"), dest = Directory.CreateDirectory(t.Combine("dest")).FullName;
        var r = Ask("copy", f, dest);
        using (var held = new AdminCompanion.HeldFolders())
        {
            Assert.Null(held.Hold(r));
            Assert.ThrowsAny<IOException>(() => Directory.Move(t.Combine(@"a\b"), t.Combine(@"a\c")));
            Assert.ThrowsAny<IOException>(() => Directory.Move(t.Combine("a"), t.Combine("z")));
            Assert.ThrowsAny<IOException>(() => Directory.Delete(dest));
            Assert.True(AdminCompanion.Do(r).Ok);                   // and the work itself is not hindered
            Assert.True(AdminCompanion.Do(new AdminRequest { Kind = "move", Paths = { r.Paths[0] }, Dest = r.Dest, Replace = true }).Ok);
        }
        Assert.Equal("x", File.ReadAllText(Path.Combine(dest, "f.txt")));
        Directory.Move(t.Combine("a"), t.Combine("z"));            // free again
    }

    [Fact]
    public void A_request_through_a_link_names_its_real_place()
    {
        using var t = new TempDir();
        string real = Directory.CreateDirectory(t.Combine("real")).FullName, link = t.Combine("link");
        File.WriteAllText(Path.Combine(real, "f"), "x");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{real}\"") { UseShellExecute = false, CreateNoWindow = true })!) p.WaitForExit();
        var r = Ask("delete", Path.Combine(link, "f"));
        using (var held = new AdminCompanion.HeldFolders()) Assert.Null(held.Hold(r));
        Assert.EndsWith(@"\real\f", r.Paths[0]);
        // the content of a linked folder is not read with administrator rights
        Assert.False(AdminCompanion.Do(Ask("copy", link, Directory.CreateDirectory(t.Combine("d")).FullName)).Ok);
        Directory.Delete(link);
    }

    [Fact]
    public void The_user_is_asked_once_for_this_program_and_a_refusal_is_not_remembered()
    {
        int asked = 0; bool say = false;
        uint me = (uint)Environment.ProcessId;
        AdminCompanion.Confirm = (_, _) => { asked++; return say; };
        try
        {
            var r = Ask("delete", @"C:\x");
            Assert.False(AdminCompanion.Agreed(r, me));
            Assert.False(AdminCompanion.Agreed(r, me));
            say = true;
            Assert.True(AdminCompanion.Agreed(r, me));
            Assert.True(AdminCompanion.Agreed(r, me));
            Assert.Equal(3, asked);
            using var other = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c pause") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true })!;
            say = false;
            Assert.False(AdminCompanion.Agreed(r, (uint)other.Id));
            other.StandardInput.WriteLine(); other.WaitForExit(3000);
            Assert.False(AdminCompanion.Agreed(r, me));             // the refusal also ends the agreement
        }
        finally { AdminCompanion.Confirm = null; }
        Assert.False(AdminCompanion.Agreed(Ask("delete", @"C:\x"), me));       // nobody to ask: no
    }

    [Fact]
    public void The_program_that_runs_is_the_one_copied()
    {
        using var t = new TempDir();
        string copy = t.Combine("copy.exe");
        AdminCompanion.CopyRunningProgram(copy);
        Assert.Equal(File.ReadAllBytes(Environment.ProcessPath!), File.ReadAllBytes(copy));
    }

    [Fact]
    public void A_big_copy_takes_its_name_once_complete()
    {
        using var t = new TempDir();
        string src = t.Combine("film.mkv"), d = Directory.CreateDirectory(t.Combine("d")).FullName, dest = Path.Combine(d, "film.mkv");
        using (var f = File.Create(src)) { var b = new byte[1 << 20]; new Random(1).NextBytes(b); for (int i = 0; i < 24; i++) f.Write(b); }
        var seen = new List<(string Name, bool Begun, bool There)>();
        var job = new OperationJob(OpKind.Copy, new[] { src }, d);
        job.Writing = (temp, begun) => seen.Add((temp, begun, File.Exists(dest)));
        FileOperations.Run(job);
        Assert.Equal(JobState.Done, job.State);
        Assert.Equal(new[] { true, false }, seen.Select(x => x.Begun));
        Assert.False(seen[0].There); Assert.True(seen[1].There);
        Assert.Single(Directory.GetFiles(d));
        Assert.Equal(File.ReadAllBytes(src), File.ReadAllBytes(dest));
        Assert.Equal((src, dest), job.CopiedFrom.Single());
    }

    [Fact]
    public void Only_unfinished_files_of_wander_are_removed_after_an_interruption()
    {
        using var t = new TempDir();
        string half = QueueJournal.TempFor(t.Combine("film.mkv")), mine = t.Write("mine.tmp", "x"), dir = t.Combine("queue");
        File.WriteAllText(half, "half");
        var j = new QueueJournal(dir);
        j.Add(new JournalEntry("1", "Copy", new() { "s" }, t.Path));
        j.Writing("1", half, true); j.Writing("1", mine, true);
        File.Move(Directory.GetFiles(dir).Single(), Path.Combine(dir, "999999.json"));      // as left by a program that is gone
        QueueJournal.RemoveUnfinished(new QueueJournal(dir, _ => false).Previous);
        Assert.False(File.Exists(half));
        Assert.True(File.Exists(mine));
        Assert.True(Path.GetFileName(QueueJournal.TempFor(@"C:\" + new string('n', 255))).Length <= 255);
    }

    [Fact]
    public void Two_windows_keep_the_settings_of_each_other()
    {
        static string Text(Action<AppSettings> change)
        {
            var s = new AppSettings { Left = 0, Top = 0, Favorites = new() { "A", "B" }, Tabs = new() { "T" } };
            s.FolderSorts["C:\\"] = "size";
            change(s);
            return System.Text.Json.JsonSerializer.Serialize(s, SettingsJson.Default.AppSettings);
        }
        var r = SettingsMerge.Merge(Text(_ => { }),
            Text(s => { s.Theme = "dark"; s.Favorites.Add("mine"); s.Tabs = new() { "M" }; s.FolderSorts["D:\\"] = "date"; }),
            Text(s => { s.ShowHidden = true; s.Favorites.Remove("A"); s.Favorites.Add("theirs"); s.Tabs = new() { "X" }; s.FolderSorts.Remove("C:\\"); s.FolderSorts["E:\\"] = "type"; }))!;
        Assert.Equal("dark", r.Theme);
        Assert.True(r.ShowHidden);
        Assert.Equal(new[] { "B", "mine", "theirs" }, r.Favorites);
        Assert.Equal(new[] { "M" }, r.Tabs);
        Assert.Equal(new[] { "D:\\", "E:\\" }, r.FolderSorts.Keys.OrderBy(k => k));
        Assert.Null(SettingsMerge.Merge(Text(_ => { }), Text(_ => { }), "{ damaged"));
    }
}
