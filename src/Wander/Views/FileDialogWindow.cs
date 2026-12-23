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
public sealed class FileDialogWindow : Window
{
    private readonly NativeFileDialog _d;
    private readonly Sidebar _side = new();
    private readonly Breadcrumb _crumb = new();
    private readonly FolderView _view = new();
    private readonly TextBox _name = new() { MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _types, _ok, _back, _up;
    private readonly List<string> _history = new();
    private int _typeIndex;
    private bool _done;

    /// <summary>Bench: the window of the last dialog Wander took over.</summary>
    internal static FileDialogWindow? LastForTest;

    public FileDialogWindow(NativeFileDialog d)
    {
        _d = d;
        if (App.Secondary) LastForTest = this;
        Title = d.Title.Length > 0 ? d.Title : d.Mode switch { FileDialogMode.Save => Tr("Save as"), FileDialogMode.Folder => Tr("Select a folder"), _ => Tr("Open") };
        Style = (Style)Application.Current.Resources["WanderDialog"];
        ResizeMode = ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 40, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
        ShowInTaskbar = true;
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
        _ok = Dialogs.MakeButton(d.OkText.Length > 0 ? d.OkText : d.Mode == FileDialogMode.Save ? Tr("Save") : d.Mode == FileDialogMode.Folder ? Tr("Select folder") : Tr("Open"),
            (Style)Application.Current.Resources["AccentButton"], isDefault: true);
        _ok.Click += async (_, _) => await AcceptAsync();
        var cancel = Dialogs.MakeButton(Tr("Cancel"), (Style)Application.Current.Resources["WanderButton"], isCancel: true);
        cancel.Click += (_, _) => CancelAndClose();
        buttons.Children.Add(_ok); buttons.Children.Add(cancel);
        Grid.SetColumn(buttons, 2); bottom.Children.Add(buttons);
        var windowsLink = new TextBlock { Text = Tr("Use the Windows window"), FontSize = 12, Margin = new Thickness(0, 8, 0, 0), Cursor = Cursors.Hand,
            ToolTip = Tr("Gives this window back to Windows, for a program that needs one of its special options.") };
        windowsLink.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        windowsLink.MouseLeftButtonUp += (_, _) => GiveBack();
        Grid.SetRow(windowsLink, 1); Grid.SetColumnSpan(windowsLink, 3);
        bottom.RowDefinitions.Add(new RowDefinition()); bottom.RowDefinitions.Add(new RowDefinition());
        bottom.Children.Add(windowsLink);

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
        _view.ApplyView(AppSettings.Current.View);
        ApplyType();
        if (d.Mode == FileDialogMode.Save)
        {
            _name.Text = d.FileName;
            _name.Loaded += (_, _) => { _name.Focus(); _name.Select(0, Path.GetFileNameWithoutExtension(_name.Text).Length); };
        }
        else _name.Loaded += (_, _) => _view.FocusList();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Back && e.OriginalSource is not TextBox) { if (Path.GetDirectoryName(_view.Path) is { Length: > 0 } p) Go(p); e.Handled = true; }
            if (e.Key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt) { GoBack(); e.Handled = true; }
        };
        Go(Directory.Exists(d.Folder) ? d.Folder : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), record: false);

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this);
            // owned by the hidden Windows window: always above the program, like its own dialog was
            h.Owner = d.Hwnd;
            var b = d.Bounds;
            int w = Math.Max(b.Right - b.Left, 900), hgt = Math.Max(b.Bottom - b.Top, 560);
            SetWindowPos(h.Handle, IntPtr.Zero, b.Left, b.Top, w, hgt, 0x4 | 0x10);
        };
        Closed += (_, _) => { _view.Detach(); _side.Detach(); if (LastForTest == this) LastForTest = null; if (!_done) _d.Cancel(); };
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
        if (report.Length > 0) File.AppendAllText(report, $"window hwnd={h.ToInt64()} rect={r.Left},{r.Top},{r.Right},{r.Bottom} {DescribeForTest()}\n");
        await System.Threading.Tasks.Task.Delay(2500);
        if (act.StartsWith("name:")) { _name.Text = act[5..]; await AcceptAsync(); }
        else if (act.StartsWith("pick:")) { _view.SelectByName(act[5..]); await System.Threading.Tasks.Task.Delay(300); await AcceptAsync(); }
        else if (act.StartsWith("replace:")) { _replaceForTest = true; _name.Text = act[8..]; await AcceptAsync(); }
        else if (act == "cancel") CancelAndClose();
        else if (act == "windows") GiveBack();
        if (report.Length > 0) File.AppendAllText(report, $"acted {act}: native_alive={_d.Alive}\n");
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);


    private void Go(string path, bool record = true)
    {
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

    private void OnSelection()
    {
        var sel = _view.Selected;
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
        _name.Text = Path.GetFileNameWithoutExtension(_name.Text.Trim()) + ext;
    }

    // ----- confirm / cancel -----
    private async System.Threading.Tasks.Task AcceptAsync()
    {
        if (_done) return;
        string folder = _view.Path;
        string text = _name.Text.Trim();
        switch (_d.Mode)
        {
            case FileDialogMode.Folder:
            {
                string target = text.Length == 0 ? folder : Path.IsPathRooted(text) ? text : Path.Combine(folder, text);
                if (!Directory.Exists(target)) { Toast.Show(Tr("This folder does not exist."), true); return; }
                await HandBack(c => _d.SubmitAsync(target, false, c));
                return;
            }
            case FileDialogMode.Open:
            {
                var names = text.StartsWith('"') ? text.Split('"', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList() : new List<string> { text };
                if (names.Count == 0 || names[0].Length == 0) return;
                if (names.Count > 1) { await HandBack(c => _d.SubmitManyAsync(folder, names, c)); return; }
                string target = Path.IsPathRooted(names[0]) ? names[0] : Path.Combine(folder, names[0]);
                if (Directory.Exists(target)) { Go(target); _name.Text = ""; return; }   // a folder name typed: go into it
                if (!File.Exists(target)) { Toast.Show(Tr("This file does not exist."), true); return; }
                await HandBack(c => _d.SubmitAsync(target, false, c));
                return;
            }
            default:
            {
                if (text.Length == 0) return;
                string target = Path.IsPathRooted(text) ? text : Path.Combine(folder, text);
                if (Directory.Exists(target)) { Go(target); _name.Text = Path.GetFileName(_d.FileName); return; }
                if (Path.GetExtension(target).Length == 0 && CurrentPatterns.Select(p => Path.GetExtension(p)).FirstOrDefault(e => e.Length > 1 && !e.Contains('*')) is { } ext)
                    target += ext;
                if (Path.GetFileName(target).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { Toast.Show(Tr("This name contains a character Windows does not allow."), true); return; }
                bool exists = File.Exists(target);
                if (exists && !_replaceForTest && !Dialogs.Confirm(this, Tr("Replace the file?"), Tr("{0} already exists. Replace it?", Path.GetFileName(target)), null, Tr("Replace"), true)) return;
                await HandBack(c => _d.SubmitAsync(target, exists, c));
                return;
            }
        }
    }

    /// <summary>Gives the choice to the hidden Windows window; if Windows answers with a message, the user gets its window back.</summary>
    private async System.Threading.Tasks.Task HandBack(Func<IntPtr, System.Threading.Tasks.Task<bool>> submit)
    {
        _done = true;
        SubmitHook?.Invoke(this);
        // Wander's window stays in front (topmost) while the Windows window, now right behind it, gets the choice
        Topmost = true;
        var h = new WindowInteropHelper(this);
        h.Owner = IntPtr.Zero;
        IsEnabled = false;
        bool ok = await submit(h.Handle);
        if (!ok && _d.Alive) _d.Restore();
        Close();
    }

    /// <summary>Bench only: told when the window hands its choice to Windows.</summary>
    internal static Action<FileDialogWindow>? SubmitHook;
    private bool _replaceForTest;   // bench: "Replace" answered in Wander's question

    private void CancelAndClose()
    {
        if (_done) return;
        _done = true;
        new WindowInteropHelper(this).Owner = IntPtr.Zero;
        _d.Cancel();
        Close();
    }

    private void GiveBack()
    {
        if (_done) return;
        _done = true;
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
