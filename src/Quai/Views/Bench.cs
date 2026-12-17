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
/// Command-line measurement mode (docs/PERF.md):
///   Quai.exe --bench &lt;folder&gt; [--out file]   opens the folder, writes the timings and memory, then exits.
///   Quai.exe --shellmenu &lt;path&gt; [--out file]  lists the native context menu entries, then exits.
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

    /// <summary>Private working set (what Task Manager shows as "Memory").</summary>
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
            var idleClock = Stopwatch.StartNew();
            view.LoadCompleted += () => window.Dispatcher.InvokeAsync(() => _idleReport = $"load_to_ui_idle_ms={idleClock.Elapsed.TotalMilliseconds:F0}", DispatcherPriority.ApplicationIdle);
            view.LoadCompleted += OnDone;
            view.Load(bench);

            void OnDone()
            {
                view.LoadCompleted -= OnDone;
                _ = ClickBench(window, view);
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
                    sb.AppendLine(_idleReport);
                    sb.AppendLine(_clickReport);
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

    private static string _clickReport = "";
    private static string _idleReport = "";

    /// <summary>Selects ten items one after the other and times how long the UI thread needs to handle and draw each one (the "click" lag).</summary>
    private static async System.Threading.Tasks.Task ClickBench(MainWindow window, FolderView view)
    {
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var names = view.ShownItems.Take(10).Select(i => i.Name).ToList();
        var times = new System.Collections.Generic.List<double>();
        foreach (var n in names)
        {
            var sw = Stopwatch.StartNew();
            view.SelectByName(n);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            times.Add(sw.Elapsed.TotalMilliseconds);
        }
        _clickReport = "select_to_idle_ms=" + string.Join(" ", times.Select(t => t.ToString("F1")));
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        _clickReport += "\n" + view.BandSelfTest();
        // navigation: how long from "open this folder" until the UI thread is idle again (rows laid out, icons requested), in one warm process
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var seq = new[] { Path.Combine(home, "Desktop"), Path.Combine(home, "Downloads"), @"C:\Windows\System32", @"C:\Windows", @"C:\Program Files", Path.Combine(home, @"AppData\Local"),
                          Path.Combine(home, "Documents"), Path.Combine(home, "OneDrive"), Path.Combine(home, "Desktop"), @"C:\Windows\System32", @"C:\Windows" };
        var nav = new System.Collections.Generic.List<string>();
        foreach (var d in seq)
        {
            if (!Directory.Exists(d)) continue;
            var done = new System.Threading.Tasks.TaskCompletionSource();
            void H() { view.LoadCompleted -= H; done.TrySetResult(); }
            view.LoadCompleted += H;
            var sw = Stopwatch.StartNew();
            view.Load(d);
            await done.Task;
            double loaded = sw.Elapsed.TotalMilliseconds;
            var lsw = Stopwatch.StartNew();
            window.UpdateLayout();
            string lay = lsw.Elapsed.TotalMilliseconds.ToString("F0");
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            double render = sw.Elapsed.TotalMilliseconds;
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
            double input = sw.Elapsed.TotalMilliseconds;
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            nav.Add($"{Path.GetFileName(d)}={loaded:F0}/layout{lay}/{render:F0}/{input:F0}/{sw.Elapsed.TotalMilliseconds:F0}");
        }
        {
            var items = view.ShownItems.Take(60).ToList();
            var csw = Stopwatch.StartNew();
            var rows = items.Select(_ => new FileRow()).ToList();
            double create = csw.Elapsed.TotalMilliseconds;
            csw.Restart();
            var host = new System.Windows.Controls.StackPanel();
            for (int i = 0; i < rows.Count; i++) { rows[i].DataContext = items[i]; host.Children.Add(rows[i]); }
            double bind = csw.Elapsed.TotalMilliseconds;
            csw.Restart();
            host.Measure(new Size(1000, 100000)); host.Arrange(new Rect(0, 0, 1000, 100000));
            double measure = csw.Elapsed.TotalMilliseconds;
            _clickReport += $"\nrow_cost_60_ms: create={create:F0} bind={bind:F0} measure_arrange={measure:F0}";
        }
        _clickReport += "\nnav_loaded/render/input/idle_ms=" + string.Join(" ", nav);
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
