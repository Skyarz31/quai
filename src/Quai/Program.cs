using System;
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
        // « Quai.exe --cleanup » : retire toutes les entrées de registre que Quai a pu créer (démarrage de Windows, dossier par défaut). Utilisé par la désinstallation.
        if (Array.IndexOf(args, "--cleanup") >= 0)
        {
            new DefaultHandler().Disable();
            StartupRegistration.Set(false);
            return 0;
        }
        // Instance unique (sauf modes de test, « --new-instance » et lancement au démarrage de Windows sans chemin) : un 2e lancement confie son dossier à la fenêtre ouverte.
        bool testing = Array.IndexOf(args, "--secondary") >= 0 || Array.IndexOf(args, "--bench") >= 0 || Array.IndexOf(args, "--shellmenu") >= 0 || Array.IndexOf(args, "--new-instance") >= 0;
        if (!testing && !SingleInstance.TryBecomeFirst(App.ParseStartPath(args))) return 0;
        Quai.App.UseSingleInstance = !testing;

        // Le premier contrôle WPF créé charge les dictionnaires de thème et les assemblies de présentation (≈ 150–250 ms).
        // On le fait sur un thread annexe pendant que le thread principal lit les réglages et le skin.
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
        catch { /* l'échauffement est facultatif */ }
    }
}
