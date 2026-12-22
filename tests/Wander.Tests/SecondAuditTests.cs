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

/// <summary>The rest of the audit of 1.2.2: archives, undo and redo. (Only what 1.2.3 also has, to compare with it.)</summary>
public class SecondAuditTests
{
    private static string Zip(TempDir t, params (string Name, string Text)[] files)
    {
        string zip = t.Combine("a.zip");
        using var fs = File.Create(zip);
        using var za = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (var (name, text) in files)
        {
            using var w = new StreamWriter(za.CreateEntry(name, CompressionLevel.NoCompression).Open());
            w.Write(text);
        }
        return zip;
    }

    [Fact]
    public async Task A_damaged_file_of_an_archive_is_never_given_as_good()
    {
        using var t = new TempDir();
        string zip = Zip(t, ("good.txt", "all is well"), ("sub/bad.txt", "PAYLOAD-PAYLOAD"));
        var bytes = File.ReadAllBytes(zip);
        int at = Encoding.ASCII.GetString(bytes).IndexOf("PAYLOAD-PAYLOAD", StringComparison.Ordinal);
        bytes[at + 3] ^= 0x20;
        File.WriteAllBytes(zip, bytes);
        string d = await ShellExtras.UnzipAsync(zip);
        Assert.Equal("all is well", File.ReadAllText(Path.Combine(d, "good.txt")));
        Assert.False(File.Exists(Path.Combine(d, "sub", "bad.txt")));
    }

    [Fact]
    public async Task Files_of_a_downloaded_archive_keep_the_mark_of_the_internet()
    {
        using var t = new TempDir();
        string zip = Zip(t, ("setup.exe", "MZ"), ("doc/letter.docx", "x"));
        File.WriteAllText(zip + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
        string d = await ShellExtras.UnzipAsync(zip);
        foreach (var f in new[] { "setup.exe", @"doc\letter.docx" }) Assert.Contains("ZoneId=3", File.ReadAllText(Path.Combine(d, f) + ":Zone.Identifier"));
    }

    [Fact]
    public async Task An_archive_made_elsewhere_is_extracted_whole()
    {
        using var t = new TempDir();
        string d = await ShellExtras.UnzipAsync(Zip(t, ("Read.txt", "1"), ("read.txt", "2"), ("a:b.txt", "3"), ("nul.txt", "4"), ("empty/", "")));
        Assert.Equal(new[] { "1", "2", "3", "4" }, Directory.GetFiles(d).Select(File.ReadAllText).OrderBy(x => x));
        Assert.True(Directory.Exists(Path.Combine(d, "empty")));
    }

    [Fact]
    public async Task An_archive_never_writes_outside_its_folder()
    {
        using var t = new TempDir();
        string zip = Zip(t, ("../../evil.txt", "x"));
        await Assert.ThrowsAnyAsync<Exception>(() => ShellExtras.UnzipAsync(zip));
        Assert.Empty(Directory.GetFiles(t.Path, "evil.txt", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetDirectories(t.Path));
    }

    [Fact]
    public void Undoing_a_move_goes_on_past_an_item_that_cannot_come_back()
    {
        using var t = new TempDir();
        var moved = new List<(string, string)>();
        foreach (var n in new[] { "a", "b", "c" }) moved.Add((t.Combine("s\\" + n), t.Write("d/" + n, n)));
        Directory.CreateDirectory(t.Combine("s"));
        File.WriteAllText(t.Combine("s\\a"), "somebody else's");
        var stack = new UndoStack();
        stack.Push(new MoveUndo(moved));
        Assert.NotNull(stack.Undo(out _));
        Assert.Equal("b", File.ReadAllText(t.Combine("s\\b")));
        Assert.Equal("c", File.ReadAllText(t.Combine("s\\c")));
        File.Delete(t.Combine("s\\a"));
        Assert.Null(stack.Undo(out _));                         // the second try only has "a" left
        Assert.Equal("a", File.ReadAllText(t.Combine("s\\a")));
        Assert.Null(stack.Redo(out _));
        Assert.Equal(3, Directory.GetFiles(t.Combine("d")).Length);
    }

    [Fact]
    public void An_action_that_can_never_be_undone_does_not_block_the_older_ones()
    {
        using var t = new TempDir();
        var stack = new UndoStack();
        stack.Push(new MoveUndo(new() { (t.Combine("old"), t.Write("new", "kept")) }));
        stack.Push(new MoveUndo(new() { (t.Combine("x"), t.Combine("gone")) }));
        Assert.NotNull(stack.Undo(out _));
        Assert.NotNull(stack.Undo(out _));
        Assert.Null(stack.Undo(out _));
        Assert.Equal("kept", File.ReadAllText(t.Combine("old")));
    }

    [Fact]
    public void Redoing_a_new_file_brings_back_what_was_written_in_it()
    {
        using var t = new TempDir();
        string f = t.Write("note.txt", "an hour of work");
        var stack = new UndoStack();
        stack.Push(new CreateUndo("New file", new() { f }));
        Assert.Null(stack.Undo(out _));
        Assert.False(File.Exists(f));
        Assert.Null(stack.Redo(out _));
        Assert.Equal("an hour of work", File.ReadAllText(f));
    }

    [Fact]
    public void A_copied_folder_is_undone_and_redone_as_one()
    {
        using var t = new TempDir();
        t.Write("s/one.txt", "1"); t.Write("s/sub/two.txt", "2");
        string d = t.Combine("d");
        var made = new List<string> { d, Path.Combine(d, "sub"), Path.Combine(d, "one.txt"), Path.Combine(d, @"sub\two.txt") };
        t.Write("d/one.txt", "1"); t.Write("d/sub/two.txt", "2");
        var stack = new UndoStack();
        stack.Push(new CreateUndo("Copy", made, made.Select(m => (m.Replace(d, t.Combine("s")), m)).ToList()));
        Assert.Null(stack.Undo(out _));
        Assert.False(Directory.Exists(d));
        Assert.Null(stack.Redo(out _));
        Assert.Equal("2", File.ReadAllText(Path.Combine(d, @"sub\two.txt")));
        Assert.Equal(2, Directory.GetFiles(d, "*", SearchOption.AllDirectories).Length);
    }
}
