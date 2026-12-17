using System;
using System.Diagnostics;
using System.Windows;
using Quai.Core;
using Quai.Services;
using Quai.Views;

namespace Quai;

public partial class App : Application
{
    public static readonly Stopwatch Clock = Stopwatch.StartNew();
    public static bool StartedAtLogon { get; private set; }
    public static bool Secondary { get; private set; }
    public static bool UseSingleInstance { get; set; }
    /// <summary>Dossier (ou « dossier|fichier ») demandé en ligne de commande : <c>Quai.exe C:\dossier</c>, <c>Quai.exe /select,C:\x\f.txt</c>.</summary>
    public static string? StartPath { get; private set; }

    internal static string? ParseStartPath(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i].Trim('"');
            if (a.StartsWith("--")) { if (a is "--bench" or "--out" or "--shellmenu" or "--theme" or "--view" or "--show") i++; continue; }
            if (a.StartsWith("/select,", StringComparison.OrdinalIgnoreCase))
            {
                string f = a.Substring(8).Trim('"');
                if (f.Length == 0 && i + 1 < args.Length) f = args[++i].Trim('"');
                var dir = System.IO.Path.GetDirectoryName(f);
                return dir == null ? f : dir + "|" + System.IO.Path.GetFileName(f);
            }
            if (a.StartsWith("/")) continue; // /e, /root, /n… (options de l'Explorateur : ignorées)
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
        // Options de développement : fenêtre sur l'écran secondaire, réglages en lecture seule.
        Secondary = Array.IndexOf(e.Args, "--secondary") >= 0 || Array.IndexOf(e.Args, "--bench") >= 0 || Array.IndexOf(e.Args, "--shellmenu") >= 0;
        AppSettings.ReadOnly = Secondary;
        StartPath = ParseStartPath(e.Args);
        AppSettings.Load();
        {   // options de test : ne modifient jamais les réglages (ReadOnly)
            int t = Array.IndexOf(e.Args, "--theme"); if (t >= 0 && t + 1 < e.Args.Length && Secondary) AppSettings.Current.Theme = e.Args[t + 1];
            int v = Array.IndexOf(e.Args, "--view"); if (v >= 0 && v + 1 < e.Args.Length && Secondary) AppSettings.Current.View = e.Args[v + 1];
        }
        ColumnModel.LoadFromSettings();
        Mark("settings"); Skin.ApplyFromSettings(); Mark("skin");
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) =>
        {
            if (AppSettings.Current.Theme == "system") Dispatcher.BeginInvoke(Skin.ApplyFromSettings);
        };
        DispatcherUnhandledException += (_, ex) =>
        {
            try { Toast.Show("Erreur inattendue : " + ex.Exception.Message, true); } catch { }
            ex.Handled = true;
        };
        var w = new MainWindow(); Mark("ctor");
        MainWindow = w;
        w.Show(); Mark("shown");
        if (UseSingleInstance)
            SingleInstance.Listen(text => Dispatcher.BeginInvoke(() => w.OpenFromOutside(text)));
        if (!Secondary && AppSettings.Current.DefaultHandler) _ = System.Threading.Tasks.Task.Run(DefaultHandlerSelfHeal);
        TrimWhenIdle();
    }

    /// <summary>Si Quai est le programme par défaut des dossiers mais que l'exécutable a été déplacé, remet à jour le chemin (uniquement dans nos propres clés).</summary>
    private static void DefaultHandlerSelfHeal()
    {
        try
        {
            var h = new DefaultHandler();
            string? exe = Environment.ProcessPath;
            if (exe != null && h.IsEnabled() && h.RegisteredCommand() != DefaultHandler.CommandFor(exe)) h.Enable(exe);
        }
        catch { }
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
