using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Wander.Core;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

public class NaturalSortTests
{
    [Fact]
    public void Numbers_are_compared_by_value()
    {
        var names = new[] { "file10.txt", "file2.txt", "File1.txt", "file20.txt" };
        var sorted = names.OrderBy(n => n, Comparer<string>.Create(Sorting.NaturalCompare)).ToArray();
        Assert.Equal(new[] { "File1.txt", "file2.txt", "file10.txt", "file20.txt" }, sorted);
    }

    [Fact]
    public void Leading_zeros_do_not_change_order_of_values()
    {
        Assert.True(Sorting.NaturalCompare("a007", "a10") < 0);
        Assert.Equal(0, Sorting.NaturalCompare("ABC", "abc"));
    }

    [Fact]
    public void Folders_come_first_whatever_the_direction()
    {
        var dir = new FileItem("C:\\", "zzz", true);
        var file = new FileItem("C:\\", "aaa.txt", false);
        foreach (var desc in new[] { false, true })
            foreach (var col in new[] { "name", "date", "size", "type" })
                Assert.True(Sorting.Comparer(col, desc)(dir, file) < 0, $"{col} desc={desc}");
    }
}

public class PathUtilTests
{
    [Theory]
    [InlineData("CON")]
    [InlineData("nul.txt")]
    [InlineData("Com1")]
    [InlineData("LPT9.log")]
    [InlineData("fichier.")]
    [InlineData("fichier ")]
    [InlineData("a:b")]
    [InlineData("a*b")]
    [InlineData("a?b")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("..")]
    public void Invalid_names_are_refused(string name) => Assert.NotNull(PathUtil.ValidateName(name));

    [Theory]
    [InlineData("rapport été 2026.docx")]
    [InlineData("日本語のファイル.txt")]
    [InlineData("😀 emoji.png")]
    [InlineData("console.txt.bak")]
    [InlineData("com10")]
    [InlineData(".gitignore")]
    public void Valid_names_are_accepted(string name) => Assert.Null(PathUtil.ValidateName(name));

    [Fact]
    public void ToLong_prefixes_only_long_paths()
    {
        Assert.Equal(@"C:\a\b", PathUtil.ToLong(@"C:\a\b"));
        string longPath = @"C:\" + new string('x', 250);
        Assert.StartsWith(@"\\?\C:\", PathUtil.ToLong(longPath));
        Assert.StartsWith(@"\\?\UNC\srv\", PathUtil.ToLong(@"\\srv\share\" + new string('y', 250)));
    }

    [Fact]
    public void IsSubPath_does_not_confuse_siblings()
    {
        Assert.True(PathUtil.IsSubPath(@"C:\a", @"C:\a\b"));
        Assert.False(PathUtil.IsSubPath(@"C:\a", @"C:\ab"));
        Assert.False(PathUtil.IsSubPath(@"C:\a\b", @"C:\a"));
    }
}

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wander-tests-" + Guid.NewGuid().ToString("N").Substring(0, 8));
    public TempDir() => Directory.CreateDirectory(Path);
    public string Combine(params string[] p) => System.IO.Path.Combine(new[] { Path }.Concat(p).ToArray());
    public string Write(string rel, string content = "data")
    {
        string full = Combine(rel);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathUtil.ToLong(full))!);
        File.WriteAllText(PathUtil.ToLong(full), content);
        return full;
    }
    public void Dispose() { try { FileOperations.DeleteTree(Path); } catch { } }
}

public class FileOperationsTests
{
    private static OperationJob Run(OpKind kind, IEnumerable<string> src, string dest, Func<ConflictInfo, ConflictAnswer>? resolve = null)
    {
        var job = new OperationJob(kind, src, dest);
        if (resolve != null) job.ResolveConflict = i => Task.FromResult(resolve(i));
        FileOperations.Run(job);
        return job;
    }

    [Fact]
    public void Copy_file_keeps_source_and_content()
    {
        using var t = new TempDir();
        string a = t.Write("a/doc.txt", "hello");
        Directory.CreateDirectory(t.Combine("b"));
        var job = Run(OpKind.Copy, new[] { a }, t.Combine("b"));
        Assert.Equal(JobState.Done, job.State);
        Assert.Equal("hello", File.ReadAllText(t.Combine("b", "doc.txt")));
        Assert.True(File.Exists(a));
    }

    [Fact]
    public void Copy_into_same_folder_makes_a_copy_name_never_overwrites()
    {
        using var t = new TempDir();
        string a = t.Write("doc.txt", "one");
        var job = Run(OpKind.Copy, new[] { a }, t.Path);
        Assert.Equal(JobState.Done, job.State);
        Assert.Equal("one", File.ReadAllText(t.Combine("doc - Copy.txt")));
        Assert.Equal("one", File.ReadAllText(a));
    }

    [Fact]
    public void Conflict_replace_overwrites_and_leaves_no_temp_file()
    {
        using var t = new TempDir();
        string src = t.Write("a/f.txt", "NEW");
        t.Write("b/f.txt", "OLD");
        var job = Run(OpKind.Copy, new[] { src }, t.Combine("b"), _ => new ConflictAnswer(ConflictChoice.Replace, false));
        Assert.Equal(JobState.Done, job.State);
        Assert.Equal("NEW", File.ReadAllText(t.Combine("b", "f.txt")));
        Assert.Single(Directory.GetFiles(t.Combine("b")));
    }

    [Fact]
    public void Conflict_skip_keeps_destination()
    {
        using var t = new TempDir();
        string src = t.Write("a/f.txt", "NEW");
        t.Write("b/f.txt", "OLD");
        var job = Run(OpKind.Copy, new[] { src }, t.Combine("b"), _ => new ConflictAnswer(ConflictChoice.Skip, false));
        Assert.Equal("OLD", File.ReadAllText(t.Combine("b", "f.txt")));
        Assert.Equal(JobState.Done, job.State);
    }

