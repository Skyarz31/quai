using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Wander.Core;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

/// <summary>Saved copies of the settings, the error log and the check-up page.</summary>
[Collection("labels")]
public class CheckUpTests : IDisposable
{
    private readonly TempDir _t = new();

    public CheckUpTests()
    {
        SettingsHistory.DirForTests = Path.Combine(_t.Path, "backups");
        ErrorLog.PathForTests = Path.Combine(_t.Path, "errors.log");
        LabelStore.OverridePath = Path.Combine(_t.Path, "labels.json");
        LabelStore.Reset();
    }

    public void Dispose()
    {
        SettingsHistory.DirForTests = ErrorLog.PathForTests = LabelStore.OverridePath = null;
        LabelStore.Reset();
        _t.Dispose();
    }

    private static string Text(AppSettings s) => JsonSerializer.Serialize(s, SettingsJson.Default.AppSettings);

    [Fact]
    public void One_setting_of_the_wrong_kind_loses_that_one_only()
    {
        var s = SettingsRepair.Read("{\"Theme\":\"dark\",\"ShowHidden\":\"perhaps\",\"Favorites\":[\"C:\\\\a\"]}")!;
        Assert.Equal("dark", s.Theme);
        Assert.Equal(new[] { @"C:\a" }, s.Favorites);
        Assert.Equal(new AppSettings().ShowHidden, s.ShowHidden);
        Assert.Contains("ShowHidden", File.ReadAllText(ErrorLog.FilePath));
        Assert.ThrowsAny<JsonException>(() => SettingsRepair.Read("{\"Theme\":\"da"));      // half a file: the previous version is used
    }

    [Fact]
    public void One_copy_a_day_and_the_oldest_go()
    {
        for (int i = 20; i > 0; i--) SettingsHistory.Write(Text(new AppSettings()), DateTime.Now.AddDays(-i));
        SettingsHistory.KeepDaily(Text(new AppSettings { Favorites = { @"C:\a" } }));
        SettingsHistory.KeepDaily(Text(new AppSettings()));      // today has its copy
        var l = SettingsHistory.List();
        Assert.Equal(SettingsHistory.Max, l.Count);
        Assert.Equal(1, l[0].Favorites);
        Assert.Equal(DateTime.Today, l[0].When.Date);
        Assert.NotEqual(DateTime.Today, l[1].When.Date);
    }

    [Fact]
    public void A_copy_brings_back_the_choices_and_the_labels_but_not_the_tabs()
    {
        string file = _t.Write("x.txt"), other = _t.Write("y.txt");
        LabelStore.Set(new[] { file }, 3);
        SettingsHistory.Write(Text(new AppSettings { Theme = "dark", Favorites = { @"C:\a" }, Tabs = { @"C:\old" } }), DateTime.Now.AddDays(-1));
        LabelStore.Set(new[] { file }, 0); LabelStore.Set(new[] { other }, 1);

        var now = new AppSettings { Theme = "light", Tabs = { @"C:\now" } };
        Assert.True(SettingsHistory.Restore(SettingsHistory.List()[0].File, now));
        Assert.Equal("dark", now.Theme);
        Assert.Equal(new[] { @"C:\a" }, now.Favorites);
        Assert.Equal(new[] { @"C:\now" }, now.Tabs);
        Assert.Equal(new Dictionary<string, int> { [file] = 3 }, LabelStore.All());
        Assert.Equal(2, SettingsHistory.List().Count);      // what was there before is a copy too
    }

    [Fact]
    public void A_damaged_copy_is_not_offered_and_changes_nothing()
    {
        Directory.CreateDirectory(SettingsHistory.Dir);
        string f = Path.Combine(SettingsHistory.Dir, "2026-01-02 03-04-05.json");
        File.WriteAllText(f, "{\"Settings\":");
        Assert.Empty(SettingsHistory.List());
        var now = new AppSettings { Theme = "light" };
        Assert.False(SettingsHistory.Restore(f, now));
        Assert.Equal("light", now.Theme);
    }

    [Fact]
    public void The_log_stays_small_and_hides_the_name_of_the_user()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        for (int i = 0; i < 400; i++) ErrorLog.Add($"error {i} in {home}\\x " + new string('z', 1000), new IOException(home + @"\secret"));
        string text = File.ReadAllText(ErrorLog.FilePath);
        Assert.InRange(text.Length, 1000, ErrorLog.MaxBytes);
        Assert.Contains("error 399", text);
        Assert.DoesNotContain("error 1 in", text);
        Assert.DoesNotContain(home + @"\secret", text);
    }

    [Fact]
    public void A_read_only_settings_file_is_found()
    {
        string f = _t.Write("settings.json", "{}");
        Assert.Equal(Health.Good, CheckUp.SettingsFile(f, SafeFile.Result.Ok, null).State);
        Assert.Equal(Health.Problem, CheckUp.SettingsFile(f, SafeFile.Result.Ok, "disk full").State);
        File.SetAttributes(f, FileAttributes.ReadOnly);
        try
        {
            var found = CheckUp.SettingsFile(f, SafeFile.Result.Ok, null);
            Assert.Equal(Health.Problem, found.State);
            Assert.NotNull(found.Repair);
        }
        finally { File.SetAttributes(f, FileAttributes.Normal); }
    }

    [Fact]
    public void Only_favorites_that_are_gone_for_sure_are_removed()
    {
        string there = _t.Path, gone = Path.Combine(_t.Path, "gone"), network = @"\\no-such-pc\share";
        var s = new AppSettings { Favorites = { there, gone, network } };
        var found = CheckUp.Favorites(s);
        Assert.Equal(Health.Problem, found.State);
        Assert.Null(found.Repair!());
        Assert.Equal(new[] { there, network }, s.Favorites);
        Assert.Equal(Health.Good, CheckUp.Favorites(s).State);
    }

    [Theory]
    [InlineData("\"C:\\a b\\Wander.exe\" --startup", @"C:\a b\Wander.exe")]
    [InlineData(@"C:\a\Wander.exe --startup", @"C:\a\Wander.exe")]
    [InlineData("\"", null)]
    [InlineData("", null)]
    public void Finds_the_program_of_a_command(string command, string? program) => Assert.Equal(program, CheckUp.ProgramOf(command));

    [Fact]
    public void Settings_that_stop_the_start_are_kept_aside()
    {
        string f = _t.Write("settings.json", "bad"); _t.Write("settings.json.bak", "bad too");
        Assert.True(CrashGuard.SetAside(f));
        Assert.False(File.Exists(f));
        Assert.False(File.Exists(f + ".bak"));
        Assert.Equal("bad", File.ReadAllText(f + ".damaged"));
    }
}
