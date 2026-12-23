using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows.Shell;
using Wander.Core;
using Wander.Services;
using Wander.Views;
using Xunit;

namespace Wander.Tests;

/// <summary>Folders kept at hand (clock, taskbar, folders already seen) and the settings taken to another PC.</summary>
[Collection("alone")]
public class OutsideFoldersTests
{
    [Fact]
    public void Favorites_and_last_folders_are_offered_once_each_and_only_if_they_exist()
    {
        using var t = new TempDir();
        string a = Directory.CreateDirectory(t.Combine("a")).FullName, b = Directory.CreateDirectory(t.Combine("b")).FullName;
        var s = AppSettings.Current;
        var (fav, seen) = (s.Favorites, s.VisitedFolders);
        try
        {
            s.Favorites = new() { a, t.Combine("gone") }; s.VisitedFolders = new() { a, b + "\\" };
            var g = QuickFolders.Outside();
            Assert.Equal(new[] { a }, g[0].Folders);
            Assert.Equal(new[] { b }, g[1].Folders);
            var list = TaskbarMenu.Make(new() { ("x", new() { @"C:\", b }) }, @"C:\w.exe").JumpItems.Cast<JumpTask>().ToList();
            Assert.Equal("\"C:\\\\\"", list[0].Arguments);      // the last backslash is doubled, or the quote after it would be part of the path
            Assert.Equal("\"" + b + "\"", list[1].Arguments);
        }
        finally { s.Favorites = fav; s.VisitedFolders = seen; }
    }

    [Fact]
    public void Only_folders_that_were_slow_to_read_are_kept_and_not_too_many()
    {
        FileItem[] Some(int n) => Enumerable.Range(0, n).Select(i => new FileItem("a" + i, @"C:\\x", false)).ToArray();
        SeenFolders.Keep("quick", Some(3), 5);
        Assert.Null(SeenFolders.Get("quick"));
        for (int i = 0; i < SeenFolders.MaxFolders + 3; i++) SeenFolders.Keep("k" + i, Some(2), 500);
        Assert.Null(SeenFolders.Get("k0"));
        Assert.Equal(2, SeenFolders.Get("k10")!.Length);
        SeenFolders.Keep("huge", Some(SeenFolders.MaxItems), 500);
        Assert.NotNull(SeenFolders.Get("huge"));
        Assert.Null(SeenFolders.Get("k10"));
        SeenFolders.Keep("huge", Some(1), 5);
        Assert.Null(SeenFolders.Get("huge"));
    }

    [Fact]
    public void Exported_settings_come_back_without_the_folders_of_the_user()
    {
        using var t = new TempDir();
        var s = AppSettings.Current;
        var (fav, seen, theme) = (s.Favorites, s.VisitedFolders, s.Theme);
        SettingsHistory.DirForTests = t.Combine("copies");
        try
        {
            s.Favorites = new() { @"C:\fav" }; s.VisitedFolders = new() { @"C:\secret" }; s.Theme = "dark";
            string file = t.Combine("Wander.json");
            SettingsHistory.Export(file);
            Assert.DoesNotContain("secret", File.ReadAllText(file));
            Assert.Null(JsonNode.Parse(File.ReadAllText(file))!["Settings"]!["Tabs"]);
            var other = new AppSettings { VisitedFolders = new() { @"D:\mine" }, Theme = "light" };
            Assert.True(SettingsHistory.Restore(file, other));
            Assert.Equal("dark", other.Theme);
            Assert.Equal(new[] { @"C:\fav" }, other.Favorites);
            Assert.Equal(new[] { @"D:\mine" }, other.VisitedFolders);      // not in the file: left as it was
            File.WriteAllText(file, "{ \"hello\": 1 }");
            Assert.False(SettingsHistory.Restore(file, other));
        }
        finally { s.Favorites = fav; s.VisitedFolders = seen; s.Theme = theme; SettingsHistory.DirForTests = null; }
    }
}
