using System;
using System.Diagnostics;
using System.Windows;
using Quai.Core;
using Quai.Views;

namespace Quai;

public partial class App : Application
{
    public static readonly Stopwatch Clock = Stopwatch.StartNew();
    public static bool StartedAtLogon { get; private set; }
    public static bool Secondary { get; private set; }
    public static readonly System.Collections.Generic.List<string> Marks = new();
    public static void Mark(string what) => Marks.Add($"{what}={Clock.Elapsed.TotalMilliseconds:F0}");

    protected override void OnStartup(StartupEventArgs e)
    {
        Mark("onstartup"); base.OnStartup(e); Mark("base");
        StartedAtLogon = Array.IndexOf(e.Args, "--startup") >= 0;
        // Options de développement : fenêtre sur l'écran secondaire, réglages en lecture seule.
        Secondary = Array.IndexOf(e.Args, "--secondary") >= 0 || Array.IndexOf(e.Args, "--bench") >= 0 || Array.IndexOf(e.Args, "--shellmenu") >= 0;
        AppSettings.ReadOnly = Secondary;
        AppSettings.Load();
        ColumnModel.LoadFromSettings();
        Mark("settings"); Skin.ApplyFromSettings(); Mark("skin");
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) =>
        {
            if (AppSettings.Current.Theme == "auto") Dispatcher.BeginInvoke(Skin.ApplyFromSettings);
        };
        DispatcherUnhandledException += (_, ex) =>
        {
            try { Toast.Show("Erreur inattendue : " + ex.Exception.Message, true); } catch { }
            ex.Handled = true;
        };
        var w = new MainWindow(); Mark("ctor");
        MainWindow = w;
        w.Show(); Mark("shown");
        TrimWhenIdle();
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr h, IntPtr min, IntPtr max);

    /// <summary>
    /// Après le démarrage (puis à chaque réduction de la fenêtre), on rend à Windows les pages mémoire du démarrage
    /// qui ne servent plus : le working set privé tombe à ≈ 30–40 Mo et remonte seulement avec l'usage.
    /// </summary>
    private void TrimWhenIdle()
    {
        var t = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) => { t.Stop(); Trim(); };
        t.Start();
        MainWindow.StateChanged += (_, _) => { if (MainWindow.WindowState == WindowState.Minimized) Trim(); };
    }

    private static void Trim()
    {
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppSettings.Save();
        base.OnExit(e);
    }
}