    [Fact]
    public void Conflict_keep_both_renames_the_new_file()
    {
        using var t = new TempDir();
        string src = t.Write("a/f.txt", "NEW");
        t.Write("b/f.txt", "OLD");
        Run(OpKind.Copy, new[] { src }, t.Combine("b"), _ => new ConflictAnswer(ConflictChoice.KeepBoth, false));
        Assert.Equal("OLD", File.ReadAllText(t.Combine("b", "f.txt")));
        Assert.Equal("NEW", File.ReadAllText(t.Combine("b", "f (2).txt")));
    }

    [Fact]
    public void Apply_to_all_asks_only_once()
    {
        using var t = new TempDir();
        var srcs = new[] { t.Write("a/1.txt", "n1"), t.Write("a/2.txt", "n2"), t.Write("a/3.txt", "n3") };
        foreach (var n in new[] { "1", "2", "3" }) t.Write($"b/{n}.txt", "old");
        int asked = 0;
        Run(OpKind.Copy, srcs, t.Combine("b"), _ => { asked++; return new ConflictAnswer(ConflictChoice.Replace, true); });
        Assert.Equal(1, asked);
        Assert.Equal("n3", File.ReadAllText(t.Combine("b", "3.txt")));
    }

    [Fact]
    public void Cancel_in_conflict_stops_without_touching_destination()
    {
        using var t = new TempDir();
        string src = t.Write("a/f.txt", "NEW");
        t.Write("b/f.txt", "OLD");
        var job = Run(OpKind.Copy, new[] { src }, t.Combine("b"), _ => new ConflictAnswer(ConflictChoice.Cancel, false));
        Assert.Equal(JobState.Canceled, job.State);
        Assert.Equal("OLD", File.ReadAllText(t.Combine("b", "f.txt")));
    }

    [Fact]
    public void Move_same_volume_moves_and_removes_source()
    {
        using var t = new TempDir();
        string src = t.Write("a/f.txt", "x");
        Directory.CreateDirectory(t.Combine("b"));
        var job = Run(OpKind.Move, new[] { src }, t.Combine("b"));
        Assert.Equal(JobState.Done, job.State);
        Assert.False(File.Exists(src));
        Assert.True(File.Exists(t.Combine("b", "f.txt")));
        Assert.Single(job.Moved);
    }

    [Fact]
    public void Move_folder_merges_with_existing_folder_and_keeps_all_files()
    {
        using var t = new TempDir();
        t.Write("src/d/one.txt", "1"); t.Write("src/d/sub/two.txt", "2");
        t.Write("dst/d/three.txt", "3");
        var job = Run(OpKind.Move, new[] { t.Combine("src", "d") }, t.Combine("dst"));
        Assert.Equal(JobState.Done, job.State);
        Assert.True(File.Exists(t.Combine("dst", "d", "one.txt")));
        Assert.True(File.Exists(t.Combine("dst", "d", "sub", "two.txt")));
        Assert.True(File.Exists(t.Combine("dst", "d", "three.txt")));
        Assert.False(Directory.Exists(t.Combine("src", "d")));
    }

    [Fact]
    public void Copy_folder_into_itself_is_refused_and_nothing_is_created()
    {
        using var t = new TempDir();
        t.Write("d/f.txt", "x");
        var job = Run(OpKind.Copy, new[] { t.Combine("d") }, t.Combine("d", "inner"));
        Assert.NotEmpty(job.Errors);
        Assert.False(Directory.Exists(t.Combine("d", "inner", "d", "d")));
    }

    [Fact]
    public void Paths_longer_than_260_characters_are_supported()
    {
        using var t = new TempDir();
        string deep = string.Join("\\", Enumerable.Repeat(new string('d', 40), 8)); // ~330 characters
        string src = t.Write(deep + "\\long.txt", "deep");
        Assert.True(src.Length > 260);
        Directory.CreateDirectory(t.Combine("out"));
        var job = Run(OpKind.Copy, new[] { t.Combine(deep.Split('\\')[0]) }, t.Combine("out"));
        Assert.Equal(JobState.Done, job.State);
        Assert.Equal("deep", File.ReadAllText(PathUtil.ToLong(t.Combine("out", deep + "\\long.txt"))));
    }

    [Fact]
    public void Unicode_names_round_trip()
    {
        using var t = new TempDir();
        string name = "été 日本語 😀 ñ.txt";
        string src = t.Write("a/" + name, "ü");
        Directory.CreateDirectory(t.Combine("b"));
        Run(OpKind.Copy, new[] { src }, t.Combine("b"));
        Assert.Equal("ü", File.ReadAllText(t.Combine("b", name)));
    }

    [Fact]
    public void Delete_permanent_removes_read_only_files_and_folders()
    {
        using var t = new TempDir();
        string f = t.Write("d/ro.txt", "x");
        File.SetAttributes(f, FileAttributes.ReadOnly);
        var job = Run(OpKind.Delete, new[] { t.Combine("d") }, "");
        Assert.Equal(JobState.Done, job.State);
        Assert.False(Directory.Exists(t.Combine("d")));
    }

    [Fact]
    public void Cancelled_job_before_start_does_nothing()
    {
        using var t = new TempDir();
        string src = t.Write("a/f.txt", "x");
        Directory.CreateDirectory(t.Combine("b"));
        var job = new OperationJob(OpKind.Copy, new[] { src }, t.Combine("b"));
        job.Cancel();
        FileOperations.Run(job);
        Assert.Equal(JobState.Canceled, job.State);
        Assert.False(File.Exists(t.Combine("b", "f.txt")));
    }

    [Fact]
    public void Rename_refuses_reserved_names_and_existing_targets()
    {
        using var t = new TempDir();
        string a = t.Write("a.txt"); t.Write("b.txt");
        Assert.NotNull(FileOperations.Rename(a, "CON"));
        Assert.NotNull(FileOperations.Rename(a, "b.txt"));
        Assert.Null(FileOperations.Rename(a, "A.txt")); // case-only change
        Assert.Null(FileOperations.Rename(t.Combine("A.txt"), "c.txt"));
        Assert.True(File.Exists(t.Combine("c.txt")));
    }

    [Fact]
    public void New_folder_names_are_unique()
    {
        using var t = new TempDir();
        FileOperations.CreateFolder(t.Path, out var n1);
        FileOperations.CreateFolder(t.Path, out var n2);
        Assert.NotEqual(n1, n2);
        Assert.True(Directory.Exists(t.Combine(n2)));
    }
}

