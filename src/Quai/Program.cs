using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Quai.Services;

namespace Quai;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // "Quai.exe --admin-delete "path"…": the elevated helper of "Try again as administrator" (see AdminOps). No window.
        int ad = Array.IndexOf(args, AdminOps.Flag);
        if (ad >= 0) return AdminOps.Delete(args.Skip(ad + 1));
        // "Quai.exe --cleanup": removes every registry entry Quai may have created (Windows startup, default folder handler). Used by uninstall.
        if (Array.IndexOf(args, "--cleanup") >= 0)
        {
            new DefaultHandler().Disable();
            StartupRegistration.Set(false);
            return 0;
        }
        // "Quai.exe --repair-folder-handler": if "Open folders with Quai" is on, points its keys at this exe and adds what older versions lacked (no window).
        if (Array.IndexOf(args, "--repair-folder-handler") >= 0)
        {
            var h = new DefaultHandler();
            h.RemoveOneDriveRootVerbs();
            string? exe = Environment.ProcessPath;
            return exe != null && h.IsEnabled() && h.Enable(exe) ? 0 : 1;
        }
        // "Quai.exe --terminus-test <suffix> [program.exe] --out file": tests the Terminus channel against a TEST instance of Terminus
        // (its own data folder and pipe, never the user's), and asks it to close that program if it runs. No window.
        int tt = Array.IndexOf(args, "--terminus-test");
        if (tt >= 0 && tt + 1 < args.Length && args[tt + 1].Length > 0)
        {
            Quai.Services.TerminusBridge.TestSuffix = args[tt + 1];
            int o = Array.IndexOf(args, "--out");
            var sb = new System.Text.StringBuilder();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var proof = Quai.Services.TerminusBridge.Detect();
            sb.AppendLine($"detect: {(proof == null ? "not Terminus" : $"Terminus {proof.Version} pid {proof.Pid}")} ({sw.ElapsedMilliseconds} ms)");
            if (proof != null && tt + 2 < args.Length && !args[tt + 2].StartsWith("--"))
                foreach (var p in Quai.Core.RunningPrograms.From(args[tt + 2]))
                    sb.AppendLine($"close {p.Name}#{p.Pid}: {Quai.Services.TerminusBridge.CloseAsync(p).GetAwaiter().GetResult()} still_running={Quai.Core.RunningPrograms.StillSame(p)}");
            if (o >= 0 && o + 1 < args.Length) System.IO.File.WriteAllText(args[o + 1], sb.ToString());
            return 0;
        }
        // "Quai.exe --install-version 0.2.0 [--out file]": installs a published version without opening a window (scripting, tests).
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
        if (!testing && !SingleInstance.TryBecomeFirst(App.ParseStartPath(args))) return 0;
        Quai.App.UseSingleInstance = !testing;

        // The first WPF control created loads the theme dictionaries and presentation assemblies (about 150-250 ms).
        // Do it on a side thread while the main thread reads the settings and the skin.
        var warm = new Thread(WarmUp) { IsBackground = true, Name = "warmup", Priority = ThreadPriority.AboveNormal };
        warm.SetApartmentState(ApartmentState.STA);
        warm.Start();

        if (Environment.GetEnvironmentVariable("QUAI_SOFT") == "1") System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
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
