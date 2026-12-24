using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// Wander's own Open / Save as / Select folder window, shown in place of the Windows one that a program opened
/// (see <see cref="DialogCatcher"/>): Wander's sidebar, address bar and folder view, a name box, the program's file types.
/// The choice is handed back to the hidden Windows window, so the program gets it exactly as usual.
/// </summary>
public sealed partial class FileDialogWindow : Window
{
    private readonly FileQuestion _d;
    /// <summary>Wander asks for itself: an ordinary window over its own, and no window of Windows behind it.</summary>
    private readonly bool _own;
    private readonly Sidebar _side = new();
    private readonly Breadcrumb _crumb = new();
    private readonly FolderView _view = new();
    private readonly TextBox _name = new() { MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _types, _ok, _back, _up;
    private readonly TextBlock _note = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
    private readonly System.Windows.Threading.DispatcherTimer _alive = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly string _okText;
    private readonly List<string> _history = new();
    private int _typeIndex;
    private bool _done;

    /// <summary>Bench: the window of the last dialog Wander took over.</summary>
    internal static FileDialogWindow? LastForTest;

    private static readonly List<FileDialogWindow> Open = new();

    /// <summary>
    /// Shows Wander's window for this dialog. When Wander is too busy to do it soon, or fails, Windows gets its window back: a program must never
    /// wait for an answer without a window in sight.
    /// </summary>
    internal static void Answer(NativeFileDialog d, System.Windows.Threading.Dispatcher ui)
    {
        int state = 0;      // 1: Wander's window, 2: given back
        ui.BeginInvoke(() =>
        {
            if (System.Threading.Interlocked.CompareExchange(ref state, 1, 0) != 0) return;
            try { d.Step("ui"); var w = new FileDialogWindow(d); d.Step("built"); w.Show(); d.Step("shown"); }
            catch { d.Restore(); }
        });
        _ = System.Threading.Tasks.Task.Delay(1500).ContinueWith(_ => { if (System.Threading.Interlocked.CompareExchange(ref state, 2, 0) == 0) d.Restore(); }, System.Threading.Tasks.TaskScheduler.Default);
    }

    /// <summary>Wander is closing: the programs that wait for an answer get the Windows window, their question is not canceled.</summary>
    internal static void GiveAllBack()
    {
        foreach (var w in Open.ToList()) w.GiveBack();
    }

    /// <summary>
    /// Wander itself needs a file or a folder: the path that was chosen, or null. Every Open, Save as and Select folder window of Wander comes from here,
    /// never from Windows.
    /// </summary>
    internal static string? Ask(Window? owner, FileDialogMode mode, string title, string ok = "", string fileName = "", string folder = "", params (string Label, string[] Patterns)[] types)
    {
        if (owner is { IsVisible: false } or { WindowState: WindowState.Minimized }) owner = null;
        IntPtr over = owner == null ? IntPtr.Zero : new WindowInteropHelper(owner).Handle;
        // in the middle of the window that asks, or where the mouse is
        if (over == IntPtr.Zero || !OtherWindow.GetWindowRect(over, out var r)) { GetCursorPos(out var at); r = new() { Left = at.X, Right = at.X, Top = at.Y, Bottom = at.Y }; }
        double scale = ScreenOf(r).Item5;
        int w = (int)(980 * scale), h = (int)(640 * scale), x = (r.Left + r.Right - w) / 2, y = (r.Top + r.Bottom - h) / 2;
        if (!Directory.Exists(folder)) folder = AppSettings.Current.DialogFolders.FirstOrDefault(Directory.Exists) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var q = new OwnQuestion(mode, over, new() { Left = x, Top = y, Right = x + w, Bottom = y + h }, title, ok, fileName, folder, types);
        var window = new FileDialogWindow(q);
        if (owner != null) window.Owner = owner;
        window.ShowDialog();
        return q.Choice;
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);

    public FileDialogWindow(FileQuestion d)
    {
        Open.Add(this);
        _d = d;
        _own = d is OwnQuestion;
        if (App.Secondary) LastForTest = this;
        Title = d.Title.Length > 0 ? d.Title : d.Mode switch { FileDialogMode.Save => Tr("Save as"), FileDialogMode.Folder => Tr("Select a folder"), _ => Tr("Open") };
        Style = (Style)Application.Current.Resources["WanderDialog"];
        ResizeMode = ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 40, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
        ShowInTaskbar = !_own;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = 980; Height = 640; MinWidth = 640; MinHeight = 420;
        _typeIndex = d.TypeIndex;

        // ----- top: back, up, address -----
        var iconStyle = (Style)Application.Current.Resources["IconButton"];
        _back = new Button { Style = iconStyle, Content = "\uE72B", ToolTip = Tr("Back"), Width = 34, Height = 34, IsEnabled = false };
        _up = new Button { Style = iconStyle, Content = "\uE74A", ToolTip = Tr("Up"), Width = 34, Height = 34 };
        _back.Click += (_, _) => GoBack();
        _up.Click += (_, _) => { if (Path.GetDirectoryName(_view.Path) is { Length: > 0 } p) Go(p); };
        var top = new DockPanel { Margin = new Thickness(10, 8, 10, 8) };
        top.Children.Add(_back); top.Children.Add(_up);
        foreach (var b in BuildTools(iconStyle)) { DockPanel.SetDock(b, Dock.Right); top.Children.Add(b); }
        _crumb.Margin = new Thickness(8, 0, 0, 0);
        _crumb.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(_crumb);

        // ----- middle: sidebar and folder view -----
        var mid = new Grid();
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mid.Children.Add(_side);
        Grid.SetColumn(_view, 1); mid.Children.Add(_view);

        // ----- bottom: name, type, buttons -----
        var bottom = new Grid { Margin = new Thickness(14, 10, 14, 12) };
        bottom.SetResourceReference(BackgroundProperty, "TBgBrush");
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = new TextBlock { Text = d.Mode == FileDialogMode.Folder ? Tr("Folder:") : Tr("File name:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        bottom.Children.Add(label);
        Grid.SetColumn(_name, 1); bottom.Children.Add(_name);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
        _types = Dialogs.MakeButton("", (Style)Application.Current.Resources["WanderButton"]);
        _types.Visibility = d.Types.Count > 0 && d.Mode != FileDialogMode.Folder ? Visibility.Visible : Visibility.Collapsed;
        _types.Click += (_, _) => ShowTypes();
        buttons.Children.Add(_types);
        _okText = d.OkText.Length > 0 ? d.OkText : d.Mode == FileDialogMode.Save ? Tr("Save") : d.Mode == FileDialogMode.Folder ? Tr("Select folder") : Tr("Open");
        _ok = Dialogs.MakeButton(_okText, (Style)Application.Current.Resources["AccentButton"], isDefault: true);
        _ok.Click += async (_, _) => await AcceptAsync();
        var cancel = Dialogs.MakeButton(Tr("Cancel"), (Style)Application.Current.Resources["WanderButton"], isCancel: true);
        cancel.Click += (_, _) => CancelAndClose();
        buttons.Children.Add(_ok); buttons.Children.Add(cancel);
        Grid.SetColumn(buttons, 2); bottom.Children.Add(buttons);
        var windowsLink = new TextBlock { Text = Tr("Use the Windows window"), FontSize = 12, Margin = new Thickness(0, 8, 0, 0), Cursor = Cursors.Hand,
            ToolTip = Tr("Gives this window back to Windows, for a program that needs one of its special options.") };
        windowsLink.SetResourceReference(TextBlock.ForegroundProperty, d.HasMoreOptions ? "TLinkBrush" : "TMutedBrush");
        if (d.HasMoreOptions) windowsLink.Text = Tr("This program has more options in the Windows window: use it");
        windowsLink.MouseLeftButtonUp += (_, _) => GiveBack();
        if (_own) windowsLink.Visibility = Visibility.Collapsed;
        var low = new DockPanel();
        DockPanel.SetDock(windowsLink, Dock.Right); low.Children.Add(windowsLink);
        low.Children.Add(BuildOptions());
        Grid.SetRow(low, 2); Grid.SetColumnSpan(low, 3);
        Grid.SetColumnSpan(_note, 3);
        foreach (UIElement e in bottom.Children) Grid.SetRow(e, 1);
        for (int i = 0; i < 3; i++) bottom.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bottom.Children.Add(_note);
        bottom.Children.Add(low);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        root.Children.Add(mid);
        Content = root;

        // ----- behaviour -----
        _side.NavigateRequested += p => Go(p);
        _view.NavigateRequested += p => Go(p);
        _crumb.PathSubmitted += p => Go(p);
        _view.FileActivated = it => { _name.Text = it.Name; _ = AcceptAsync(); };
        _view.StateChanged += OnSelection;
        _view.SortChanged += _ => _view.Resort();
        _view.RenameRequested += OnRename;
        _view.ContextMenuRequested += (item, _) => ShowMenu(item);
        _view.TakesOutside = _side.TakesOutside = false;      // nothing is copied by a drop here
        _view.DropRequested += (paths, _, _) => PickDropped(paths);
        _side.DropRequested += (paths, _, _) => PickDropped(paths);
        AppSettings.Changed += ApplyView;
        ApplyView();
        _name.TextChanged += (_, _) => { if (_name.IsKeyboardFocused) FolderPicked(false); ClearNote(); };
        _name.GotKeyboardFocus += (_, _) => FolderPicked(false);
        ApplyType();
        if (d.Mode == FileDialogMode.Save)
        {
            _name.Text = d.FileName;
            _name.Loaded += (_, _) => FocusFirst();
        }
        else _name.Loaded += (_, _) => FocusFirst();
        PreviewKeyDown += (_, e) =>
        {
            if (ToolKey(e)) { e.Handled = true; return; }
            if (e.Key == Key.Back && e.OriginalSource is not TextBox) { if (Path.GetDirectoryName(_view.Path) is { Length: > 0 } p) Go(p); e.Handled = true; }
            if (e.Key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt) { GoBack(); e.Handled = true; }
        };
        Go(Directory.Exists(d.Folder) ? d.Folder : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), record: false);

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this);
            var b = d.Bounds;
            var (x, y, w, hgt) = Place(b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top, ScreenOf(b));
            // twice: the first one may take the window to a screen of another scale, and Windows then resizes it
            for (int i = 0; i < 2; i++) SetWindowPos(h.Handle, IntPtr.Zero, x, y, w, hgt, 0x4 | 0x10);
        };
        // Drawn first, then owned by the hidden Windows window (always above the program, like its own dialog was) and activated: Windows ties the two
        // programs together at that moment, and waits for the other one, which is still filling its window (0.25 s with nothing on the screen).
        ShowActivated = _own;
        Activated += (_, _) => d.Step("active");
        void OnDrawn(object? sender, EventArgs e)
        {
            ContentRendered -= OnDrawn;
            d.Step("drawn");
            Dispatcher.BeginInvoke(() => { if (_done) return; new WindowInteropHelper(this).Owner = d.Hwnd; d.Step("owner"); _ = ComeForward(); }, System.Windows.Threading.DispatcherPriority.Input);
        }
        if (!_own) ContentRendered += OnDrawn;
        // the program can close its own dialog, or stop: nobody waits for an answer any more
        _alive.Tick += (_, _) => { if (!_done && !_d.Alive) { _done = true; Close(); } };
        _alive.Start();
        Closing += (_, _) => { if (!_done) { _done = true; _d.Cancel(new WindowInteropHelper(this).Handle); } };
        Closed += (_, _) => { Open.Remove(this); if (LastForTest == this) LastForTest = null; _alive.Stop(); AppSettings.Changed -= ApplyView; _view.Detach(); _side.Detach(); };
        _ = System.Threading.Tasks.Task.Run(() => _d.TakesSeveral()).ContinueWith(t => { if (t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) _several = t.Result; });
        if (App.Secondary && Environment.GetEnvironmentVariable("WANDER_DIALOG_ACT") is { Length: > 0 } act) Loaded += async (_, _) => await ActForTest(act);
    }