public class FolderReaderTests
{
    [Fact]
    public void Reads_files_and_folders_and_respects_hidden_flag()
    {
        using var t = new TempDir();
        t.Write("a.txt"); Directory.CreateDirectory(t.Combine("sub"));
        string h = t.Write("hidden.txt"); File.SetAttributes(h, FileAttributes.Hidden);
        IReadOnlyList<FileItem>? last = null;
        FolderReader.Read(t.Path, false, "name", false, default, (items, final) => { if (final) last = items; });
        Assert.Equal(new[] { "sub", "a.txt" }, last!.Select(i => i.Name).ToArray());
        FolderReader.Read(t.Path, true, "name", false, default, (items, final) => { if (final) last = items; });
        Assert.Equal(3, last!.Count);
    }

    [Fact]
    public void Cancellation_stops_reading()
    {
        using var t = new TempDir();
        for (int i = 0; i < 50; i++) t.Write($"f{i}.txt");
        var cts = new System.Threading.CancellationTokenSource(); cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => FolderReader.Read(t.Path, false, "name", false, cts.Token, (_, _) => { }));
    }

    [Fact]
    public void Missing_folder_throws()
    {
        Assert.ThrowsAny<IOException>(() => FolderReader.Read(@"C:\this\does\not\exist\wander", false, "name", false, default, (_, _) => { }));
    }
}

public class RunCommandTests
{
    private static readonly string Cwd = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    [Theory]
    [InlineData("https://example.com/a?b=1", RunKind.Url)]
    [InlineData("www.example.com", RunKind.Url)]
    [InlineData("ms-settings:display", RunKind.Shell)]
    [InlineData("shell:nonsense-place", RunKind.Unsupported)]
    [InlineData("mailto:a@b.fr", RunKind.Shell)]
    public void Schemes_are_recognised(string input, RunKind kind) => Assert.Equal(kind, RunCommand.Resolve(input, Cwd).Kind);

    [Fact]
    public void Drive_letter_is_a_folder_not_a_scheme()
    {
        var t = RunCommand.Resolve("C:", Cwd);
        Assert.Equal(RunKind.Folder, t.Kind);
        Assert.Equal(RunKind.Folder, RunCommand.Resolve(@"C:\Windows", Cwd).Kind);
    }

    [Fact]
    public void Environment_variables_are_expanded()
    {
        var t = RunCommand.Resolve("%SystemRoot%", Cwd);
        Assert.Equal(RunKind.Folder, t.Kind);
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.Windows), t.Target, ignoreCase: true);
    }

    [Fact]
    public void Program_and_arguments_are_split()
    {
        var t = RunCommand.Resolve("cmd /k dir", Cwd);
        Assert.Equal(RunKind.Program, t.Kind);
        Assert.Equal("cmd", t.Target.Contains('\\') ? System.IO.Path.GetFileNameWithoutExtension(t.Target) : t.Target, ignoreCase: true);
        Assert.Equal("/k dir", t.Args);
    }

    [Fact]
    public void Quoted_program_with_spaces_keeps_its_arguments()
    {
        var t = RunCommand.Resolve("\"C:\\Program Files\\x y\\app.exe\" -v --flag", Cwd);
        Assert.Equal(RunKind.Program, t.Kind);
        Assert.Equal(@"C:\Program Files\x y\app.exe", t.Target);
        Assert.Equal("-v --flag", t.Args);
    }

    [Fact]
    public void Existing_file_is_opened_with_its_default_app()
    {
        using var t = new TempDir();
        string f = t.Write("note.txt");
        var r = RunCommand.Resolve("\"" + f + "\"", Cwd);
        Assert.Equal(RunKind.File, r.Kind);
        Assert.Equal(f, r.Target);
    }

    [Fact]
    public void Relative_names_resolve_against_the_current_folder()
    {
        using var t = new TempDir();
        t.Write("sub/readme.md");
        Assert.Equal(RunKind.Folder, RunCommand.Resolve("sub", t.Path).Kind);
        Assert.Equal(RunKind.File, RunCommand.Resolve(@"sub\readme.md", t.Path).Kind);
    }

    [Fact]
    public void Empty_input_does_nothing() => Assert.Equal(RunKind.None, RunCommand.Resolve("   ", Cwd).Kind);

    [Fact]
    public void Unknown_program_is_reported_not_crashing()
    {
        var t = RunCommand.Resolve("wander-programme-qui-n-existe-pas", Cwd);
        Assert.Equal(RunKind.Program, t.Kind);
        string? err = RunCommand.Start(t, Cwd, false);
        Assert.NotNull(err);
    }

    [Fact]
    public void History_has_no_duplicates_and_is_capped()
    {
        Wander.Core.AppSettings.ReadOnly = true;
        Wander.Core.AppSettings.Current.RunHistory.Clear();
        for (int i = 0; i < 40; i++) RunCommand.Remember("cmd" + i);
        RunCommand.Remember("CMD39");
        var h = Wander.Core.AppSettings.Current.RunHistory;
        Assert.Equal(25, h.Count);
        Assert.Equal("CMD39", h[0]);
        Assert.Single(h, x => x.Equals("cmd39", StringComparison.OrdinalIgnoreCase));
    }
}

public class PaletteTests
{
    [Fact]
    public void Normalize_removes_accents_and_case() => Assert.Equal("elements caches", Wander.Views.CommandPalette.Normalize("Éléments Cachés"));
}

public class BulkRenameTests
{
    private static RenameEntry E(string name, bool dir = false) => new(@"C:\x", name, dir, new DateTime(2026, 3, 9));
    private static List<string> Names(IEnumerable<RenamePlan> p) => p.Select(x => x.NewName).ToList();

    [Fact]
    public void Find_replace_keeps_extension()
    {
        var plan = BulkRename.Plan(new[] { E("IMG_001.JPG"), E("IMG_002.JPG") }, new BulkRenameOptions { Find = "IMG", Replace = "Photo", ExtMode = "lower" }, false);
        Assert.Equal(new[] { "Photo_001.jpg", "Photo_002.jpg" }, Names(plan));
    }

