using System;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Xml.Linq;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

/// <summary>The companion must not receive the variables of the user: some make .NET load a program of one's choice.</summary>
[Collection("alone")]
public class CompanionStartTests
{
    [Fact]
    public void The_companion_receives_only_the_variables_written_by_Wander()
    {
        string dir = Directory.CreateTempSubdirectory("wander-tests-").FullName, file = Path.Combine(dir, "variables.txt");
        var bad = new[] { "DOTNET_ROOT", "DOTNET_ROOT_X64", "CORECLR_ENABLE_PROFILING", "CORECLR_PROFILER_PATH", "DOTNET_DiagnosticPorts", "COMPlus_GCName", "WANDER_TEST_ANY" };
        // the name of the test's own variables is enough here: this process is already running, .NET does not read them any more
        foreach (var b in bad) Environment.SetEnvironmentVariable(b, dir);
        try
        {
            using var me = WindowsIdentity.GetCurrent(TokenAccessLevels.MaximumAllowed);
            var clean = AdminCompanion.CleanVariables(me.Token);
            string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            Assert.NotEqual(0u, AdminCompanion.StartWith(me.Token, cmd, $"/d /c set > \"{file}.tmp\" & move /y \"{file}.tmp\" \"{file}\"", clean));
            for (int i = 0; i < 100 && !File.Exists(file); i++) Thread.Sleep(50);
            var names = File.ReadAllLines(file).Select(l => l.Split('=')[0]).ToList();
            Assert.Contains("SystemRoot", names, StringComparer.OrdinalIgnoreCase);
            Assert.All(bad, b => Assert.DoesNotContain(b, names, StringComparer.OrdinalIgnoreCase));
            Assert.All(names, n => Assert.True(clean.ContainsKey(n) || n == "PROMPT", n));     // cmd adds PROMPT itself
            Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), clean["USERPROFILE"], true);
        }
        finally
        {
            foreach (var b in bad) Environment.SetEnvironmentVariable(b, null);
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void The_task_runs_as_Windows_and_names_nothing_the_user_can_change()
    {
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var x = XDocument.Parse(AdminCompanion.TaskXml(@"PC\someone & co").Replace("encoding=\"UTF-16\"", ""));
        Assert.Equal("S-1-5-18", x.Descendants(ns + "Principal").Single().Element(ns + "UserId")!.Value);
        Assert.Equal(@"PC\someone & co", x.Descendants(ns + "LogonTrigger").Single().Element(ns + "UserId")!.Value);
        string line = x.Descendants(ns + "Arguments").Single().Value;
        Assert.EndsWith($"\"{AdminCompanion.Exe}\" {AdminCompanion.StartFlag}", line);
        Assert.DoesNotContain("%", line);
    }

    [Fact]
    public void Only_Windows_itself_may_start_the_companion() => Assert.Equal(1, AdminCompanion.StartForUser());
}