    /// <summary>
    /// Bench (second screen only): describes the window, leaves time for a capture, then does what WANDER_DIALOG_ACT says:
    /// "name:x" types x and confirms, "pick:x" selects x in the list and confirms, "cancel", "windows" (give it back).
    /// </summary>
    private async System.Threading.Tasks.Task ActForTest(string act)
    {
        await System.Threading.Tasks.Task.Delay(1500);
        string report = Environment.GetEnvironmentVariable("WANDER_DIALOG_REPORT") ?? "";
        var h = new WindowInteropHelper(this).Handle;
        GetWindowRect(h, out var r);
        if (report.Length > 0) File.AppendAllText(report, $"window hwnd={h.ToInt64()} rect={r.Left},{r.Top},{r.Right},{r.Bottom} {DescribeForTest()}\nsteps{_d.Steps} front={OtherWindow.GetForegroundWindow() == h} keys={(Keyboard.FocusedElement as FrameworkElement)?.GetType().Name}/{_name.SelectedText}\n");
        await System.Threading.Tasks.Task.Delay(2500);
        if (act.StartsWith("name:")) { _name.Text = act[5..]; await AcceptAsync(); }
        else if (act.StartsWith("pick:")) { _view.SelectByName(act[5..]); await System.Threading.Tasks.Task.Delay(300); await AcceptAsync(); }
        else if (act.StartsWith("replace:")) { _replaceForTest = true; _name.Text = act[8..]; await AcceptAsync(); }
        else if (act.StartsWith("menu:"))
        {
            _menuInViewForTest = true;
            if (act.Length > 5) _view.SelectByName(act[5..]);
            ShowMenu(act.Length > 5 ? _view.Selected.FirstOrDefault() : null);
            if (report.Length > 0) File.AppendAllText(report, "menu " + string.Join(" | ", BuildMenu(act.Length > 5 ? _view.Selected : new()).Items.OfType<MenuItem>().Select(i => i.Header + (i.IsEnabled ? "" : " (off)"))) + "\n");
            await System.Threading.Tasks.Task.Delay(4000);
            CancelAndClose();
        }
        else if (act.StartsWith("trash:"))
        {
            _view.SelectByName(act[6..]);
            Delete(_view.Selected);
            await System.Threading.Tasks.Task.Delay(2500);
            if (report.Length > 0) File.AppendAllText(report, "after trash " + DescribeForTest() + "\n");
            CancelAndClose();
        }
        else if (act == "cancel") CancelAndClose();
        else if (act == "windows") GiveBack();
        if (report.Length > 0) File.AppendAllText(report, $"acted {act}: native_alive={_d.Alive}\n");
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);


