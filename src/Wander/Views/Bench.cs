using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Wander.Core;
using Wander.Native;

namespace Wander.Views;

/// <summary>
/// Command-line measurement mode (docs/PERF.md):
///   Wander.exe --bench &lt;folder&gt; [--out file]   opens the folder, writes the timings and memory, then exits.
///   Wander.exe --shellmenu &lt;path&gt; [--out file]  lists the native context menu entries, then exits.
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
        string outFile = Arg("--out") ?? Path.Combine(Path.GetTempPath(), "wander-bench.txt");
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
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Environment.GetEnvironmentVariable("WANDER_MENU_TEST") is { Length: > 0 } || Environment.GetEnvironmentVariable("WANDER_OPENWITH_TEST") != null ? 40 : Environment.GetEnvironmentVariable("WANDER_CATCH_TEST") != null ? 30 : 5) };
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

    private static System.Collections.Generic.IEnumerable<T> FindAll<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var x in FindAll<T>(c)) yield return x;
        }
    }

    private static string _clickReport = "";
    private static string _idleReport = "";

    /// <summary>Selects ten items one after the other and times how long the UI thread needs to handle and draw each one (the "click" lag).</summary>
    /// <summary>
    /// Running programs, on real processes started by the test: [0] a running exe (console, no window), [1] a copy with the same name
    /// that does not run, [2] a running exe of another project, [3] a copy of it that does not run, [4] a running exe with a window.
    /// </summary>
    private static async System.Threading.Tasks.Task<string> ProgramsTest(MainWindow window, string[] a)
    {
        var sb = new System.Text.StringBuilder("programs_test:");
        string D(System.Collections.Generic.IEnumerable<RunningProgram> l) => "[" + string.Join(", ", l.Select(r => $"{r.Name}#{r.Pid} close={r.CanClose}{(r.CanClose ? "" : " why=" + r.NotClosableWhy)}")) + "]";
        var sw = Stopwatch.StartNew();
        var running = RunningPrograms.From(a[0]);
        sb.Append($"\n  running_exe: {D(running)} ({sw.ElapsedMilliseconds} ms)");
        sb.Append($"\n  same_name_copy_not_running: {D(RunningPrograms.From(a[1]))}");
        sw.Restart();
        sb.Append($"\n  its_folder: {D(RunningPrograms.From(Path.GetDirectoryName(a[0])!))} ({sw.ElapsedMilliseconds} ms)");
        sb.Append($"\n  its_parent_folder: {D(RunningPrograms.From(Path.GetDirectoryName(Path.GetDirectoryName(a[0]))!))}");
        sb.Append($"\n  terminus_running: {D(RunningPrograms.From(a[2]))}");
        sb.Append($"\n  terminus_other_copy: {D(RunningPrograms.From(a[3]))}");
        sb.Append($"\n  windows_explorer: {D(RunningPrograms.From(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")))}");
        sb.Append($"\n  svchost: {D(RunningPrograms.From(Path.Combine(Environment.SystemDirectory, "svchost.exe")).Take(2))}");
        sb.Append($"\n  wander_itself: {D(RunningPrograms.From(Environment.ProcessPath!))}");
        // right-click menu: "Close the program" only for a program that runs from this very file, never for one of Windows
        FileItem FI(string p) => new FileItem(Path.GetDirectoryName(p)!, Path.GetFileName(p), Directory.Exists(p));
        string Has(string p) => window.ItemMenuForTest(new System.Collections.Generic.List<FileItem> { FI(p) }).FirstOrDefault(h => h.StartsWith("Close the") || h.StartsWith("Fermer")) ?? "-";
        sb.Append($"\n  menu: running_exe={Has(a[0])} | copy={Has(a[1])} | folder={Has(Path.GetDirectoryName(a[0])!)} | terminus={Has(a[2])} | terminus_copy={Has(a[3])} | explorer={Has(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))}");
        // the check made before deleting (Del key, menu)
        var pre = MainWindow.RunningBlockers(new System.Collections.Generic.List<FileItem> { FI(a[0]), FI(a[1]), FI(Path.GetDirectoryName(a[0])!) });
        sb.Append($"\n  before_delete_blockers: {string.Join(" | ", pre.Select(p => p.Name + ": " + p.Reason))}");
        // deleting the running exe: what Windows says, and how Wander explains it
        Problem? pr = null;
        try { File.Delete(a[0]); sb.Append("\n  delete_while_running: deleted?!"); }
        catch (Exception ex) { pr = FileProblem.Diagnose(a[0], ex); sb.Append($"\n  delete_while_running: win32={FileProblem.Win32Code(ex)}\n    reason: {pr.Reason}\n    why: {pr.Why}\n    what: {pr.Suggestion}\n    admin_offered={pr.AdminMayHelp} programs={pr.Running.Count}"); }
        if (pr != null)
        {
            string buttons = "";
            ProblemDialog.Inspect = w => { w.Show(); w.UpdateLayout(); buttons = string.Join(" | ", FindAll<System.Windows.Controls.Button>(w).Select(b => b.Content?.ToString())); w.Close(); };
            ProblemDialog.Show(window, "Delete", new[] { pr }, true, pr.AdminMayHelp);
            ProblemDialog.Inspect = null;
            sb.Append($"\n    dialog_buttons: {buttons}");
        }
        var folderPr = FileProblem.Diagnose(Path.GetDirectoryName(a[0])!, new IOException("not empty", unchecked((int)0x80070091)));
        sb.Append($"\n  delete_folder_while_running: reason: {folderPr.Reason} | programs={folderPr.Running.Count}");
        // closing: the windowed one asks politely and closes; the console one has no window, so only a (confirmed) forced stop works
        var win = RunningPrograms.From(a[4]);
        if (win.Count == 1) sb.Append($"\n  close_windowed: {await RunningPrograms.AskToCloseAsync(win[0])}");
        if (running.Count == 1)
        {
            sb.Append($"\n  close_console_politely: {await RunningPrograms.AskToCloseAsync(running[0], 1500)}");
            sb.Append($"\n  close_console_forced: {await RunningPrograms.ForceAsync(running[0])}");
            await System.Threading.Tasks.Task.Delay(300);
            try { File.Delete(a[0]); sb.Append($"\n  delete_after_close: ok exists={File.Exists(a[0])}"); }
            catch (Exception ex) { sb.Append($"\n  delete_after_close: FAILED {ex.Message}"); }
        }
        sb.Append($"\n  terminus_still_running: {RunningPrograms.From(a[2]).Count == 1}");
        return sb.ToString();
    }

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
        if (Environment.GetEnvironmentVariable("WANDER_MENU_TEST") is { Length: > 0 } menuTest)
        {
            // the real right-click on items of the bench folder: the Wander menu (complete at once), then "Show more options"
            await System.Threading.Tasks.Task.Delay(2500);
            foreach (var name in menuTest.Split(';'))
            {
                var it = view.ShownItems.FirstOrDefault(i => i.Name == name);
                if (it == null) { _clickReport += $"\nmenu_test {name}: not found"; continue; }
                view.SelectByName(name);
                var sw = Stopwatch.StartNew();
                var cm = await window.RightClickForTest(view, it);
                long build = sw.ElapsedMilliseconds;
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                long shown = sw.ElapsedMilliseconds;
                await System.Threading.Tasks.Task.Delay(300);
                var heads = cm?.Items.OfType<System.Windows.Controls.MenuItem>().Select(m => m.Header?.ToString() ?? "").ToList() ?? new();
                _clickReport += $"\nmenu_test {name}: open={cm?.IsOpen} built_ms={build - 100} shown_ms={shown - 100} items={heads.Count} last=[{heads.LastOrDefault()}]";
                var more = cm?.Items.OfType<System.Windows.Controls.MenuItem>().LastOrDefault();
                if (cm != null) cm.IsOpen = false;
                await System.Threading.Tasks.Task.Delay(200);
                // "Show more options", as clicked: the full Windows menu, drawn by Wander, at the middle of the window
                var c = window.PointToScreen(new Point(window.ActualWidth / 2, window.ActualHeight / 4));
                var sw2 = Stopwatch.StartNew();
                var full = await window.MoreOptionsForTest(view, new System.Drawing.Point((int)c.X, (int)c.Y));
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                long t2 = sw2.ElapsedMilliseconds;
                await System.Threading.Tasks.Task.Delay(500);
                var fh = full?.Items.OfType<System.Windows.Controls.MenuItem>().Select(m => m.Header?.ToString()?.Replace("__", "_") ?? "").ToList() ?? new();
                _clickReport += $"\nmore_options {name}: open={full?.IsOpen} shown_ms={t2} entries={fh.Count}: {string.Join(" | ", fh)}";
                string shot = Environment.GetEnvironmentVariable("WANDER_MENU_SHOT") ?? "";
                if (shot.Length > 0 && full != null && PresentationSource.FromVisual(full) is System.Windows.Interop.HwndSource hs)
                {
                    File.WriteAllText(shot + "." + name + ".txt", hs.Handle.ToInt64().ToString());
                    await System.Threading.Tasks.Task.Delay(2500);
                }
                if (full != null) full.IsOpen = false;
                await System.Threading.Tasks.Task.Delay(300);
            }
        }
        if (Environment.GetEnvironmentVariable("WANDER_CATCH_TEST") != null)
        {
            var sw = Stopwatch.StartNew();
            Wander.Services.ExplorerCatcher.Caught += (f, sel) =>
            {
                long at = sw.ElapsedMilliseconds;
                void H()
                {
                    if (!string.Equals(view.Path, f, StringComparison.OrdinalIgnoreCase)) return;
                    view.LoadCompleted -= H;
                    window.Dispatcher.BeginInvoke(() => _clickReport += $"\ncaught: at={at}ms folder={f} select={sel ?? "-"} wander_shows={window.ActiveFolderForTest}", DispatcherPriority.ApplicationIdle);
                }
                view.LoadCompleted += H;
            };
            File.WriteAllText(Environment.GetEnvironmentVariable("WANDER_CATCH_TEST")!, "ready");
        }
        if (Environment.GetEnvironmentVariable("WANDER_SORT_TEST") is { Length: > 0 } sortTest)
        {
            // a sort chosen in the Recycle Bin stays there: other folders keep their own (name by default)
            async System.Threading.Tasks.Task Go(string p)
            {
                var done = new System.Threading.Tasks.TaskCompletionSource();
                void H() => done.TrySetResult();
                view.LoadCompleted += H; view.Load(p);
                await System.Threading.Tasks.Task.WhenAny(done.Task, System.Threading.Tasks.Task.Delay(8000));
                view.LoadCompleted -= H;
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }
            string S() => $"{view.SortColumn}{(view.SortDescending ? " desc" : "")} first=[{string.Join(", ", view.ShownItems.Take(3).Select(i => i.Name))}]";
            await Go(FolderReader.RecycleBin); string bin0 = S();
            view.SetSort("deleted", true); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); string bin1 = S();
            await Go(sortTest); string other = S();
            view.SetSort("date", true); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); string other1 = S();
            await Go(FolderReader.RecycleBin); string binAgain = S();
            await Go(sortTest); string otherAgain = S();
            _clickReport += $"\nsort_test: bin_before={bin0}\n  bin_sorted_by_date_deleted={bin1}\n  other_folder={other}\n  other_sorted_by_date_modified={other1}\n  bin_again={binAgain}\n  other_again={otherAgain}";
        }
        if (Environment.GetEnvironmentVariable("WANDER_OPEN_TEST") is { Length: > 0 } openTest)
        {
            // opening a file no application opens: the "Open with" picker, never the Windows error box
            string chosen = "-";
            if (Environment.GetEnvironmentVariable("WANDER_OPEN_REAL") == null) Wander.Services.FileLauncher.ChooseAppHook = p => chosen = p;
            var err = Wander.Services.FileLauncher.Open(openTest);
            Wander.Services.FileLauncher.ChooseAppHook = null;
            _clickReport += $"\nopen_test: error={(err ?? "none")} open_with_picker_for={chosen}";
        }
        if (Environment.GetEnvironmentVariable("WANDER_OPENWITH_TEST") is { Length: > 0 } owTest)
        {
            // right-click on a file, "Open with": Wander's own submenu (applications with their icons), then a click on the first one.
            // The application is not started (LaunchHook), but the file's data object Windows needs is built.
            await System.Threading.Tasks.Task.Delay(2500);
            var it = view.ShownItems.FirstOrDefault(i => i.Name == owTest);
            if (it == null) _clickReport += $"\nopenwith_test: {owTest} not found";
            else
            {
                view.SelectByName(owTest);
                var cm = await window.RightClickForTest(view, it);
                await System.Threading.Tasks.Task.Delay(400);
                var ow = cm?.Items.OfType<System.Windows.Controls.MenuItem>().FirstOrDefault(m => m.Items.Count == 1 && (m.Items[0] as System.Windows.Controls.MenuItem)?.Header as string == "\u2026");
                if (ow == null) _clickReport += "\nopenwith_test: no Open with item";
                else
                {
                    var sw = Stopwatch.StartNew();
                    ow.IsSubmenuOpen = true;
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                    long ms = sw.ElapsedMilliseconds;
                    await System.Threading.Tasks.Task.Delay(600);
                    var lines = ow.Items.Cast<object>().Select(o => o is System.Windows.Controls.MenuItem m
                        ? $"{m.Header}{(m.InputGestureText is { Length: > 0 } g ? " (" + g + ")" : "")}{(m.Icon is System.Windows.Controls.Image ? " [icon]" : m.Icon != null ? " [glyph]" : " [no icon]")}{(m.Items.Count > 0 ? " > " + m.Items.Count + " apps" : "")}"
                        : "-----").ToList();
                    _clickReport += $"\nopenwith_test: header={ow.Header} submenu_ms={ms} open={ow.IsSubmenuOpen}\n  " + string.Join("\n  ", lines);
                    string shot = Environment.GetEnvironmentVariable("WANDER_MENU_SHOT") ?? "";
                    if (shot.Length > 0 && ow.Items.Count > 0 && PresentationSource.FromVisual((System.Windows.Media.Visual)ow.Items[0]) is System.Windows.Interop.HwndSource hs
                        && PresentationSource.FromVisual(cm!) is System.Windows.Interop.HwndSource hm)
                    {
                        File.WriteAllText(shot + ".openwith.txt", hm.Handle.ToInt64() + " " + hs.Handle.ToInt64());
                        await System.Threading.Tasks.Task.Delay(3000);
                    }
                    string launched = "-";
                    Wander.Services.OpenWithApps.LaunchHook = (a, p) => launched = $"{a.Name} <- {System.IO.Path.GetFileName(p)}";
                    if (ow.Items[0] is System.Windows.Controls.MenuItem firstApp) firstApp.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                    Wander.Services.OpenWithApps.LaunchHook = null;
                    _clickReport += $"\n  click_first_app: launch={launched}";
                }
                if (cm != null) cm.IsOpen = false;
            }
        }
        if (Environment.GetEnvironmentVariable("WANDER_PROGRAMS_TEST") is { Length: > 0 } progTest)
            _clickReport += "\n" + await ProgramsTest(window, progTest.Split(';'));
        {
            // in-place rename, then a click somewhere else in the window (the sidebar): the box must close and keep the typed name.
            // The commit is recorded here, nothing is renamed on disk.
            var v = view.ShownItems.Select(i => i.Visual).OfType<FileVisual>().FirstOrDefault();
            if (v != null)
            {
                string? committed = null; int cancelled = 0;
                v.BeginRename(n => committed = n, () => cancelled++);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                var box = FindAll<System.Windows.Controls.TextBox>(v).First(t => t.Visibility == Visibility.Visible);
                box.Text = "renamed-by-bench";
                var other = (UIElement)FindAll<Sidebar>(window).First();
                other.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent, Source = other });
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                _clickReport += $"\nrename_click_away: box_open={box.Visibility == Visibility.Visible} committed={committed ?? "none"} cancelled={cancelled}";
                if (box.Visibility == Visibility.Visible) { box.Text = v.DataContext is Wander.Core.FileItem fi ? fi.Name : ""; box.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, System.Windows.Input.Key.Escape) { RoutedEvent = UIElement.PreviewKeyDownEvent }); }
            }
        }
        // navigation: how long from "open this folder" until the UI thread is idle again (rows laid out, icons requested), in one warm process
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var seq = new[] { Path.Combine(home, "Desktop"), Path.Combine(home, "Downloads"), @"C:\Windows\System32", @"C:\Windows", @"C:\Program Files", Path.Combine(home, @"AppData\Local"),
                          Path.Combine(home, "Documents"), Path.Combine(home, "OneDrive"), Path.Combine(home, "Desktop"), @"C:\Windows\System32", @"C:\Windows" };
        // real drill-down and back-up in the benched folder, with a stall monitor on the UI thread
        string benchPath = view.Path;
        var subs = Directory.EnumerateDirectories(benchPath).Take(14).ToList();
        var seq2 = new System.Collections.Generic.List<(string Path, string? Select)>();
        foreach (var d in seq) seq2.Add((d, null));
        foreach (var sd in subs) { seq2.Add((sd, null)); seq2.Add((benchPath, Path.GetFileName(sd))); }
        double stallMax = 0; var stallClock = Stopwatch.StartNew(); double lastTick = 0;
        var stallTimer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(4) };
        stallTimer.Tick += (_, _) => { double n = stallClock.Elapsed.TotalMilliseconds; stallMax = Math.Max(stallMax, n - lastTick); lastTick = n; };
        lastTick = stallClock.Elapsed.TotalMilliseconds; stallTimer.Start();
        var nav = new System.Collections.Generic.List<string>();
        foreach (var (d, sel) in seq2)
        {
            if (!Directory.Exists(d)) continue;
            stallMax = 0; lastTick = stallClock.Elapsed.TotalMilliseconds;
            var done = new System.Threading.Tasks.TaskCompletionSource();
            void H() { view.LoadCompleted -= H; done.TrySetResult(); }
            view.LoadCompleted += H;
            var sw = Stopwatch.StartNew();
            view.Load(d, sel);
            double syncPart = sw.Elapsed.TotalMilliseconds;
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
            nav.Add($"{(sel != null ? "^" : "")}{Path.GetFileName(d)}={view.ShownItems.Count}it sync{syncPart:F0} loaded{loaded:F0}/layout{lay}/idle{sw.Elapsed.TotalMilliseconds:F0}/maxstall{stallMax:F0}");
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
        stallTimer.Stop();
        {
            // sidebar: localized favorite name, hide / move / show again (in memory only)
            var sb = new Sidebar();
            sb.AddFavorite(Wander.Core.Known.Desktop);
            string Dump() => string.Join(" | ", sb.NodeNames());
            string first = Dump();
            sb.HidePlaceForTest("videos"); sb.HidePlaceForTest("pictures");
            string hidden = Dump();
            sb.MovePlaceForTest("music", "documents");
            string moved = Dump();
            sb.ShowPlaceForTest("videos");
            sb.MoveSectionForTest("drives", "fav");
            string sectionMoved = Dump();
            _clickReport += "\nsidebar_drives_first: " + sectionMoved;
            {
                // the real sidebar of the window: a click on the "OneDrive" title folds the section, a second click unfolds it
                var live = FindAll<Sidebar>(window).FirstOrDefault();
                if (live != null)
                {
                    string L() => string.Join(" | ", live.NodeNames());
                    string before = L();
                    bool ok1 = live.ClickHeaderForTest("onedrive"); await System.Threading.Tasks.Task.Delay(300);
                    string folded = L();
                    bool ok2 = live.ClickHeaderForTest("onedrive"); await System.Threading.Tasks.Task.Delay(300);
                    _clickReport += $"\nonedrive_fold: clicks={ok1}/{ok2}\n  before: {before}\n  folded: {folded}\n  again:  {L()}";
                }
            }
            _clickReport += "\nonedrive_roots: " + string.Join(" ; ", new Wander.Services.DefaultHandler().OneDriveRoots().Select(r => r.Clsid + " -> " + System.IO.Path.GetFileName(r.Path)));
            // a section title selected by force must still show no highlight; a folder row must
            System.Windows.Controls.ListBoxItem Item(NavNode nn) { var it = new System.Windows.Controls.ListBoxItem { Style = (Style)Application.Current.Resources["NavItem"], Content = nn, DataContext = nn, IsSelected = true }; it.Measure(new Size(200, 40)); it.Arrange(new Rect(0, 0, 200, 40)); it.UpdateLayout(); return it; }
            string Bg(NavNode nn) => ((System.Windows.Media.SolidColorBrush)FindAll<System.Windows.Controls.Border>(Item(nn)).First(x => x.Name == "Bd").Background).Color.ToString();
            try { _clickReport += $"\nsidebar_header_selected_bg: header={Bg(new NavNode { Kind = NavKind.Header, Name = "H", Section = "fav" })} folder={Bg(new NavNode { Kind = NavKind.Folder, Name = "F", Path = "C:\\" })}"; } catch (Exception ex) { _clickReport += "\nsidebar_header_selected_bg: ERR " + ex.Message; }
            _clickReport += "\nsidebar_default: " + first + "\nsidebar_hidden_videos_pictures: " + hidden + "\nsidebar_music_up: " + moved + "\nsidebar_videos_back: " + Dump();
            var cs = Wander.Core.AppSettings.Current; cs.SidebarHidden.Clear(); cs.SidebarOrder.Clear(); cs.SidebarSectionOrder.Clear(); cs.Favorites.Clear();
        }
        {
            // press on the "x" of a tab must ask to close that tab
            var bar = new TabBar();
            bar.Tabs.Add(new TabState { Path = @"C:\" }); bar.Tabs.Add(new TabState { Path = @"C:\Windows" });
            bar.SetActive(bar.Tabs[0]);
            bar.Measure(new Size(900, 40)); bar.Arrange(new Rect(0, 0, 900, 40)); bar.UpdateLayout();
            int closed = 0; bar.TabCloseRequested += _ => closed++;
            var header = FindAll<System.Windows.Controls.Border>(bar).First(b => b.Tag is TabState);
            var close = ((System.Windows.Controls.Grid)header.Child).Children.OfType<System.Windows.Controls.Border>().First();
            var args = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent, Source = close };
            close.RaiseEvent(args);
            _clickReport += $"\ntab_close_press: requested={closed} close_size={close.Width}x{close.Height}";
            // a click on the strip above the tabs must act on the tab / the "+" below it
            int picked = 0, added = 0; bar.TabSelected += _ => picked++; bar.NewTabRequested += () => added++;
            double second = bar.Tabs.Count > 1 ? 220 + 40 : 0;
            bar.ForwardTopClick(second); bar.ForwardTopClick(2 * 220 + 10);
            _clickReport += $"\ntab_top_strip: selected={picked} new_tab={added}";
            var other = FindAll<System.Windows.Controls.Border>(bar).Where(b => b.Tag is TabState).ElementAt(1);
            var before = ((System.Windows.Media.SolidColorBrush)other.Background).Color.A;
            bar.HoverTop(260);
            var during = (other.Background as System.Windows.Media.SolidColorBrush)?.Color.A ?? 0;
            bar.HoverTop(-1);
            var after = (other.Background as System.Windows.Media.SolidColorBrush)?.Color.A ?? 0;
            _clickReport += $"\ntab_top_hover: alpha_before={before} during={during} after={after}";
        }
        _clickReport += "\nnav:\n  " + string.Join("\n  ", nav);
    }

    private static async System.Threading.Tasks.Task Task(string path, MainWindow window, string outFile)
    {
        long warmMs = -1;
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "--warm") >= 0)   // what Wander does a few seconds after start
        {
            var w = Stopwatch.StartNew();
            await ShellContextMenu.WarmUpAsync();
            warmMs = w.ElapsedMilliseconds;
        }
        var sw = Stopwatch.StartNew();
        var m = await ShellContextMenu.CreateAsync(new[] { path }, Directory.Exists(path) && false, false, window.Handle);
        long first = sw.ElapsedMilliseconds;
        var again = new System.Collections.Generic.List<long>();
        var steps = new System.Collections.Generic.List<string>();
        for (int i = 0; i < 3; i++)      // the next right-clicks: what the user sees after the first one
        {
            sw.Restart();
            var r = await ShellContextMenu.CreateAsync(new[] { path }, false, false, window.Handle);
            again.Add(sw.ElapsedMilliseconds);
            steps.Add(ShellContextMenu.LastTimings);
            r?.DisposeAsync();
        }
        var sb = new StringBuilder();
        sb.AppendLine($"path={path}");
        if (warmMs >= 0) sb.AppendLine($"warm_up_ms={warmMs}");
        sb.AppendLine($"native_menu_ms={first}");
        sb.AppendLine($"native_menu_again_ms={string.Join(",", again)}");
        sb.AppendLine($"steps={string.Join(" | ", steps)}");
        if (m == null) sb.AppendLine("menu=null");
        else
        {
            var opened = new System.Collections.Generic.List<string>();
            async System.Threading.Tasks.Task Dump(System.Collections.Generic.List<NativeMenuItem> items, int depth)
            {
                foreach (var i in items)
                {
                    sb.AppendLine(new string(' ', depth * 2) + (i.Separator ? "-----" : $"{i.Text}  [{i.Verb}]"));
                    if (!i.HasSubmenu) continue;
                    var open = Stopwatch.StartNew();          // the user hovering "Send to", "Open with"…
                    var children = await m.LoadChildrenAsync(i);
                    opened.Add($"{i.Text}={open.ElapsedMilliseconds}");
                    await Dump(children, depth + 1);
                }
            }
            await Dump(m.Items, 0);
            sb.Insert(sb.ToString().IndexOf("steps=", StringComparison.Ordinal), $"submenu_open_ms={string.Join(", ", opened)}\n");
            m.DisposeAsync();
        }
        File.WriteAllText(outFile, sb.ToString());
        Application.Current.Shutdown();
    }
}
