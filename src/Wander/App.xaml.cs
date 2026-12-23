using System;
using System.Diagnostics;
using System.Windows;
using Wander.Core;
using Wander.Services;
using Wander.Views;

namespace Wander;

public partial class App : Application
{
    public static readonly Stopwatch Clock = Stopwatch.StartNew();
    public static bool StartedAtLogon { get; private set; }
    public static bool Secondary { get; private set; }
    public static bool UseSingleInstance { get; set; }
    /// <summary>Set in the administrator companion: the Wander.exe it works for. It has no main window.</summary>
    internal static string? CompanionFor;
    /// <summary>Wander is really closing (Quit, restart, update, end of session): otherwise closing the window may keep it ready near the clock.</summary>
    internal static bool Quitting;
    private static TrayIcon? _tray;

    /// <summary>Closing the window hides it instead (setting "Stay ready in the background"). Not for a "New window": nothing could bring it back.</summary>
    internal static bool StaysReady => !Quitting && (Secondary ? Environment.GetEnvironmentVariable("WANDER_READY_TEST") != null : UseSingleInstance && AppSettings.Current.StayReady);

    public static void Quit()
    {
        Quitting = true;
        FileDialogWindow.GiveAllBack();
        foreach (Window w in Current.Windows) if (!ReferenceEquals(w, Current.MainWindow)) w.Close();
        if (Current.MainWindow is { } m) m.Close();
        Current.Shutdown();
    }

    /// <summary>The icon near the clock follows the setting.</summary>
    internal static void SyncBackground()
    {
        if (StaysReady && _tray == null) _tray = new TrayIcon(() => (Current.MainWindow as MainWindow)?.OpenFromOutside(""), folder => (Current.MainWindow as MainWindow)?.OpenFromOutside(folder), Quit);
        else if (!StaysReady) { _tray?.Dispose(); _tray = null; }
    }