    [Fact]
    public void Counter_mask_pads_and_steps()
    {
        var plan = BulkRename.Plan(new[] { E("a.txt"), E("b.txt"), E("c.txt") }, new BulkRenameOptions { Mask = "Doc_{n:3}", Start = 5, Step = 5 }, false);
        Assert.Equal(new[] { "Doc_005.txt", "Doc_010.txt", "Doc_015.txt" }, Names(plan));
    }

    [Fact]
    public void Mask_tokens_name_date_parent()
    {
        var plan = BulkRename.Plan(new[] { E("rapport.pdf") }, new BulkRenameOptions { Mask = "{parent}_{date}_{name}" }, false);
        Assert.Equal("x_2026-03-09_rapport.pdf", plan[0].NewName);
    }

    [Fact]
    public void Regex_with_groups_and_case_modes()
    {
        var plan = BulkRename.Plan(new[] { E("2026-03-09 compte rendu.txt") }, new BulkRenameOptions { Find = @"^(\d+)-(\d+)-(\d+)", Replace = "$3.$2.$1", UseRegex = true, CaseMode = "upper" }, false);
        Assert.Equal("09.03.2026 COMPTE RENDU.txt", plan[0].NewName);
    }

    [Fact]
    public void Literal_find_does_not_interpret_dollar_signs()
    {
        var plan = BulkRename.Plan(new[] { E("a-b.txt") }, new BulkRenameOptions { Find = "-", Replace = "$1" }, false);
        Assert.Equal("a$1b.txt", plan[0].NewName);
    }

    [Fact]
    public void Dotfiles_have_no_extension() =>
        Assert.Equal("Z.gitignore", BulkRename.Plan(new[] { E(".gitignore") }, new BulkRenameOptions { Prefix = "Z" }, false)[0].NewName);

    [Fact]
    public void Duplicates_and_invalid_names_are_reported()
    {
        var plan = BulkRename.Plan(new[] { E("a.txt"), E("b.txt") }, new BulkRenameOptions { Find = "[ab]", Replace = "x", UseRegex = true }, false);
        Assert.All(plan, p => Assert.NotNull(p.Problem));
        var bad = BulkRename.Plan(new[] { E("a.txt") }, new BulkRenameOptions { Replace = "", Find = "a", Suffix = "?" }, false);
        Assert.NotNull(bad[0].Problem);
        var rx = BulkRename.Plan(new[] { E("a.txt") }, new BulkRenameOptions { Find = "(", UseRegex = true }, false);
        Assert.Contains("regular expression", rx[0].Problem);
    }

    [Fact]
    public void Apply_handles_swaps_and_chains_and_undo_restores()
    {
        using var t = new TempDir();
        t.Write("a.txt", "A"); t.Write("b.txt", "B");
        var plan = new List<RenamePlan>
        {
            new(new RenameEntry(t.Path, "a.txt", false, default), "b.txt", null),
            new(new RenameEntry(t.Path, "b.txt", false, default), "a.txt", null),
        };
        var done = BulkRename.Apply(plan, out var err);
        Assert.Null(err);
        Assert.Equal(2, done.Count);
        Assert.Equal("B", File.ReadAllText(t.Combine("a.txt")));
        Assert.Equal("A", File.ReadAllText(t.Combine("b.txt")));
        var undo = new RenameUndo(done);
        Assert.Null(undo.Undo());
        Assert.Equal("A", File.ReadAllText(t.Combine("a.txt")));
        Assert.Null(undo.Redo());
        Assert.Equal("B", File.ReadAllText(t.Combine("a.txt")));
    }

    [Fact]
    public void Existing_file_blocks_rename_but_not_when_it_is_part_of_the_set()
    {
        using var t = new TempDir();
        t.Write("a.txt"); t.Write("b.txt"); t.Write("keep.txt");
        var e = new[] { new RenameEntry(t.Path, "a.txt", false, default) };
        Assert.NotNull(BulkRename.Plan(e, new BulkRenameOptions { Mask = "keep" })[0].Problem);
        Assert.Null(BulkRename.Plan(e, new BulkRenameOptions { Mask = "new" })[0].Problem);
    }
}

public class UndoTests
{
    [Fact]
    public void Move_undo_and_redo()
    {
        using var t = new TempDir();
        string a = t.Write("a/f.txt", "x");
        Directory.CreateDirectory(t.Combine("b"));
        var job = new OperationJob(OpKind.Move, new[] { a }, t.Combine("b"));
        FileOperations.Run(job);
        var undo = new MoveUndo(job.Moved.ToList());
        Assert.Null(undo.Undo());
        Assert.True(File.Exists(a));
        Assert.False(File.Exists(t.Combine("b", "f.txt")));
        Assert.Null(undo.Redo());
        Assert.True(File.Exists(t.Combine("b", "f.txt")));
    }

    [Fact]
    public void Move_undo_refuses_to_overwrite()
    {
        using var t = new TempDir();
        string a = t.Write("a/f.txt", "x");
        Directory.CreateDirectory(t.Combine("b"));
        var job = new OperationJob(OpKind.Move, new[] { a }, t.Combine("b"));
        FileOperations.Run(job);
        t.Write("a/f.txt", "other"); // the original location was occupied again
        Assert.NotNull(new MoveUndo(job.Moved.ToList()).Undo());
        Assert.Equal("other", File.ReadAllText(a));
    }

    [Fact]
    public void Stack_undo_redo_order_and_redo_cleared_by_new_action()
    {
        using var t = new TempDir();
        string f = t.Write("a.txt");
        var st = new UndoStack();
        var pair = (t.Combine("a.txt"), t.Combine("b.txt"));
        Assert.Null(FileOperations.Rename(f, "b.txt"));
        st.Push(new RenameUndo(new() { pair }));
        Assert.True(st.CanUndo); Assert.False(st.CanRedo);
        Assert.Null(st.Undo(out _));
        Assert.True(File.Exists(f)); Assert.True(st.CanRedo);
        st.Push(new RenameUndo(new() { (t.Combine("zz.txt"), t.Combine("yy.txt")) }));
        Assert.False(st.CanRedo);
        Assert.Equal("Nothing to redo.", st.Redo(out _));
    }

