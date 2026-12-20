using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;

namespace Quai.Services;

/// <summary>Restarts Quai: starts a new instance that waits for this one to exit, then closes every window (tabs and settings are saved on close).</summary>
public static class AppRestart
{
    public static bool Now()
    {
        string? exe = Environment.ProcessPath;
        if (exe == null) return false;
        // keep the test flag, so a test window comes back on the second monitor
        string extra = Environment.GetCommandLineArgs().Contains("--secondary") ? " --secondary" : "";
        try { Process.Start(new ProcessStartInfo(exe, $"--wait-pid {Environment.ProcessId}{extra}") { UseShellExecute = false }); }
        catch { return false; }
        var app = Application.Current;
        foreach (var w in app.Windows.Cast<Window>().Where(w => !ReferenceEquals(w, app.MainWindow)).ToList()) w.Close();
        app.MainWindow?.Close();
        app.Shutdown();
        return true;
    }
}