    private void StartCompanion()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        AdminCompanion.Acting += (request, answer, asker) => Dispatcher.BeginInvoke(() => AdminNotice.Show(request, answer, asker));
        if (AdminCompanion.TestSuffix.Length == 0 || Environment.GetEnvironmentVariable("WANDER_COMPANION_ASK") == "1")
            AdminCompanion.Confirm = (request, asker) => Dispatcher.Invoke(() => AdminConfirm.Ask(request, asker));
        AdminCompanion.Serve(CompanionFor!, System.Threading.CancellationToken.None);
        if (AdminCompanion.TestSuffix.Length == 0)
        {
            DialogCatcher.Filter = Elevation.IsElevated;
            DialogCatcher.Caught += d => FileDialogWindow.Answer(d, Dispatcher);
            HiddenWindows.GuardAllowed = true;
            HiddenWindows.GiveBackOrphans();
            DialogCatcher.Start();
        }
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        t.Tick += (_, _) => { t.Stop(); Trim(); };
        t.Start();
    }
    /// <summary>Folder (or "folder|file") requested on the command line: <c>Wander.exe C:\folder</c>, <c>Wander.exe /select,C:\x\f.txt</c>.</summary>
    public static string? StartPath { get; private set; }

    internal static string? ParseStartPath(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i].Trim('"');
            if (a.StartsWith("--")) { if (a is "--bench" or "--out" or "--shellmenu" or "--theme" or "--view" or "--show" or "--wait-pid" or "--install-version") i++; continue; }
            if (a.StartsWith("/select,", StringComparison.OrdinalIgnoreCase))
            {
                string f = a.Substring(8).Trim('"');
                if (f.Length == 0 && i + 1 < args.Length) f = args[++i].Trim('"');
                var dir = System.IO.Path.GetDirectoryName(f);
                return dir == null ? f : dir + "|" + System.IO.Path.GetFileName(f);
            }
            if (a.StartsWith("/")) continue; /// ignore Explorer options (/e, /root, /n…)
            // Windows writes a drive as "C:\", where the \" stands for a quote: what arrives is C:" and C: alone is the current folder of that drive, not its root
            if (a.Length == 2 && a[1] == ':') return a + "\\";
            if (a.Length > 0) return a;
        }
        return null;
    }

    public static readonly System.Collections.Generic.List<string> Marks = new();
    public static void Mark(string what) => Marks.Add($"{what}={Clock.Elapsed.TotalMilliseconds:F0}");

    protected override void OnStartup(StartupEventArgs e)
    {
        Mark("onstartup"); base.OnStartup(e); Mark("base");
        StartedAtLogon = Array.IndexOf(e.Args, "--startup") >= 0;
        // Development options: window on the secondary screen, read-only settings.
        Secondary = Array.IndexOf(e.Args, "--secondary") >= 0 || Array.IndexOf(e.Args, "--bench") >= 0 || Array.IndexOf(e.Args, "--shellmenu") >= 0;
        AppSettings.ReadOnly = Secondary || CompanionFor != null;
        if (Secondary && Environment.GetEnvironmentVariable("WANDER_COMPANION_TEST") is { Length: > 0 } ct) AdminCompanion.TestSuffix = "." + ct;
        Wander.Native.WindowFx.RegisterCaptionCommands();
        Wander.Services.AppIcon.Register();
        Wander.Views.Skin.RegisterGauge();
        StartPath = ParseStartPath(e.Args);
        CrashGuard.Watch(this);
        AppSettings.Load();
        {   // test options: never modify the settings (ReadOnly)
            int t = Array.IndexOf(e.Args, "--theme"); if (t >= 0 && t + 1 < e.Args.Length && Secondary) AppSettings.Current.Theme = e.Args[t + 1];
            int v = Array.IndexOf(e.Args, "--view"); if (v >= 0 && v + 1 < e.Args.Length && Secondary) AppSettings.Current.View = e.Args[v + 1];
        }
        Loc.Init(Secondary && Environment.GetEnvironmentVariable("WANDER_LANG_TEST") is { Length: > 0 } lang ? lang : AppSettings.Current.Language);
        ColumnModel.LoadFromSettings();
        Mark("settings"); Skin.ApplyFromSettings(); Mark("skin");
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) =>
        {
            if (AppSettings.Current.Theme == "system") Dispatcher.BeginInvoke(Skin.ApplyFromSettings);
        };
        if (CompanionFor != null) { StartCompanion(); CrashGuard.Started(); return; }
        SessionEnding += (_, _) => Quitting = true;
        if (!Secondary && Environment.ProcessPath is { } self) FormerName.TakeOverRegistry(self);
        Wander.Services.IconCache.WarmStartup();
        var w = new MainWindow(); Mark("ctor");
        MainWindow = w;
        if (!(StartedAtLogon && StaysReady && StartPath == null)) w.Show();   // with Windows: ready, without a window
        Mark("shown");
        CrashGuard.Started();
        AppSettings.SaveFailed += why => Dispatcher.BeginInvoke(() => Toast.Show(Tr("Your settings cannot be saved: {0} Click here for the check-up.", why), true, 12, () => SettingsDialog.Show(w, "checkup")));
        SyncBackground();
        TaskbarMenu.Update();
        AppSettings.Changed += TaskbarMenu.Update;
        if (UseSingleInstance)
            SingleInstance.Listen(text => Dispatcher.BeginInvoke(() => w.OpenFromOutside(text)));
        if (!Secondary && AppSettings.Current.DefaultHandler) _ = System.Threading.Tasks.Task.Run(DefaultHandlerSelfHeal);
        // programs that run explorer.exe themselves: their Explorer window becomes a Wander tab (only while Wander is the default)
        Wander.Services.ExplorerCatcher.Caught += (folder, select) => Dispatcher.BeginInvoke(() => w.OpenFromOutside(select == null ? folder : folder + "|" + select));
        Wander.Services.WinEKey.Pressed += () => Dispatcher.BeginInvoke(() => w.OpenFromOutside(""));
        Wander.Services.DesktopClicks.Picked += pick => Dispatcher.BeginInvoke(() => DesktopMenu.Show(w, pick));
        void SyncCatcher()
        {
            bool on = SystemWatch.Leading && (Secondary ? Environment.GetEnvironmentVariable("WANDER_CATCH_TEST") != null : AppSettings.Current.DefaultHandler);
            if (on) { Wander.Services.ExplorerCatcher.Start(); Wander.Services.WinEKey.Start(); }
            else { Wander.Services.ExplorerCatcher.Stop(); Wander.Services.WinEKey.Stop(); }
            if (SystemWatch.Leading && (Secondary ? Environment.GetEnvironmentVariable("WANDER_DESKTOP_TEST") != null : AppSettings.Current is { DefaultHandler: true, DesktopMenu: true })) Wander.Services.DesktopClicks.Start();
            else Wander.Services.DesktopClicks.Stop();
        }
        AppSettings.Changed += SyncCatcher;
        // the Windows Open / Save as windows of other programs: Wander shows its own instead
        Wander.Services.DialogCatcher.Caught += d => FileDialogWindow.Answer(d, Dispatcher);
        HiddenWindows.GuardAllowed = true;
        w.Closed += (_, _) => FileDialogWindow.GiveAllBack();
        if (Secondary && uint.TryParse(Environment.GetEnvironmentVariable("WANDER_DIALOG_TEST"), out uint testPid)) Wander.Services.DialogCatcher.OnlyProcess = testPid;
        void SyncDialogs()
        {
            bool on = SystemWatch.Leading && (Secondary ? Wander.Services.DialogCatcher.OnlyProcess != 0 : AppSettings.Current.WanderFileDialogs);
            if (on) Wander.Services.DialogCatcher.Start(); else Wander.Services.DialogCatcher.Stop();
        }
        AppSettings.Changed += SyncDialogs;
        // one Wander at a time answers for Windows, however many run
        SystemWatch.Start(SingleInstance.Id + ".watch" + (Secondary ? ".test" + Wander.Services.DialogCatcher.OnlyProcess : ""), () => { HiddenWindows.GiveBackOrphans(); Dispatcher.BeginInvoke(() => { SyncCatcher(); SyncDialogs(); }); });
        if (UseSingleInstance) _ = Leftovers.StopAllAsync();
        TrimWhenIdle();
    }

    /// <summary>If Wander is the default folder handler but the executable was moved, updates the path (our own keys only).</summary>
    private static void DefaultHandlerSelfHeal()
    {
        try
        {
            var h = new DefaultHandler();
            string? exe = Environment.ProcessPath;
            h.RemoveOneDriveRootVerbs();   // added by 0.3.23, useless: taken back
            if (exe != null && h.IsEnabled() && (h.RegisteredCommand() != DefaultHandler.CommandFor(exe) || h.NamedVerbsNeedRepair(exe))) h.Enable(exe);
        }
        catch { }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr h, IntPtr min, IntPtr max);

    /// <summary>
    /// After startup (and each time the window is minimized), hands back to Windows the startup memory pages
    /// that are no longer needed: the private working set drops to about 30-40 MB and only grows back with use.
    /// </summary>
    private void TrimWhenIdle()
    {
        var t = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) => { t.Stop(); Trim(); };
        t.Start();
        MainWindow.StateChanged += (_, _) => { if (MainWindow.WindowState == WindowState.Minimized) Trim(); };
    }

    internal static void Trim()
    {
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        Wander.Services.WinEKey.Stop();
        Wander.Services.DesktopClicks.Stop();
        Wander.Services.ExplorerCatcher.Stop();   // shows again a window it was still looking at
        AppSettings.Save();
        base.OnExit(e);
    }
}