    /// <summary>
    /// Takes the keyboard, and takes it back from the program while it finishes opening its own hidden window (which then asks for it). Never from
    /// another program: the user has gone there.
    /// </summary>
    private async System.Threading.Tasks.Task ComeForward()
    {
        IntPtr me = new WindowInteropHelper(this).Handle;
        for (int i = 0; i < 25 && !_done; i++)
        {
            IntPtr front = OtherWindow.GetForegroundWindow();
            OtherWindow.GetWindowThreadProcessId(front, out uint pid);
            if (front != me)
            {
                // (bench: another Wander, the one the user has open, may answer the same dialog)
                if (i > 0 && front != IntPtr.Zero && pid != _d.ProcessId && !App.Secondary) return;      // a window of Wander itself too: a question it asks
                OtherWindow.SetForegroundWindow(me);
                Activate();
                if (!IsKeyboardFocusWithin) FocusFirst();      // not over what was typed already
                _d.Step("front");
            }
            await System.Threading.Tasks.Task.Delay(40);
        }
    }

    /// <summary>The name to type when saving, the list otherwise.</summary>
    private void FocusFirst()
    {
        if (_d.Mode != FileDialogMode.Save) { _view.FocusList(); return; }
        _name.Focus(); _name.Select(0, Path.GetFileNameWithoutExtension(_name.Text).Length);
    }

