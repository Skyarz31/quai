using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// When something breaks in Wander itself. An error in the window is noted and the window goes on. An error that stops Wander is noted too, and Wander
/// starts again by itself with the same tabs (not twice within <see cref="MinSeconds"/> seconds: a Wander that cannot start must not try for ever).
/// </summary>
internal static class CrashGuard
{
    public const string Flag = "--recovered";
    internal const int MinSeconds = 20;
    private static bool _started, _failing;

    public static void Watch(Application app)
    {
        app.DispatcherUnhandledException += (_, e) =>
        {
            ErrorLog.Add("error in the window", e.Exception);
            e.Handled = true;
            // before the window exists there is nothing to go back to: Wander stayed running without a window, and in the way of the next launches
            if (!_started) { CannotStart(e.Exception); return; }
            try { Views.Toast.Show(Tr("Unexpected error: {0}", e.Exception.Message), true); } catch { }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Stopped(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { ErrorLog.Add("error in the background", e.Exception); e.SetObserved(); };
    }

    /// <summary>The window is built: from now on an error no longer stops the start.</summary>
    public static void Started() => _started = true;

    private static void Stopped(Exception? ex)
    {
        if (_failing) return;
        _failing = true;
        ErrorLog.Add("Wander stopped", ex);
        if (App.CompanionFor == null && _started && App.Clock.Elapsed.TotalSeconds > MinSeconds) Restart(Flag);
    }

    private static void CannotStart(Exception ex)
    {
        if (_failing) return;
        _failing = true;
        if (App.CompanionFor == null && !App.Secondary)
        {
            // the plain Windows box: Wander's own windows may be what does not work
            var answer = MessageBox.Show(Tr("Wander could not start: {0}", ex.Message) + "\n\n" + Tr("Start with new settings? The present ones are kept in the same folder, under the name settings.json.damaged."),
                "Wander", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer == MessageBoxResult.Yes && SetAside(AppSettings.FilePath)) Restart();
        }
        Environment.Exit(1);      // not Shutdown: closing would save the settings that did not work
    }

    internal static bool SetAside(string settings)
    {
        try
        {
            if (File.Exists(settings)) File.Move(settings, settings + ".damaged", true);
            File.Delete(settings + ".bak");      // the same settings, a moment earlier
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static void Restart(string flag = "")
    {
        try
        {
            string test = App.Secondary ? " --secondary" : "";
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--wait-pid {Environment.ProcessId}{test} {flag}".TrimEnd()) { UseShellExecute = false })?.Dispose();
        }
        catch { }
    }

    /// <summary>Says what happened, once the window is there again.</summary>
    public static void TellAfterRestart(Window window)
    {
        if (!Environment.GetCommandLineArgs().Contains(Flag)) return;
        Views.Toast.Show(Tr("Wander stopped because of an error and started again with your tabs. Click here for the details."), true, 12, () => Views.SettingsDialog.Show(window, "checkup"));
    }
}
