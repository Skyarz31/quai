using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Wander.Core;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

/// <summary>Files, channels and programs that do not behave: nothing is lost and nothing hangs.</summary>
[Collection("labels")]
public class SolidTests
{
    [Fact]
    public void The_settings_of_a_first_start_can_be_written()
    {
        // Left and Top are unknown (NaN) until the window is closed once: nothing at all was saved before that
        string text = JsonSerializer.Serialize(new AppSettings(), SettingsJson.Default.AppSettings);
        var back = JsonSerializer.Deserialize(text, SettingsJson.Default.AppSettings)!;
        Assert.True(double.IsNaN(back.Left));
        back.Left = 12;
        Assert.Equal(12, JsonSerializer.Deserialize(JsonSerializer.Serialize(back, SettingsJson.Default.AppSettings), SettingsJson.Default.AppSettings)!.Left);
    }

    [Fact]
    public void A_color_given_by_another_window_is_kept()
    {
        using var t = new TempDir();
        LabelStore.OverridePath = t.Combine("labels.json");
        LabelStore.Reset();
        try
        {
            LabelStore.Set(new[] { @"C:\mine" }, 1);
            // the other window, which has read the same file, adds one and removes ours
            File.WriteAllText(LabelStore.OverridePath, "{\"C:\\\\mine\":1,\"C:\\\\theirs\":3}");
            LabelStore.Set(new[] { @"C:\second" }, 2);
            LabelStore.Reset();
            Assert.Equal((1, 3, 2), (LabelStore.Get(@"C:\mine"), LabelStore.Get(@"C:\theirs"), LabelStore.Get(@"C:\second")));
            File.WriteAllText(LabelStore.OverridePath, "{\"C:\\\\mine\":1,\"C:\\\\second\":2}");
            LabelStore.Set(new[] { @"C:\second" }, 0);
            LabelStore.Reset();
            Assert.Equal((1, 0, 0), (LabelStore.Get(@"C:\mine"), LabelStore.Get(@"C:\theirs"), LabelStore.Get(@"C:\second")));
        }
        finally { LabelStore.OverridePath = null; LabelStore.Reset(); }
    }