    private void Go(string path, bool record = true)
    {
        ClearNote();
        FolderPicked(false);
        if (record && _view.Path is { Length: > 0 } cur && !string.Equals(cur, path, StringComparison.OrdinalIgnoreCase)) _history.Add(cur);
        _back.IsEnabled = _history.Count > 0;
        _view.Load(path);
        _crumb.SetPath(path);
        _side.SetCurrent(path);
        _up.IsEnabled = Path.GetDirectoryName(path) is { Length: > 0 };
    }

    private void GoBack()
    {
        if (_history.Count == 0) return;
        string p = _history[^1]; _history.RemoveAt(_history.Count - 1);
        Go(p, record: false);
        _back.IsEnabled = _history.Count > 0;
    }

    /// <summary>The folder and what is selected in it, when the name box was last filled from the list.</summary>
    private string _selection = "";

    private void OnSelection()
    {
        var sel = _view.Selected;
        // the list also reports every file that comes or goes in the folder: the name being typed stays
        string now = _view.Path + "|" + string.Join("|", sel.Select(s => s.FullPath));
        if (now == _selection) return;
        _selection = now;
        FolderPicked(_d.Mode != FileDialogMode.Folder && sel.Count == 1 && sel[0].IsDir);
        if (_d.Mode == FileDialogMode.Folder)
        {
            _name.Text = sel.Count == 1 && sel[0].IsDir ? sel[0].Name : "";
            return;
        }
        var files = sel.Where(s => !s.IsDir).ToList();
        if (files.Count == 1) _name.Text = files[0].Name;
        else if (files.Count > 1 && _d.Mode == FileDialogMode.Open) _name.Text = string.Join(" ", files.Select(f => "\"" + f.Name + "\""));
    }

