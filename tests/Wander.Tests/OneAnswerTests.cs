using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Wander.Core;
using Wander.Services;
using Wander.Views;
using Xunit;

namespace Wander.Tests;

public sealed class OneAnswerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("wander-one-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Theory]
    [InlineData(@"C:\T\Wander.exe.old", true)]
    [InlineData(@"C:\T\Quai-1.0.0.exe.old", true)]
    [InlineData(@"C:\T\Wander-autonome.exe.old3", true)]
    [InlineData(@"C:\T\Wander.exe", false)]
    [InlineData(@"C:\Program Files\Wander\Wander.exe", false)]
    [InlineData(@"C:\Wander.exe.old\Other.exe", false)]
    [InlineData(@"C:\T\Other.exe.old", false)]
    public void Only_programs_replaced_by_an_update_are_stopped(string exe, bool stopped) => Assert.Equal(stopped, Leftovers.IsReplaced(exe));

    [Fact]
    public void A_replaced_Wander_is_stopped_unless_it_still_works()
    {
        string ping = Path.Combine(Environment.SystemDirectory, "ping.exe"), queue = Path.Combine(_dir, "queue");
        Directory.CreateDirectory(queue);
        Process Run(string name)
        {
            string exe = Path.Combine(_dir, name);
            File.Copy(ping, exe);
            return Process.Start(new ProcessStartInfo(exe, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        }
        using var idle = Run("Wander-1.0.0.exe.old"); using var busy = Run("Wander-1.0.1.exe.old"); using var current = Run("Wander-current.exe");
        try
        {
            string note = Path.Combine(queue, busy.Id + ".json");
            File.WriteAllText(note, "[]");
            bool Mine(string exe) => exe.StartsWith(_dir, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(1, Leftovers.Stop(new[] { queue }, Mine));      // the one that copies is left for later
            Assert.True(idle.WaitForExit(5000));
            Assert.False(busy.HasExited);
            File.Delete(note);
            Assert.Equal(0, Leftovers.Stop(new[] { queue }, Mine));
            Assert.True(busy.WaitForExit(5000));
            Assert.False(current.HasExited);
        }
        finally { foreach (var p in new[] { idle, busy, current }) try { p.Kill(); p.WaitForExit(3000); } catch { } }
    }

    [Fact]
    public void Downloads_shows_the_latest_arrivals_first()
    {
        Assert.Equal(("date", true), FolderView.DefaultSort(Known.Downloads));
        Assert.Equal(("date", true), FolderView.DefaultSort(Known.Downloads + "\\"));
        Assert.Equal(("name", false), FolderView.DefaultSort(Known.Documents));
        Assert.Equal("date", FolderView.OrderOf(Known.Documents, "date"));
        Assert.Equal("size", FolderView.OrderOf(Known.Downloads, "size"));
        var day = new DateTime(2026, 1, 1);
        FileItem Item(string name, bool dir, int created, int modified) => new(@"C:\D", name, dir) { Created = day.AddDays(created), Modified = day.AddDays(modified) };
        var items = new List<FileItem> { Item("old folder", true, 1, 1), Item("extracted.txt", false, 9, 0), Item("again.zip", false, 0, 8), Item("new folder", true, 5, 5), Item("first.pdf", false, 3, 3) };
        Sorting.Sort(items, FolderView.OrderOf(Known.Downloads, "date"), true);
        Assert.Equal(new[] { "extracted.txt", "again.zip", "new folder", "first.pdf", "old folder" }, items.Select(i => i.Name));
    }

    [Fact]
    public void An_arrow_needs_a_folder_to_unfold()
    {
        File.WriteAllText(Path.Combine(_dir, "a.txt"), "");
        Assert.False(Sidebar.HasFolders(_dir, false));
        var h = Directory.CreateDirectory(Path.Combine(_dir, "hidden")); h.Attributes |= FileAttributes.Hidden;
        Assert.False(Sidebar.HasFolders(_dir, false));
        Assert.True(Sidebar.HasFolders(_dir, true));
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
        Assert.True(Sidebar.HasFolders(_dir, false));
        Assert.False(Sidebar.HasFolders(Path.Combine(_dir, "missing"), false));
    }

    [Fact]
    public void Replacing_by_a_rename_can_be_undone_and_redone()
    {
        string a = Path.Combine(_dir, "a.txt"), b = Path.Combine(_dir, "b.txt");
        File.WriteAllText(a, "mine"); File.WriteAllText(b, "existing");
        Assert.Null(ReplaceUndo.Replace(a, b));
        Assert.False(File.Exists(a)); Assert.Equal("mine", File.ReadAllText(b));
        var undo = new ReplaceUndo(a, b);
        Assert.Null(undo.Undo());
        Assert.Equal("mine", File.ReadAllText(a)); Assert.Equal("existing", File.ReadAllText(b));
        Assert.Null(undo.Redo());
        Assert.Equal("mine", File.ReadAllText(b));
        Assert.Null(undo.Undo());      // nothing is left in the user's Recycle Bin
        Assert.Equal("existing", File.ReadAllText(b));
    }

    [Fact]
    public void A_file_in_use_is_not_replaced()
    {
        string a = Path.Combine(_dir, "a.txt"), b = Path.Combine(_dir, "b.txt");
        File.WriteAllText(a, "mine"); File.WriteAllText(b, "existing");
        using (File.Open(b, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.NotNull(ReplaceUndo.Replace(a, b));
        Assert.Equal("mine", File.ReadAllText(a)); Assert.Equal("existing", File.ReadAllText(b));
    }
}
