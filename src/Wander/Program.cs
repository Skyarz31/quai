using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Wander.Services;

namespace Wander;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // "Wander.exe --admin-delete "path"…": the elevated helper of "Try again as administrator" (see AdminOps). No window.
        int ad = Array.IndexOf(args, AdminOps.Flag);
        if (ad >= 0) return AdminOps.Delete(args.Skip(ad + 1));
        // "Wander.exe --install-companion user client" / "--remove-companion": the one-time set-up of the administrator companion, run after the Windows prompt. No window.
        int ic = Array.IndexOf(args, AdminCompanion.InstallFlag);
        if (ic >= 0) return ic + 2 < args.Length ? AdminCompanion.InstallElevated(args[ic + 1], args[ic + 2]) : 1;
        if (Array.IndexOf(args, AdminCompanion.RemoveFlag) >= 0) return AdminCompanion.RemoveElevated();
        // "Wander.exe --start-companion": run by the scheduled task as Windows itself, starts the companion below with clean variables (see AdminCompanion.Start.cs). No window.
        if (Array.IndexOf(args, AdminCompanion.StartFlag) >= 0) return AdminCompanion.StartForUser();
        // "Wander.exe --admin-companion client": the companion itself, (see AdminCompanion).
        int co = Array.IndexOf(args, AdminCompanion.Flag);
        if (co >= 0)
        {
            string test = Environment.GetEnvironmentVariable("WANDER_COMPANION_TEST") ?? "";
            // the test mode only exists without administrator rights: an elevated companion never relaxes its checks
            if (!Elevation.SelfElevated) { if (test.Length == 0) return 1; AdminCompanion.TestSuffix = "." + test; }
            if (co + 1 >= args.Length) return 1;
            App.CompanionFor = args[co + 1];
            var companion = new App();
            companion.InitializeComponent();
            return companion.Run();
        }
        // "Wander.exe --give-back pid": shows again the windows of other programs that this Wander hid, if it is stopped before it answers (see HiddenWindows). No window.
        int gb = Array.IndexOf(args, HiddenWindows.Flag);
        if (gb >= 0) return gb + 1 < args.Length && int.TryParse(args[gb + 1], out int guarded) ? HiddenWindows.Guard(guarded) : 1;
        // "Wander.exe --time-menu file": times the programs of the right-click menu for the check-up (see MenuTimer). No window.
        int tm = Array.IndexOf(args, MenuTimer.Flag);
        if (tm >= 0) return tm + 1 < args.Length ? MenuTimer.Measure(args[tm + 1]) : 1;
        // "Wander.exe --cleanup": removes every registry entry Wander may have created (Windows startup, default folder handler). Used by uninstall.
        if (Array.IndexOf(args, "--cleanup") >= 0)
        {
            new DefaultHandler().Disable();
            StartupRegistration.Set(false);
            Views.TaskbarMenu.Remove();
            AdminCompanion.RemoveAsync().GetAwaiter().GetResult();   // shows the Windows prompt, only if it was set up
            return 0;
        }
        // "Wander.exe --repair-folder-handler": if "Open folders with Wander" is on, points its keys at this exe and adds what older versions lacked (no window).
        if (Array.IndexOf(args, "--repair-folder-handler") >= 0)
        {
            var h = new DefaultHandler();
            h.RemoveOneDriveRootVerbs();
            string? exe = Environment.ProcessPath;
            return exe != null && h.IsEnabled() && h.Enable(exe) ? 0 : 1;
        }
        // "Wander.exe --terminus-test <suffix> [program.exe] --out file": tests the Terminus channel against a TEST instance of Terminus
        // (its own data folder and pipe, never the user's), and asks it to close that program if it runs. No window.
        int tt = Array.IndexOf(args, "--terminus-test");
        if (tt >= 0 && tt + 1 < args.Length && args[tt + 1].Length > 0)
        {
            Wander.Services.TerminusBridge.TestSuffix = args[tt + 1];
            int o = Array.IndexOf(args, "--out");
            var sb = new System.Text.StringBuilder();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var proof = Wander.Services.TerminusBridge.Detect();
            sb.AppendLine($"detect: {(proof == null ? "not Terminus" : $"Terminus {proof.Version} pid {proof.Pid}")} ({sw.ElapsedMilliseconds} ms)");
            if (proof != null && tt + 2 < args.Length && !args[tt + 2].StartsWith("--"))
                foreach (var p in Wander.Core.RunningPrograms.From(args[tt + 2]))
                    sb.AppendLine($"close {p.Name}#{p.Pid}: {Wander.Services.TerminusBridge.CloseAsync(p).GetAwaiter().GetResult()} still_running={Wander.Core.RunningPrograms.StillSame(p)}");
            if (o >= 0 && o + 1 < args.Length) System.IO.File.WriteAllText(args[o + 1], sb.ToString());
            return 0;
        }
        // "Wander.exe --install-version 0.2.0 [--out file]": installs a published version without opening a window (scripting, tests).
        int iv = Array.IndexOf(args, "--install-version");
        if (iv >= 0 && iv + 1 < args.Length) return UpdaterCli.Run(args[iv + 1], args);
        // After an update the new exe starts while the old one is still closing: wait for it before taking the single-instance lock.
        int wp = Array.IndexOf(args, "--wait-pid");
        if (wp >= 0 && wp + 1 < args.Length && int.TryParse(args[wp + 1], out int waitPid))
        {
            try { using var old = System.Diagnostics.Process.GetProcessById(waitPid); old.WaitForExit(15000); } catch { }
        }
        // Single instance (except test modes, "--new-instance" and Windows startup launches without a path): a 2nd launch hands its folder to the open window.
        bool testing = Array.IndexOf(args, "--secondary") >= 0 || Array.IndexOf(args, "--bench") >= 0 || Array.IndexOf(args, "--shellmenu") >= 0 || Array.IndexOf(args, "--new-instance") >= 0;
        if (!testing && !SingleInstance.TryBecomeFirst(App.ParseStartPath(args) ?? (Array.IndexOf(args, "--startup") >= 0 ? "--startup" : null))) return 0;
        Wander.App.UseSingleInstance = !testing;

        // The first WPF control created loads the theme dictionaries and presentation assemblies (about 150-250 ms).
        // Do it on a side thread while the main thread reads the settings and the skin.
        var warm = new Thread(WarmUp) { IsBackground = true, Name = "warmup", Priority = ThreadPriority.AboveNormal };
        warm.SetApartmentState(ApartmentState.STA);
        warm.Start();

        if (Environment.GetEnvironmentVariable("WANDER_SOFT") == "1") System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    private static void WarmUp()
    {
        try
        {
            Control[] controls =
            {
                new TextBox(), new Button(), new ToggleButton(), new ListBox(), new ListBoxItem(), new ScrollViewer(),
                new ContextMenu(), new MenuItem(), new ToolTip(), new ScrollBar(),
            };
            foreach (var c in controls)
            {
                c.ApplyTemplate();
                c.Measure(new Size(40, 40));
            }
            var sv = new ScrollViewer { Content = new Grid() };
            sv.Measure(new Size(100, 100));
        }
        catch { /* the warm-up is optional */ }
    }
}
