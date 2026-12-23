using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Wander.Core;

namespace Wander.Services;

internal enum Health { Good, Info, Problem }

/// <summary>One line of the check-up. <paramref name="Repair"/> returns null when it worked, otherwise why not.</summary>
internal sealed record Finding(Health State, string Title, string Text, string? Button = null, Func<string?>? Repair = null);

/// <summary>
/// Looks for what makes Wander misbehave and is hard to guess: settings that cannot be written, favorites that lead nowhere, a slow drive, a Windows entry that
/// still points to a Wander that was moved. It only reads; each repair needs a click and changes only what its line says.
/// </summary>
internal static class CheckUp
{
    internal const int SlowMs = 700;

    public static Task<List<Finding>> RunAsync() => Task.Run(() =>
    {
        var l = new List<Finding>();
        void Try(Func<Finding?> check) { try { if (check() is { } f) l.Add(f); } catch (Exception ex) { ErrorLog.Add("check-up", ex); } }
        Try(() => SettingsFile(AppSettings.FilePath, AppSettings.LoadResult, AppSettings.SaveError));
        Try(() => Favorites(AppSettings.Current));
        Try(Labels);
        foreach (var f in Places()) l.Add(f);
        Try(() => FreeSpace(new DriveInfo(Path.GetPathRoot(AppSettings.Dir)!)));
        Try(FolderEntry);
        Try(StartupEntry);
        Try(OtherWanders);
        Try(() => RightClick(MenuTimer.Run()));
        Try(Errors);
        return l.OrderByDescending(f => f.State).ToList();
    });