    // ----- file types -----
    private string[] CurrentPatterns => _typeIndex >= 0 && _typeIndex < _d.Types.Count ? _d.Types[_typeIndex].Patterns : Array.Empty<string>();

    private void ApplyType()
    {
        if (_d.Mode == FileDialogMode.Folder) { _view.ItemFilter = _ => false; return; }
        if (_d.Types.Count > 0)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = Shorten(_d.Types[Math.Clamp(_typeIndex, 0, _d.Types.Count - 1)].Label), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = "\uE70D", FontFamily = Skin.Icons, FontSize = 10, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            _types.Content = sp;
        }
        var pats = CurrentPatterns;
        _view.ItemFilter = pats.Length == 0 ? null : it => pats.Any(p => FileSystemName.MatchesSimpleExpression(p, it.Name));
    }

    private static string Shorten(string s) => s.Length > 34 ? s[..33] + "…" : s;

    private void ShowTypes()
    {
        var m = new ContextMenu { PlacementTarget = _types, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        for (int i = 0; i < _d.Types.Count; i++)
        {
            int k = i;
            var mi = new MenuItem { Header = _d.Types[i].Label.Replace("_", "__"), IsChecked = i == _typeIndex };
            mi.Click += (_, _) => { _typeIndex = k; ApplyType(); FixExtension(); };
            m.Items.Add(mi);
        }
        m.IsOpen = true;
    }

    /// <summary>Save as: the name takes the extension of the chosen type (report.pdf → report.docx).</summary>
    private void FixExtension()
    {
        if (_d.Mode != FileDialogMode.Save || _name.Text.Trim().Length == 0) return;
        string? ext = CurrentPatterns.Select(p => Path.GetExtension(p)).FirstOrDefault(e => e.Length > 1 && !e.Contains('*'));
        if (ext == null) return;
        _name.Text = WithExtension(_name.Text.Trim(), ext, _d.Types.SelectMany(t => t.Patterns));
    }

    /// <summary>The name with the extension of the new type. Only an extension of one of the types is taken off: "notes v1.2" keeps its ".2".</summary>
    internal static string WithExtension(string name, string ext, IEnumerable<string> patterns)
    {
        string now = Path.GetExtension(name);
        bool known = now.Length > 1 && patterns.Any(p => string.Equals(Path.GetExtension(p), now, StringComparison.OrdinalIgnoreCase));
        return (known ? name[..^now.Length] : name) + ext;
    }

    // ----- confirm / cancel -----
    private async System.Threading.Tasks.Task AcceptAsync()
    {
        if (_done) return;
        if (!_d.Alive) { Close(); return; }
        // a folder is selected in the list: the button says Open, and opens it (not "save here", next to it)
        if (_folderPicked && _view.Selected is [{ IsDir: true } picked]) { Go(picked.FullPath); return; }
        string folder = _view.Path;
        string text = Environment.ExpandEnvironmentVariables(_name.Text.Trim());
        if (FolderReader.IsVirtual(folder) && !Path.IsPathRooted(text)) { Note(Tr("Open a folder first.")); return; }
        switch (_d.Mode)
        {
            case FileDialogMode.Folder:
            {
                string target = text.Length == 0 ? folder : Path.IsPathRooted(text) ? text : Path.Combine(folder, text);
                if (!Directory.Exists(target)) { Note(Tr("This folder does not exist.")); return; }
                await HandBack(target, c => _d.SubmitAsync(target, false, c));
                return;
            }
            case FileDialogMode.Open:
            {
                var names = text.StartsWith('"') ? text.Split('"', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList() : new List<string> { text };
                if (names.Count == 0 || names[0].Length == 0) return;
                if (names.Count > 1)
                {
                    if (!_several) { Note(Tr("This program takes one file at a time.")); return; }
                    await HandBack(folder, c => _d.SubmitManyAsync(folder, names, c, _typeIndex));
                    return;
                }
                if (names[0].IndexOfAny(new[] { '*', '?' }) >= 0) { _view.ItemFilter = it => FileSystemName.MatchesSimpleExpression(names[0], it.Name); return; }     // "*.png" typed: as in Windows
                string target = Path.IsPathRooted(names[0]) ? names[0] : Path.Combine(folder, names[0]);
                if (Directory.Exists(target)) { Go(target); _name.Text = ""; return; }   // a folder name typed: go into it
                if (!File.Exists(target)) { Note(Tr("This file does not exist.")); return; }
                await HandBack(Path.GetDirectoryName(target), c => _d.SubmitAsync(target, false, c, _typeIndex));
                return;
            }
            default:
            {
                if (text.Length == 0) return;
                string target = Path.IsPathRooted(text) ? text : Path.Combine(folder, text);
                if (Directory.Exists(target)) { Go(target); _name.Text = Path.GetFileName(_d.FileName); return; }
                if (Path.GetFileName(target).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { Note(Tr("This name contains a character Windows does not allow.")); return; }
                if (!Directory.Exists(Path.GetDirectoryName(target))) { Note(Tr("This folder does not exist.")); return; }
                // an extension Windows does not know ("v1.2") is part of the name: Windows would add the one of the type, and find a file we did not ask about
                if (!IsKnownExtension(Path.GetExtension(target)) && CurrentPatterns.Select(p => Path.GetExtension(p)).FirstOrDefault(e => e.Length > 1 && !e.Contains('*')) is { } ext && !target.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    target += ext;
                bool exists = File.Exists(target);
                if (exists && !_replaceForTest && !Dialogs.Confirm(this, Tr("Replace the file?"), Tr("{0} already exists. Replace it?", Path.GetFileName(target)), null, Tr("Replace"), true)) return;
                await HandBack(Path.GetDirectoryName(target), c => _d.SubmitAsync(target, exists, c, _typeIndex));
                return;
            }
        }
    }

    /// <summary>Gives the choice to the hidden Windows window; if Windows answers with a message, the user gets its window back.</summary>
    private async System.Threading.Tasks.Task HandBack(string? folder, Func<IntPtr, System.Threading.Tasks.Task<bool>> submit)
    {
        _done = true;
        await _optionsSent;
        SubmitHook?.Invoke(this);
        if (_own) { await submit(IntPtr.Zero); Close(); return; }
        // Wander's window stays in front (topmost) while the Windows window, now right behind it, gets the choice
        var h = new WindowInteropHelper(this);
        h.Owner = IntPtr.Zero;      // first: moving a window owned by a program that hangs waits for it
        Topmost = true;
        IsEnabled = false;
        bool ok = await submit(h.Handle);
        if (!ok && _d.Alive) _d.Restore();
        else if (folder != null) QuickFolders.Remember(folder);
        Close();
    }

    /// <summary>Bench only: told when the window hands its choice to Windows.</summary>
    internal static Action<FileDialogWindow>? SubmitHook;
    private bool _replaceForTest;   // bench: "Replace" answered in Wander's question

    private void CancelAndClose()
    {
        if (_done) return;
        _done = true;
        if (_own) { Close(); return; }
        var h = new WindowInteropHelper(this);
        h.Owner = IntPtr.Zero;
        _d.Cancel(h.Handle);
        Close();
    }

    private void GiveBack()
    {
        if (_done) return;
        _done = true;
        if (_own) { Close(); return; }
        new WindowInteropHelper(this).Owner = IntPtr.Zero;
        _d.Restore();
        Close();
    }

    /// <summary>Bench: what the window shows.</summary>
    internal string DescribeForTest() =>
        $"mode={_d.Mode} title={Title} folder={_view.Path} name={_name.Text} ok={_ok.Content} types={_d.Types.Count}:{string.Join(" | ", _d.Types.Select(t => t.Label))} shown={_view.ShownCount}/{_view.TotalCount}";
    internal void SetNameForTest(string s) => _name.Text = s;
    internal System.Threading.Tasks.Task AcceptForTest() => AcceptAsync();
    internal void CancelForTest() => CancelAndClose();
    internal void SelectForTest(string name) => _view.SelectByName(name);

    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
