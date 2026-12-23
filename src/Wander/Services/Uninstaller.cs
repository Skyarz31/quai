using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// "Uninstall Wander" of the settings. In this order, so that a refusal changes nothing:
///   1. the administrator companion (the only part that needs the Windows prompt);
///   2. what <c>Wander.exe --cleanup</c> takes back: folders and Win+E, start with Windows, the menu of the taskbar button;
///   3. the settings, only if asked;
///   4. Wander.exe itself, deleted by a hidden command line a moment after Wander has closed (Windows does not delete a running program).
/// A test window (--secondary) never touches the account: only the files next to its own exe.
/// </summary>
public static class Uninstaller
{
    /// <summary>What <c>--cleanup</c> removes from the account, except the companion.</summary>
    public static bool TakeBack()
    {
        bool ok = new DefaultHandler().Disable();
        ok &= StartupRegistration.Set(false);
        Views.TaskbarMenu.Remove();
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Wander")) if (k == null || k.SubKeyCount > 0 || k.ValueCount > 0) return ok;
            Registry.CurrentUser.DeleteSubKey(@"Software\Wander", false);
        }
        catch { }
        return ok;
    }

    /// <summary>Steps 1 and 2. Null when done, else what to tell the user.</summary>
    public static async Task<string?> RemoveFromWindowsAsync()
    {
        if (App.Secondary) return null;
        if (!await AdminCompanion.RemoveAsync()) return Tr("Not uninstalled: Windows did not get your authorization. Nothing was changed.");
        return TakeBack() ? null : Tr("Windows refused to give back a setting. Restart your PC and try again.");
    }

    /// <summary>The folders "Also delete my settings" removes: each one must hold the settings of Wander, so that no other folder can ever be taken.</summary>
    internal static List<string> DataFolders(string dir, string? former) =>
        new[] { dir, former }.Where(d => !string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d!, "settings.json"))).Select(d => d!).ToList();

    /// <summary>Deletes the settings. False if a file resisted.</summary>
    public static bool DeleteData()
    {
        AppSettings.ReadOnly = true;     // closing the window would write them again
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        bool installed = AppSettings.Dir.StartsWith(appData, StringComparison.OrdinalIgnoreCase);
        if (App.Secondary && installed) return true;
        bool ok = true;
        foreach (var d in DataFolders(AppSettings.Dir, installed ? Path.Combine(appData, FormerName.Name) : null))
            try { Directory.Delete(d, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ok = false; }
        return ok;
    }

    /// <summary>Starts the hidden command that deletes the exe (and what updates left next to it) once Wander is closed: one try a second, for a minute.</summary>
    /// <remarks>The path travels in a variable, not in the command: a folder called "a &amp; b" or "100%" stays a name.</remarks>
    public static bool DeleteExeSoon(string exe)
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            {
                Arguments = "/d /v:off /c \"for /l %i in (1,1,60) do @if exist \"%WANDER_EXE%\" (del /f /q \"%WANDER_EXE%\" \"%WANDER_EXE%.old\" \"%WANDER_EXE%.download\" & if exist \"%WANDER_EXE%\" \"%SystemRoot%\\System32\\ping.exe\" -n 2 127.0.0.1)\"",
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory,      // not Wander's folder: it may be deleted too
            };
            psi.Environment["WANDER_EXE"] = exe;
            using var p = Process.Start(psi);
            return p != null;
        }
        catch { return false; }
    }
}

/// <summary>Why someone leaves: a few reasons to tick and free words. Nothing leaves the PC by itself: it opens GitHub with the text filled in, and the user sends it.</summary>
public static class LeavingNote
{
    public const int MaxText = 1500;

    /// <summary>What is shown, and what the author reads (always in English).</summary>
    public static readonly string[] Reasons =
    {
        TrLater("I prefer the Windows explorer"), TrLater("Something does not work"), TrLater("It is too slow"),
        TrLater("A feature is missing"), TrLater("It is too complicated"), TrLater("I was only trying it"),
    };

    public static string Link(IEnumerable<string> reasons, string text)
    {
        text = text.Trim();
        if (text.Length > MaxText) text = text[..(char.IsHighSurrogate(text[MaxText - 1]) ? MaxText - 1 : MaxText)];
        var list = reasons.ToList();
        string title = "Uninstalled: " + (list.Count > 0 ? string.Join(", ", list) : "other reason");
        string body = string.Join("\n", list.Select(r => "- " + r)) + (list.Count > 0 && text.Length > 0 ? "\n\n" : "") + text + $"\n\nWander {Updater.Current}, Windows build {Environment.OSVersion.Version.Build}";
        return $"https://github.com/{Updater.Repo}/issues/new?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}";
    }

    public static bool Open(IEnumerable<string> reasons, string text)
    {
        try { Process.Start(new ProcessStartInfo(Link(reasons, text)) { UseShellExecute = true })?.Dispose(); return true; }
        catch { return false; }
    }
}
