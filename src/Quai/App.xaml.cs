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

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        StartedAtLogon = Array.IndexOf(e.Args, "--startup") >= 0;
        AppSettings.Load();
        ColumnModel.LoadFromSettings();
        Skin.ApplyFromSettings();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) =>
        {
            if (AppSettings.Current.Theme == "auto") Dispatcher.BeginInvoke(Skin.ApplyFromSettings);
        };
        DispatcherUnhandledException += (_, ex) =>
        {
            try { Toast.Show("Erreur inattendue : " + ex.Exception.Message, true); } catch { }
            ex.Handled = true;
        };
        var w = new MainWindow();
        MainWindow = w;
        w.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppSettings.Save();
        base.OnExit(e);
    }
}
