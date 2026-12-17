using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Quai.Native;

namespace Quai.Views;

/// <summary>
/// Mode de mesure en ligne de commande (docs/PERF.md) :
///   Quai.exe --bench &lt;dossier&gt; [--out fichier]   ouvre le dossier, écrit les temps, la mémoire, puis quitte.
///   Quai.exe --shellmenu &lt;chemin&gt; [--out fichier]  liste les entrées du menu contextuel natif, puis quitte.
/// </summary>
internal static class MemoryInfo
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct PMC2
    {
        public uint cb, PageFaultCount;
        public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage, PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }
    [System.Runtime.InteropServices.DllImport("psapi.dll")]
    private static extern bool GetProcessMemoryInfo(IntPtr h, out PMC2 c, uint cb);

    /// <summary>Working set privé (ce que le Gestionnaire des tâches affiche comme « Mémoire »).</summary>
    public static double PrivateWorkingSetMb()
    {
        var c = new PMC2 { cb = (uint)System.Runtime.InteropServices.Marshal.SizeOf<PMC2>() };
        return GetProcessMemoryInfo(Process.GetCurrentProcess().Handle, out c, c.cb) ? (double)(ulong)c.PrivateWorkingSetSize / 1048576.0 : -1;
    }
}

internal static class Bench
{
    public static void Run(MainWindow window, FolderView view)
    {
        var args = Environment.GetCommandLineArgs();
        string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        string? bench = Arg("--bench"), shell = Arg("--shellmenu");
        if (bench == null && shell == null) return;
        string outFile = Arg("--out") ?? Path.Combine(Path.GetTempPath(), "quai-bench.txt");
        double startupMs = App.Clock.Elapsed.TotalMilliseconds;
        double sinceProcessMs = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;

        if (bench != null)
        {
            view.LoadCompleted += OnDone;
            view.Load(bench);

            void OnDone()
            {
                view.LoadCompleted -= OnDone;
                double firstPaint = view.LastFirstPaintMs, complete = view.LastCompleteMs;
                int items = view.TotalCount;
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                t.Tick += (_, _) =>
                {
                    t.Stop();
                    var p = Process.GetCurrentProcess();
                    var sb = new StringBuilder();
                    sb.AppendLine($"folder={bench}");
                    sb.AppendLine($"items={items}");
                    sb.AppendLine($"window_loaded_ms={startupMs:F0}");
                    sb.AppendLine("marks=" + string.Join(" ", App.Marks));
                    sb.AppendLine($"since_process_start_ms={sinceProcessMs:F0}");
                    sb.AppendLine($"private_ws_mb_after_5s={MemoryInfo.PrivateWorkingSetMb():F1}");
                    sb.AppendLine($"first_paint_ms={firstPaint:F1}");
                    sb.AppendLine($"complete_ms={complete:F1}");
                    sb.AppendLine($"private_mb_after_5s={p.PrivateMemorySize64 / 1048576.0:F1}");
                    sb.AppendLine($"working_set_mb_after_5s={p.WorkingSet64 / 1048576.0:F1}");
                    File.WriteAllText(outFile, sb.ToString());
                    Application.Current.Shutdown();
                };
                t.Start();
            }
        }
        else if (shell != null)
        {
            _ = Task(shell, window, outFile);
        }
    }

    private static async System.Threading.Tasks.Task Task(string path, MainWindow window, string outFile)
    {
        var sw = Stopwatch.StartNew();
        var m = await ShellContextMenu.CreateAsync(new[] { path }, Directory.Exists(path) && false, false, window.Handle);
        var sb = new StringBuilder();
        sb.AppendLine($"path={path}");
        sb.AppendLine($"native_menu_ms={sw.ElapsedMilliseconds}");
        if (m == null) sb.AppendLine("menu=null");
        else
        {
            void Dump(System.Collections.Generic.List<NativeMenuItem> items, int depth)
            {
                foreach (var i in items)
                {
                    sb.AppendLine(new string(' ', depth * 2) + (i.Separator ? "-----" : $"{i.Text}  [{i.Verb}]"));
                    Dump(i.Children, depth + 1);
                }
            }
            Dump(m.Items, 0);
            m.DisposeAsync();
        }
        File.WriteAllText(outFile, sb.ToString());
        Application.Current.Shutdown();
    }
}