    [Fact]
    public void Recycle_then_restore_from_the_real_recycle_bin()
    {
        using var t = new TempDir();
        string f = t.Write("wander-undo-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt", "restore me");
        var job = new OperationJob(OpKind.Recycle, new[] { f });
        FileOperations.Run(job);
        Assert.False(File.Exists(f));
        var undo = new RecycleUndo(new() { f });
        Assert.Null(undo.Undo());
        Assert.True(File.Exists(f));
        Assert.Equal("restore me", File.ReadAllText(f));
        Assert.Null(undo.Redo());               // puts it back in the Recycle Bin
        Assert.False(File.Exists(f));
        Assert.Null(undo.Undo());               // and restores it: nothing is left in the user's Recycle Bin
        Assert.True(File.Exists(f));
    }

    [Fact]
    public void Create_undo_recycles_the_created_folder()
    {
        using var t = new TempDir();
        FileOperations.CreateFolder(t.Path, out var name);
        var undo = new CreateUndo("x", new() { t.Combine(name) }, null, true);
        Assert.Null(undo.Undo());
        Assert.False(Directory.Exists(t.Combine(name)));
        Assert.Null(undo.Redo());
        Assert.True(Directory.Exists(t.Combine(name)));
    }
}

public class SearchIndexTests
{
    [Theory]
    [InlineData("rapport.pdf", "*.pdf", true)]
    [InlineData("rapport.pdf", "rap*", true)]
    [InlineData("rapport.pdf", "r?pport*", true)]
    [InlineData("rapport.pdf", "*.doc", false)]
    [InlineData("a", "a*", true)]
    [InlineData("", "*", true)]
    public void Glob_matches(string text, string pattern, bool expected) => Assert.Equal(expected, SearchIndex.Glob(text, pattern));

    [Fact]
    public async Task Builds_searches_case_insensitively_and_returns_directories()
    {
        using var t = new TempDir();
        t.Write("docs/Rapport Final.PDF"); t.Write("docs/notes.txt"); t.Write("docs/deep/er/rapport-2.txt"); t.Write("root.txt");
        Directory.CreateDirectory(t.Combine("Rapports"));
        var idx = new SearchIndex(t.Path);
        await idx.BuildAsync(default);
        Assert.True(idx.Complete);
        var hits = idx.Search("rapport", 50, default);
        Assert.Equal(3, hits.Count);
        Assert.Contains(hits, h => h.Name == "Rapports" && h.IsDir);
        Assert.Contains(hits, h => h.Name == "Rapport Final.PDF" && h.Dir == t.Combine("docs") && h.Size > 0);
        Assert.Contains(hits, h => h.Name == "rapport-2.txt" && h.Dir == t.Combine("docs", "deep", "er"));
        Assert.Single(idx.Search("root", 10, default));
        Assert.Single(idx.Search("*.pdf", 10, default));
        Assert.Single(idx.Search("rapport final", 10, default));     // plusieurs mots : tous requis
        Assert.Empty(idx.Search("introuvable", 10, default));
    }

    [Fact]
    public async Task Does_not_follow_junctions_in_a_loop()
    {
        using var t = new TempDir();
        t.Write("a/f.txt");
        try { Directory.CreateSymbolicLink(t.Combine("a", "loop"), t.Path); } catch { return; } // no symbolic link permission: nothing to check
        var idx = new SearchIndex(t.Path);
        await idx.BuildAsync(default);
        Assert.Single(idx.Search("f.txt", 10, default));
    }

    [Fact]
    public async Task Search_100k_entries_is_fast()
    {
        using var t = new TempDir();
        for (int d = 0; d < 20; d++)
        {
            string dir = t.Combine("d" + d);
            Directory.CreateDirectory(dir);
            for (int i = 0; i < 2500; i++) File.WriteAllBytes(Path.Combine(dir, $"file-{d}-{i}.dat"), Array.Empty<byte>());
        }
        var idx = new SearchIndex(t.Path);
        await idx.BuildAsync(default);
        Assert.True(idx.Count >= 50_000);
        long best = long.MaxValue;
        for (int i = 0; i < 5; i++)      // the best of five: a busy PC is not a slow search
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.NotEmpty(idx.Search("file-7-12", 300, default));
            best = Math.Min(best, sw.ElapsedMilliseconds);
        }
        Assert.True(best < 200, $"{best} ms");
    }
}

[Collection("labels")]
public class LabelStoreTests
{
    [Fact]
    public void Set_get_move_and_persist()
    {
        string file = Path.Combine(Path.GetTempPath(), "wander-labels-" + Guid.NewGuid().ToString("N") + ".json");
        LabelStore.OverridePath = file; LabelStore.Reset();
        try
        {
            LabelStore.Set(new[] { @"C:\a\x.txt", @"C:\a\sub\y.txt" }, 3);
            Assert.Equal(3, LabelStore.Get(@"c:\A\X.TXT"));
            LabelStore.Move(@"C:\a", @"C:\b");
            Assert.Equal(0, LabelStore.Get(@"C:\a\x.txt"));
            Assert.Equal(3, LabelStore.Get(@"C:\b\sub\y.txt"));
            LabelStore.Reset();                       // re-read from disk
            Assert.Equal(3, LabelStore.Get(@"C:\b\x.txt"));
            LabelStore.Set(new[] { @"C:\b\x.txt" }, 0);
            Assert.Equal(0, LabelStore.Get(@"C:\b\x.txt"));
            LabelStore.Set(new[] { @"C:\b\x.txt" }, 99);
            Assert.Equal(LabelStore.Palette.Length - 1, LabelStore.Get(@"C:\b\x.txt"));
        }
        finally { LabelStore.OverridePath = null; LabelStore.Reset(); try { File.Delete(file); } catch { } }
    }
}

