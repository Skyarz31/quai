using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Quai;

public static class Program
{
    [STAThread]
    public static int Main()
    {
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
