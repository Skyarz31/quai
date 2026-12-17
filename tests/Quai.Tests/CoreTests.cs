using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Quai.Core;
using Quai.Services;
using Xunit;

namespace Quai.Tests;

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
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "quai-tests-" + Guid.NewGuid().ToString("N").Substring(0, 8));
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
        Assert.Equal("one", File.ReadAllText(t.Combine("doc - Copie.txt")));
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
        string deep = string.Join("\\", Enumerable.Repeat(new string('d', 40), 8)); // ~330 caractères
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
        Assert.Null(FileOperations.Rename(a, "A.txt")); // changement de casse seul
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
        Assert.ThrowsAny<IOException>(() => FolderReader.Read(@"C:\this\does\not\exist\quai", false, "name", false, default, (_, _) => { }));
    }
}

public class RunCommandTests
{
    private static readonly string Cwd = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    [Theory]
    [InlineData("https://example.com/a?b=1", RunKind.Url)]
    [InlineData("www.example.com", RunKind.Url)]
    [InlineData("ms-settings:display", RunKind.Shell)]
    [InlineData("shell:startup", RunKind.Shell)]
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
        var t = RunCommand.Resolve("quai-programme-qui-n-existe-pas", Cwd);
        Assert.Equal(RunKind.Program, t.Kind);
        string? err = RunCommand.Start(t, Cwd, false);
        Assert.NotNull(err);
    }

    [Fact]
    public void History_has_no_duplicates_and_is_capped()
    {
        Quai.Core.AppSettings.ReadOnly = true;
        Quai.Core.AppSettings.Current.RunHistory.Clear();
        for (int i = 0; i < 40; i++) RunCommand.Remember("cmd" + i);
        RunCommand.Remember("CMD39");
        var h = Quai.Core.AppSettings.Current.RunHistory;
        Assert.Equal(25, h.Count);
        Assert.Equal("CMD39", h[0]);
        Assert.Single(h, x => x.Equals("cmd39", StringComparison.OrdinalIgnoreCase));
    }
}

public class PaletteTests
{
    [Fact]
    public void Normalize_removes_accents_and_case() => Assert.Equal("elements caches", Quai.Views.CommandPalette.Normalize("Éléments Cachés"));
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
        Assert.Contains("Expression", rx[0].Problem);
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
        t.Write("a/f.txt", "other"); // l'emplacement d'origine a été reoccupé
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
        Assert.Equal("Rien à rétablir.", st.Redo(out _));
    }

    [Fact]
    public void Recycle_then_restore_from_the_real_recycle_bin()
    {
        using var t = new TempDir();
        string f = t.Write("quai-undo-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt", "restore me");
        var job = new OperationJob(OpKind.Recycle, new[] { f });
        FileOperations.Run(job);
        Assert.False(File.Exists(f));
        var undo = new RecycleUndo(new() { f });
        Assert.Null(undo.Undo());
        Assert.True(File.Exists(f));
        Assert.Equal("restore me", File.ReadAllText(f));
        Assert.Null(undo.Redo());               // remet à la corbeille
        Assert.False(File.Exists(f));
        Assert.Null(undo.Undo());               // et la restaure : on ne laisse rien dans la corbeille de l'utilisateur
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