public class FolderSizeTests
{
    [Fact]
    public void Sums_files_recursively_and_uses_cache()
    {
        using var t = new TempDir();
        t.Write("a.txt", new string('x', 100)); t.Write("s/b.txt", new string('y', 50)); t.Write("s/t/c.txt", new string('z', 25));
        FolderSizes.Invalidate();
        Assert.Equal(175, FolderSizes.Compute(t.Path, default));
        File.WriteAllText(t.Combine("a.txt"), new string('x', 1000));
        Assert.Equal(175, FolderSizes.Compute(t.Path, default));       // cached
        FolderSizes.Invalidate();
        Assert.Equal(1075, FolderSizes.Compute(t.Path, default));
    }

    [Fact]
    public void Cancellation_is_honoured()
    {
        using var t = new TempDir();
        for (int i = 0; i < 3000; i++) File.WriteAllText(t.Combine($"f{i}.txt"), "x");
        FolderSizes.Invalidate();
        var cts = new System.Threading.CancellationTokenSource(); cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => FolderSizes.Compute(t.Path, cts.Token));
    }
}

public class DefaultHandlerTests : IDisposable
{
    private readonly string _root = @"Software\WanderTest-" + Guid.NewGuid().ToString("N");
    private DefaultHandler H() => new(_root + @"\Classes", _root + @"\Backup");
    public void Dispose() { try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(_root, false); } catch { } }

    private string? Default(string target)
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(_root + @"\Classes\" + target + @"\shell");
        return k?.GetValue(null) as string;
    }

    [Fact]
    public void Disable_removes_the_OneDrive_root_verbs_it_added_and_restores_the_others()
    {
        var reg = Microsoft.Win32.Registry.CurrentUser;
        string ours = _root + @"\Classes\CLSID\{11111111-1111-1111-1111-111111111111}\shell";
        string theirs = _root + @"\Classes\CLSID\{22222222-2222-2222-2222-222222222222}\shell";
        using (var k = reg.CreateSubKey(ours + @"\Wander\command")) k.SetValue(null, "\"Wander.exe\" \"C:\\OneDrive\"");
        using (var k = reg.CreateSubKey(ours)) k.SetValue(null, "Wander");
        using (var k = reg.CreateSubKey(theirs + @"\Wander\command")) k.SetValue(null, "\"Wander.exe\" \"C:\\Work\"");
        using (var k = reg.CreateSubKey(theirs + @"\other")) k.SetValue(null, "x");
        using (var k = reg.CreateSubKey(theirs)) k.SetValue(null, "Wander");
        using (var bk = reg.CreateSubKey(_root + @"\Backup"))
        {
            bk.SetValue("clsid.{11111111-1111-1111-1111-111111111111}", 1, Microsoft.Win32.RegistryValueKind.DWord);
            bk.SetValue("clsid.{22222222-2222-2222-2222-222222222222}", 2, Microsoft.Win32.RegistryValueKind.DWord);
            bk.SetValue("clsid.{22222222-2222-2222-2222-222222222222}.previous", "other");
        }
        Assert.True(H().Disable());
        using (var k = reg.OpenSubKey(ours)) Assert.Null(k);                       // created by Wander: removed
        using (var k = reg.OpenSubKey(theirs))
        {
            Assert.NotNull(k);                                                       // existed before: kept
            Assert.Equal("other", k!.GetValue(null));
            using var q = k.OpenSubKey("Wander"); Assert.Null(q);
        }
    }

    [Fact]
    public void RemoveOneDriveRootVerbs_takes_back_the_0_3_23_keys_and_leaves_the_handler_on()
    {
        var reg = Microsoft.Win32.Registry.CurrentUser;
        var h = H();
        Assert.True(h.Enable(@"C:\Wander\Wander.exe"));
        string ours = _root + @"\Classes\CLSID\{33333333-3333-3333-3333-333333333333}\shell";
        using (var k = reg.CreateSubKey(ours + @"\Wander\command")) k.SetValue(null, "\"Wander.exe\" \"C:\\OneDrive\"");
        using (var k = reg.CreateSubKey(ours)) k.SetValue(null, "Wander");
        using (var bk = reg.CreateSubKey(_root + @"\Backup")) bk.SetValue("clsid.{33333333-3333-3333-3333-333333333333}", 1, Microsoft.Win32.RegistryValueKind.DWord);
        h.RemoveOneDriveRootVerbs();
        using (var k = reg.OpenSubKey(ours)) Assert.Null(k);
        using (var bk = reg.OpenSubKey(_root + @"\Backup")) Assert.Null(bk!.GetValue("clsid.{33333333-3333-3333-3333-333333333333}"));
        Assert.True(h.IsEnabled());
    }

    [Fact]
    public void Enable_sends_the_open_and_explore_actions_to_Wander_and_disable_restores_them()
    {
        var reg = Microsoft.Win32.Registry.CurrentUser;
        // an "explore" command that was there before Wander must come back; "open" did not exist and must disappear
        using (var k = reg.CreateSubKey(_root + @"\Classes\Directory\shell\explore\command")) k.SetValue(null, "other.exe \"%1\"");
        var h = H();
        Assert.True(h.NamedVerbsNeedRepair(@"C:\Wander\Wander.exe"));
        Assert.True(h.Enable(@"C:\Wander\Wander.exe"));
        Assert.False(h.NamedVerbsNeedRepair(@"C:\Wander\Wander.exe"));
        foreach (var t in new[] { "Directory", "Drive" })
            foreach (var v in new[] { "open", "explore" })
                using (var c = reg.OpenSubKey($@"{_root}\Classes\{t}\shell\{v}\command"))
                    Assert.Equal(DefaultHandler.CommandFor(@"C:\Wander\Wander.exe"), c!.GetValue(null));
        Assert.True(h.Enable(@"C:\Wander\Wander.exe"));   // a second enable must not lose the backup
        Assert.True(h.Disable());
        using (var c = reg.OpenSubKey(_root + @"\Classes\Directory\shell\explore\command")) Assert.Equal("other.exe \"%1\"", c!.GetValue(null));
        using (var k = reg.OpenSubKey(_root + @"\Classes\Directory\shell\open")) Assert.Null(k);
        using (var k = reg.OpenSubKey(_root + @"\Classes\Drive\shell")) Assert.Null(k);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Recycle_Bin_opens_in_Wander_and_comes_back_on_disable(bool hadCommand)
    {
        var reg = Microsoft.Win32.Registry.CurrentUser;
        string id = _root + @"\Classes\CLSID\{645FF040-5081-101B-9F08-00AA002F954E}", cmd = id + @"\shell\open\command";
        if (hadCommand) using (var k = reg.CreateSubKey(cmd)) k.SetValue(null, "other.exe");
        var h = H();
        Assert.True(h.Enable(@"C:\Old\Wander.exe"));
        Assert.True(h.Enable(@"C:\Wander\Wander.exe"));
        using (var k = reg.OpenSubKey(cmd)) Assert.Equal("\"C:\\Wander\\Wander.exe\" shell:RecycleBinFolder", k!.GetValue(null));
        // an installation made before this version is completed at the next start
        reg.DeleteSubKeyTree(id);
        Assert.True(h.NamedVerbsNeedRepair(@"C:\Wander\Wander.exe"));
        Assert.True(h.Enable(@"C:\Wander\Wander.exe"));
        Assert.True(h.Disable());
        using (var k = reg.OpenSubKey(hadCommand ? cmd : id)) { if (!hadCommand) Assert.Null(k); }
    }

    [Fact]
    public void Folders_sort_by_their_computed_size()
    {
        FileItem Dir(string n, long s) => new("C:\\x", n, true) { FolderSize = s };
        var l = new List<FileItem> { Dir("a", 500), Dir("b", -1), Dir("c", 9000), Dir("d", 0), new("C:\\x", "f", false) { Size = 99999 }, Dir("e", 700) };
        Sorting.Sort(l, "size", true);
        Assert.Equal("c e a d b f", string.Join(" ", l.Select(i => i.Name)));
        Sorting.Sort(l, "size", false);
        Assert.Equal("b d a e c f", string.Join(" ", l.Select(i => i.Name)));
    }

    [Fact]
    public void Enable_then_disable_restores_the_previous_default_verb()
    {
        foreach (var t in new[] { "Directory", "Drive" })
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(_root + @"\Classes\" + t + @"\shell")) k.SetValue(null, "OriginalVerb");
        var h = H();
        Assert.False(h.IsEnabled());
        Assert.True(h.Enable(@"C:\Program Files\Wander\Wander.exe"));
        Assert.True(h.IsEnabled());
        Assert.Equal("\"C:\\Program Files\\Wander\\Wander.exe\" \"%1\"", h.RegisteredCommand());
        Assert.Equal("Wander", Default("Directory"));
        Assert.True(h.Enable(@"C:\Other\Wander.exe"));            // idempotent, does not lose the original backup
        Assert.True(h.Disable());
        Assert.False(h.IsEnabled());
        Assert.Equal("OriginalVerb", Default("Directory"));
        Assert.Equal("OriginalVerb", Default("Drive"));
        using var q = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(_root + @"\Classes\Directory\shell\Wander");
        Assert.Null(q);
        using var bk = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(_root + @"\Backup");
        Assert.Null(bk);
    }

    [Fact]
    public void Disable_without_previous_value_leaves_nothing_behind()
    {
        var h = H();
        Assert.True(h.Enable(@"C:\Wander.exe"));
        Assert.True(h.Disable());
        Assert.Null(Default("Directory"));
        using var shell = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(_root + @"\Classes\Directory\shell");
        Assert.Null(shell);
    }

    [Fact]
    public void Disable_does_not_overwrite_a_default_changed_by_someone_else()
    {
        var h = H();
        h.Enable(@"C:\Wander.exe");
        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(_root + @"\Classes\Directory\shell", true)!) k.SetValue(null, "SomeoneElse");
        h.Disable();
        Assert.Equal("SomeoneElse", Default("Directory"));
    }
}