    [Fact]
    public async Task A_silent_program_on_the_channel_does_not_block_the_next_launch()
    {
        string old = SingleInstance.Id;
        SingleInstance.Id = "Wander.Test." + Guid.NewGuid().ToString("N");
        try
        {
            var got = new TaskCompletionSource<string>();
            SingleInstance.Listen(p => { if (p == @"C:\real") got.TrySetResult(p); });
            using var silent = new NamedPipeClientStream(".", SingleInstance.Id, PipeDirection.Out);
            silent.Connect(3000);      // and says nothing
            await Task.Run(() =>
            {
                using var c = new NamedPipeClientStream(".", SingleInstance.Id, PipeDirection.Out);
                c.Connect(8000);
                c.Write(System.Text.Encoding.UTF8.GetBytes(@"C:\real"));
            });
            Assert.Equal(@"C:\real", await got.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally { SingleInstance.Id = old; }
    }

    [Fact]
    public void The_administrator_delete_does_not_follow_a_link_to_the_windows_folder()
    {
        using var t = new TempDir();
        string link = t.Combine("way");
        ShellExtras.CreateJunction(link, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        try { Assert.Equal(2, AdminOps.Delete(new[] { Path.Combine(link, "Wander-test-that-does-not-exist.txt") })); }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public void A_junction_reaches_a_folder_whose_name_looks_like_a_variable()
    {
        using var t = new TempDir();
        string target = t.Combine("100%OS%&^!x"), link = t.Combine("li!nk %OS%");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "in.txt"), "x");
        ShellExtras.CreateJunction(link, target);
        try { Assert.True(File.Exists(Path.Combine(link, "in.txt"))); }
        finally { if (Directory.Exists(link)) Directory.Delete(link); }
    }

    /// <summary>Only the decision is asked for: nothing here is ever deleted, whatever the answer.</summary>
    [Fact]
    public void The_companion_refuses_every_spelling_of_a_system_place()
    {
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows), root = Path.GetPathRoot(win)!, pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string?[] places =
        {
            win + @"\zz.txt", win.ToUpperInvariant() + @".\zz.txt", root + @"Windows\..\Windows\zz", root + "Windows/zz", root + @"WINDOWS \zz", @"\\?\" + win + @"\zz",
            @"\\.\" + win + @"\zz", @"\\localhost\c$\Windows\zz", root, root.TrimEnd('\\'), "zz.txt", @"\zz.txt", root + "zz.txt:stream", pf, pf + @"\Wander", pf + @"\Wander\x", "", null,
        };
        foreach (var p in places) Assert.True(AdminCompanion.Refusal(new AdminRequest { Kind = "delete", Paths = { p! } }) != null, p ?? "null");
        foreach (var kind in new[] { "", "run", "DELETE", "shell" }) Assert.NotNull(AdminCompanion.Refusal(new AdminRequest { Kind = kind, Paths = { root + "zz" } }));
        foreach (var name in new[] { "", "..", @"..\up.txt", "a/b", "a:b", "nul" }) Assert.NotNull(AdminCompanion.Refusal(new AdminRequest { Kind = "file", Dest = Path.GetTempPath(), Name = name }));
        Assert.NotNull(AdminCompanion.Refusal(new AdminRequest { Kind = "delete" }));
    }

    [Fact]
    public void A_program_left_in_the_open_folder_does_not_replace_the_one_of_windows()
    {
        using var t = new TempDir();
        Assert.Null(RunCommand.FromPath("cmd", t.Path));      // nothing there: Windows finds it as usual
        t.Write("cmd.exe"); t.Write("mytool.exe");
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "cmd.exe"), RunCommand.FromPath("cmd", t.Path), ignoreCase: true);
        Assert.Null(RunCommand.FromPath("mytool", t.Path));
    }

    [Fact]
    public void Version_1_2_1_does_not_accept_the_program_of_1_2_10()
    {
        string exe = Path.Combine(Path.GetDirectoryName(typeof(Updater).Assembly.Location)!, "Wander.exe");
        var v = Updater.Current;
        Updater.VerifyExecutable(exe, v);
        Assert.Throws<InvalidDataException>(() => Updater.VerifyExecutable(exe, new Version(v.Major, v.Minor, v.Build >= 10 ? v.Build / 10 : v.Build + 1)));
    }
}

/// <summary>Measures of time or processor: run when no other test does, whose work would be counted too.</summary>
[CollectionDefinition("alone", DisableParallelization = true)]
public class Alone { }

[Collection("alone")]
public class ListenerCostTests
{
    [Fact]
    public async Task Two_windows_that_both_believe_they_are_first_do_not_burn_the_processor()
    {
        string old = SingleInstance.Id;
        SingleInstance.Id = "Wander.Test." + Guid.NewGuid().ToString("N");
        try
        {
            using var other = new NamedPipeServerStream(SingleInstance.Id, PipeDirection.In, 1);
            SingleInstance.Listen(_ => { });
            await Task.Delay(300);
            var listener = Process.GetCurrentProcess().Threads.Cast<ProcessThread>().ToDictionary(t => t.Id, Cpu);
            await Task.Delay(1500);
            double most = Process.GetCurrentProcess().Threads.Cast<ProcessThread>().Max(t => Cpu(t) - (listener.TryGetValue(t.Id, out double b) ? b : 0));
            Assert.True(most < 700, $"one thread used {most:F0} ms of 1500");
        }
        finally { SingleInstance.Id = old; }
        static double Cpu(ProcessThread t) { try { return t.TotalProcessorTime.TotalMilliseconds; } catch { return 0; } }
    }
}