    internal static Finding SettingsFile(string file, SafeFile.Result read, string? saveError)
    {
        string title = Tr("Settings file");
        if (read == SafeFile.Result.Locked) return new(Health.Problem, title, Tr("Another program was using it when Wander started: nothing is saved until Wander restarts."));
        if (File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReadOnly) != 0)
            return new(Health.Problem, title, Tr("It is marked “read-only”: Wander forgets every change when it closes."), Tr("Repair"), () =>
            {
                try { File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly); AppSettings.Save(); return null; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
            });
        if (saveError != null) return new(Health.Problem, title, Tr("Wander cannot save it: {0}", saveError), Tr("Try again"), () => { AppSettings.Save(); return AppSettings.SaveError; });
        return read switch
        {
            SafeFile.Result.FromBackup => new(Health.Info, title, Tr("It was damaged or missing when Wander started: the previous version was put back.")),
            SafeFile.Result.Damaged => new(Health.Problem, title, Tr("It was damaged when Wander started, which began with new settings. A saved copy below may bring yours back.")),
            _ => new(Health.Good, title, Tr("It can be read and saved.")),
        };
    }

    internal static Finding Favorites(AppSettings s)
    {
        string title = Tr("Favorites");
        var gone = s.Favorites.Where(f => !Reach.MayExist(f) && !Reach.DriveGone(f)).ToList();
        if (gone.Count == 0) return new(Health.Good, title, Tr("They all lead somewhere."));
        return new(Health.Problem, title, Tr("These folders no longer exist, so the sidebar hides them: {0}", Names(gone)), Tr("Remove"), () => { s.Favorites.RemoveAll(gone.Contains); return null; });
    }

    private static Finding? Labels()
    {
        var gone = LabelStore.Orphans();
        if (gone.Count == 0) return null;
        return new(Health.Info, Tr("Color labels"), Tr("{0} of them belong to files that no longer exist: {1}", gone.Count, Names(gone)), Tr("Remove"), () => { LabelStore.Set(gone, 0); return null; });
    }

    /// <summary>The programs that add commands to the right-click menu: which one makes it wait.</summary>
    internal static Finding? RightClick(List<MenuTimer.Result> all)
    {
        if (all.Count == 0) return null;
        string title = Tr("Right-click menu");
        static string One(MenuTimer.Result r) => r.Ms < 0 ? Tr("{0} (no answer)", r.Name) : Tr("{0} ({1} ms)", r.Name, r.Ms.ToString("0"));
        var slow = all.Where(r => r.Ms < 0 || r.Ms >= MenuTimer.SlowMs).Take(3).ToList();
        if (slow.Count > 0) return new(Health.Problem, title, Tr("These programs slow it down: {0}. Update them, or turn off their right-click command in their own settings.", string.Join(", ", slow.Select(One))));
        return new(Health.Good, title, Tr("The programs that add commands to it answer quickly. The slowest: {0}.", One(all[0])));
    }

    /// <summary>The time each favorite and open tab takes to answer. All at once: a network drive that is off takes 40 s.</summary>
    private static List<Finding> Places()
    {
        var l = new List<Finding>();
        var paths = AppSettings.Current.Favorites.Concat(AppSettings.Current.Tabs).Append(Known.Home)
            .Where(p => !FolderReader.IsVirtual(p) && Reach.MayExist(p)).Distinct(StringComparer.OrdinalIgnoreCase).Take(40).ToList();
        var asked = paths.Select(p => (Path: p, Answer: Task.Factory.StartNew(() => TimeToOpen(p), TaskCreationOptions.LongRunning))).ToList();
        Task.WaitAll(asked.Select(a => (Task)a.Answer).ToArray(), 5000);
        foreach (var (path, answer) in asked)
        {
            if (!answer.IsCompleted) l.Add(new(Health.Problem, PathUtil.DisplayTitle(path), Tr("This folder does not answer. The drive or the computer it is on may be off or asleep.")));
            else if (answer.Result > SlowMs) l.Add(new(Health.Problem, PathUtil.DisplayTitle(path), Tr("This folder is slow: {0} s before its first file. The drive may be asleep, worn out, or on a slow network.", (answer.Result / 1000).ToString("0.0"))));
        }
        if (l.Count == 0 && asked.Count > 0)
            l.Add(new(Health.Good, Tr("Speed of your folders"), Tr("Favorites and open tabs answer in {0} ms at most.", Math.Max(1, Math.Round(asked.Max(a => a.Answer.Result))).ToString("0"))));
        return l;
    }

    private static double TimeToOpen(string path)
    {
        var t = Stopwatch.StartNew();
        try { using var e = Directory.EnumerateFileSystemEntries(path).GetEnumerator(); e.MoveNext(); } catch { }
        return t.Elapsed.TotalMilliseconds;
    }

    private static Finding? FreeSpace(DriveInfo d)
    {
        if (!d.IsReady || d.AvailableFreeSpace > 2L << 30) return null;
        return new(Health.Problem, Tr("Disk {0}", d.Name.TrimEnd('\\')), Tr("Only {0} left. Windows and Wander become slow, and settings may no longer be saved.", Format.Size(d.AvailableFreeSpace)));
    }

    private static Finding? FolderEntry()
    {
        var h = new DefaultHandler();
        if (!h.IsEnabled() || Environment.ProcessPath is not { } exe) return null;
        string title = Tr("Open folders with Wander");
        if (h.RegisteredCommand() == DefaultHandler.CommandFor(exe) && !h.NamedVerbsNeedRepair(exe)) return new(Health.Good, title, Tr("Windows opens folders in this Wander."));
        if (Elsewhere(h.RegisteredCommand(), exe)) return new(Health.Info, title, Tr("Windows opens folders in another copy of Wander: {0}", ErrorLog.Short(ProgramOf(h.RegisteredCommand()!)!)), Tr("Use this one"),
            () => h.Enable(exe) ? null : Tr("Could not change the folder association."));
        return new(Health.Problem, title, Tr("Windows sends folders to a program that is no longer there, or only some of them to Wander: {0}", ErrorLog.Short(h.RegisteredCommand() ?? "?")), Tr("Repair"),
            () => h.Enable(exe) ? null : Tr("Could not change the folder association."));
    }

    private static Finding? StartupEntry()
    {
        if (StartupRegistration.Command() is not { } c || Environment.ProcessPath is not { } exe) return null;
        string title = Tr("Start Wander with Windows");
        return ProgramOf(c) is { } p && string.Equals(p, exe, StringComparison.OrdinalIgnoreCase) ? new(Health.Good, title, Tr("Windows starts this Wander."))
            : Elsewhere(c, exe) ? new(Health.Info, title, Tr("Windows starts another copy of Wander: {0}", ErrorLog.Short(ProgramOf(c)!)), Tr("Use this one"), Set)
            : new(Health.Problem, title, Tr("Windows looks for a Wander that is no longer there: {0}", ErrorLog.Short(c)), Tr("Repair"), Set);
        static string? Set() => StartupRegistration.Set(true) ? null : Tr("Could not change the startup setting.");
    }

    /// <summary>The command starts another program than this one, and that program is really there: somebody's choice, not a fault.</summary>
    internal static bool Elsewhere(string? command, string exe)
        => command != null && ProgramOf(command) is { } p && !string.Equals(p, exe, StringComparison.OrdinalIgnoreCase) && File.Exists(p);

    /// <summary>The program of a command such as <c>"C:\x\Wander.exe" --startup</c>.</summary>
    internal static string? ProgramOf(string command)
    {
        command = command.Trim();
        if (!command.StartsWith('"')) return command.Split(' ')[0] is { Length: > 0 } p ? p : null;
        int end = command.IndexOf('"', 1);
        return end > 1 ? command[1..end] : null;
    }

    private static Finding? OtherWanders()
    {
        var others = new List<string>();
        foreach (var p in Process.GetProcessesByName("Wander").Concat(Process.GetProcessesByName(FormerName.Name)))
            using (p)
            {
                try { if (p.Id != Environment.ProcessId && p.MainModule?.FileName is { } f && !string.Equals(f, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) others.Add(f); }
                catch { /* the administrator companion: Windows does not let us look */ }
            }
        if (others.Count == 0) return null;
        return new(Health.Info, Tr("Another copy of Wander"), Tr("It is running too. Two copies may be of different versions: {0}", string.Join(", ", others.Distinct(StringComparer.OrdinalIgnoreCase).Select(ErrorLog.Short))));
    }

    private static Finding Errors()
    {
        string title = Tr("Error log");
        if (!File.Exists(ErrorLog.FilePath) || new FileInfo(ErrorLog.FilePath).Length == 0) return new(Health.Good, title, Tr("No error was noted."));
        return new(Health.Info, title, Tr("Errors were noted, the last one on {0}. The file stays on this PC; nothing is sent.", Format.Date(File.GetLastWriteTime(ErrorLog.FilePath))), Tr("Open"), () => FileLauncher.Open(ErrorLog.FilePath));
    }

    private static string Names(List<string> paths) => string.Join(", ", paths.Take(4).Select(p => PathUtil.DisplayTitle(p))) + (paths.Count > 4 ? " " + Tr("(+{0} more)", paths.Count - 4) : "");
}