[Collection("alone")]
public class SingleInstanceTests
{
    [Fact]
    public async Task Second_launch_sends_its_path_to_the_first()
    {
        SingleInstance.Id = "WanderTest." + Guid.NewGuid().ToString("N");
        var got = new TaskCompletionSource<string>();
        Assert.True(SingleInstance.TryBecomeFirst(null));
        SingleInstance.Listen(p => got.TrySetResult(p));
        await Task.Delay(300);
        Assert.False(SingleInstance.TryBecomeFirst(@"C:\Temp\test folder|file.txt"));
        Assert.Equal(@"C:\Temp\test folder|file.txt", await got.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}

public class StartPathTests
{
    [Theory]
    [InlineData(new[] { @"C:\dossier" }, @"C:\dossier")]
    [InlineData(new[] { "--secondary", "--theme", "dark", @"C:\x" }, @"C:\x")]
    [InlineData(new[] { "/e,", @"C:\a" }, @"C:\a")]
    [InlineData(new[] { @"/select,C:\a\b.txt" }, @"C:\a|b.txt")]
    [InlineData(new[] { "/select,", @"C:\a\b.txt" }, @"C:\a|b.txt")]
    [InlineData(new[] { "--startup" }, null)]
    [InlineData(new[] { "C:\"" }, @"C:\")]
    [InlineData(new[] { "D:" }, @"D:\")]
    public void Parses_explorer_style_arguments(string[] args, string? expected) => Assert.Equal(expected, Wander.App.ParseStartPath(args));
}

public class RunningProgramsTests
{
    [Fact]
    public void Finds_the_program_by_its_file_and_never_offers_to_close_Wander_itself()
    {
        string me = Environment.ProcessPath!;
        var found = Wander.Core.RunningPrograms.From(me);
        var mine = Assert.Single(found, r => r.Pid == Environment.ProcessId);
        Assert.False(mine.CanClose);
        Assert.True(Wander.Core.RunningPrograms.StillSame(mine));
        // the folder it runs from also finds it
        Assert.Contains(Wander.Core.RunningPrograms.From(System.IO.Path.GetDirectoryName(me)!), r => r.Pid == Environment.ProcessId);
    }

    [Fact]
    public void A_copy_with_the_same_name_is_not_the_running_program()
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wander-rp-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            string copy = System.IO.Path.Combine(dir, System.IO.Path.GetFileName(Environment.ProcessPath!));
            System.IO.File.Copy(Environment.ProcessPath!, copy);
            Assert.Empty(Wander.Core.RunningPrograms.From(copy));
            Assert.Empty(Wander.Core.RunningPrograms.From(dir));
        }
        finally { try { System.IO.Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Programs_of_Windows_are_never_closable()
    {
        string explorer = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Assert.All(Wander.Core.RunningPrograms.From(explorer), r => Assert.False(r.CanClose));
        Assert.NotNull(Wander.Core.RunningPrograms.WhyNotClosable(4, @"C:\anything.exe"));
    }
}

public class SearchReferenceTests
{
    [Fact]
    public void Search_finds_and_ranks_like_a_plain_scan()
    {
        var root = Path.Combine(Path.GetTempPath(), "wander-search-" + Guid.NewGuid().ToString("N"));
        try
        {
            var rnd = new Random(5);
            string[] parts = { "Report", "report", "été", "ETE", "a", "note_2", "(x)", "[y]", "data-final", "photo", new string('z', 90), "résumé", "#1", "img10", "img2", "in", "re" };
            string[] exts = { "", ".txt", ".TXT", ".jpg", ".png", ".log", ".tar.gz" };
            Directory.CreateDirectory(Path.Combine(root, "empty folder"));
            var dirs = new List<string> { root };
            for (int i = 0; i < 40; i++)
            {
                var d = Path.Combine(dirs[rnd.Next(dirs.Count)], parts[rnd.Next(parts.Length - 3)] + " " + i);
                if (d.Length > 200) continue;
                Directory.CreateDirectory(d); dirs.Add(d);
            }
            // More than one block of the index (8192 names), so that blocks are merged.
            for (int i = 0; i < 9000; i++)
            {
                var name = parts[rnd.Next(parts.Length)] + (rnd.Next(2) == 0 ? " " : "_") + parts[rnd.Next(parts.Length)] + (rnd.Next(3) == 0 ? "" : " " + rnd.Next(50)) + exts[rnd.Next(exts.Length)];
                var f = Path.Combine(dirs[rnd.Next(dirs.Count)], name);
                if (f.Length < 250) File.WriteAllText(f, i % 7 == 0 ? "content" : "");
            }
            File.WriteAllText(Path.Combine(root, "report.txt"), "");
            var index = new SearchIndex(root);
            index.BuildAsync(default).Wait();

            var all = new DirectoryInfo(root).GetFileSystemInfos("*", SearchOption.AllDirectories);
            Assert.Equal(all.Length, index.Count);
            foreach (var text in new[] { "report", "re", "été", "ete", "REPORT img", "data-final", "(x)", "zzzz", "nothing here", "re*rt", "*.txt", "ph?to 1", "ext:png", "type:folder a", "size:>0 re", "report ext:gz", "\"report a\"" })
                foreach (int max in new[] { 1, 20, 100_000 })
                {
                    var q = SearchQuery.Parse(text);
                    var expected = all.Where(f =>
                    {
                        var n = SearchQuery.Fold(f.Name);
                        return q.Folded().Words.All(w => w.IndexOfAny(new[] { '*', '?' }) >= 0 ? SearchIndex.Glob(n, w) : n.Contains(w, StringComparison.Ordinal))
                            && q.Accepts(n, f is DirectoryInfo, f is FileInfo fi ? fi.Length : 0, f.LastWriteTime);
                    })
                    .OrderBy(f => Rank(SearchQuery.Fold(f.Name), q.Words.Count > 0 ? SearchQuery.Fold(q.Words[0]) : ""))
                    .ThenBy(f => Math.Min(f.Name.Length, 500))
                    .ThenBy(f => f.FullName.Count(c => c == '\\'))
                    .ThenBy(f => SearchQuery.Fold(f.Name), StringComparer.Ordinal)
                    .ThenBy(f => Path.GetDirectoryName(f.FullName), StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.Ordinal)
                    .Take(max).Select(f => f.FullName).ToList();
                    var got = index.Search(q, max, default).Select(h => Path.Combine(h.Dir, h.Name)).ToList();
                    Assert.True(expected.SequenceEqual(got), $"'{text}' max {max}: expected {expected.Count}, got {got.Count}, first {expected.FirstOrDefault()} / {got.FirstOrDefault()}");
                }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static int Rank(string name, string word)
    {
        if (word.Length == 0) return 3;
        if (name == word || (name.StartsWith(word, StringComparison.Ordinal) && name.LastIndexOf('.') == word.Length)) return 0;
        if (name.StartsWith(word, StringComparison.Ordinal)) return 1;
        for (int i = 1; i + word.Length <= name.Length; i++)
            if (!char.IsLetterOrDigit(name[i - 1]) && string.CompareOrdinal(name, i, word, 0, word.Length) == 0) return 2;
        return 3;
    }
}

public class SortingReferenceTests
{
    [Fact]
    public void Big_and_grouped_sorts_match_a_plain_sort()
    {
        var rnd = new Random(9);
        string[] parts = { "file", "File", "été", "a b", "(x)", "#", "Zed", new string('n', 80), "img" };
        string[] exts = { "", ".txt", ".JPG", ".jpg", ".log", ".tar.gz" };
        foreach (int count in new[] { 0, 1, 500, 70_001 })
        {
            var items = Enumerable.Range(0, count).Select(i =>
            {
                bool dir = rnd.Next(8) == 0;
                return new FileItem("C:\\x", parts[rnd.Next(parts.Length)] + " " + i + exts[rnd.Next(exts.Length)], dir)
                { Size = dir ? -1 : rnd.Next(4) == 0 ? 0 : rnd.Next(1, 3_000_000), Modified = DateTime.Now.AddDays(-rnd.Next(500)), Created = DateTime.Now.AddDays(-rnd.Next(500)) };
            }).ToList();
            foreach (var column in new[] { "name", "size", "date", "type" })
                foreach (var group in Grouping.Modes)
                    foreach (var descending in new[] { false, true })
                    {
                        var expected = new List<FileItem>(items);
                        expected.Sort(Sorting.Comparer(column, descending, group));
                        var got = new List<FileItem>(items);
                        Sorting.Sort(got, column, descending, group);
                        Assert.True(expected.SequenceEqual(got), $"{count} {column} {group} {descending}");
                    }
        }
    }
}
