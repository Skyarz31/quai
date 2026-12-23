using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>Around the list of Wander's Open and Save window: new folder, big icons, filter, folders at hand, and the options the program added itself.</summary>
public sealed partial class FileDialogWindow
{
    private readonly TextBox _filter = new() { Width = 130, Height = 34, MinHeight = 34, VerticalAlignment = VerticalAlignment.Center };
    private Button _look = null!, _quick = null!;
    private bool _folderPicked;
    private bool _several = true;      // until Windows has said otherwise
    private Task _optionsSent = Task.CompletedTask;

    /// <summary>From right to left.</summary>
    private IEnumerable<FrameworkElement> BuildTools(Style icon)
    {
        Button Tool(string glyph, string tip, Action click)
        {
            var b = new Button { Style = icon, Content = glyph, ToolTip = tip, Width = 34, Height = 34 };
            AutomationProperties.SetName(b, tip);
            b.Click += (_, _) => click();
            return b;
        }
        AutomationProperties.SetName(_back, Tr("Back")); AutomationProperties.SetName(_up, Tr("Up"));

        yield return Tool("\uE8F4", Tr("New folder (Ctrl+Shift+N)"), NewFolder);
        yield return _look = Tool("\uE8A9", Tr("Big icons or details"), () =>
        {
            AppSettings.Current.DialogView = CurrentView == "icons" ? "details" : "icons";
            AppSettings.Notify(raise: false);
            ApplyView();
        });
        yield return _quick = Tool("\uE81C", Tr("Recent folders and folders open in Wander (Ctrl+J)"), ShowQuickFolders);

        string tip = Tr("Filter this folder (Ctrl+F)");
        _filter.ToolTip = tip;
        AutomationProperties.SetName(_filter, tip);
        var hint = new TextBlock { Text = Tr("Filter…"), Margin = new Thickness(12, 0, 0, 0), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
        _filter.TextChanged += (_, _) => { hint.Visibility = _filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; _view.SetFilter(_filter.Text); };
        var box = new Grid { Margin = new Thickness(8, 0, 4, 0) };
        box.Children.Add(_filter); box.Children.Add(hint);
        yield return box;
    }

    private static string CurrentView => AppSettings.Current.DialogView.Length > 0 ? AppSettings.Current.DialogView : AppSettings.Current.View;

    private void ApplyView()
    {
        _view.ApplyView(CurrentView);
        _look.Content = CurrentView == "icons" ? "\uE8FD" : "\uE8A9";
    }

    private bool ToolKey(KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        bool inText = Keyboard.FocusedElement is TextBox;
        if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.N) { NewFolder(); return true; }
        if (mods == ModifierKeys.Control && e.Key == Key.J) { ShowQuickFolders(); return true; }
        if (mods == ModifierKeys.Control && e.Key == Key.F) { _filter.Focus(); _filter.SelectAll(); return true; }
        if (mods == ModifierKeys.Control && e.Key == Key.L || mods == ModifierKeys.None && e.Key == Key.F4) { _crumb.BeginEdit(); return true; }
        if (mods == ModifierKeys.None && e.Key == Key.F5) { _view.Refresh(); return true; }
        if (!inText && !FolderReader.IsVirtual(_view.Path))
        {
            var sel = _view.Selected.Where(i => !i.IsDrive).ToList();
            if (mods == ModifierKeys.Control && e.Key == Key.V) { Paste(); return true; }
            if (sel.Count > 0 && mods == ModifierKeys.Control && e.Key is (Key.C or Key.X)) { ToClipboard(sel.Select(i => i.FullPath).ToList(), e.Key == Key.X); return true; }
            if (sel.Count > 0 && mods == ModifierKeys.None && e.Key == Key.Delete) { Delete(sel); return true; }
        }
        if (mods == ModifierKeys.None && e.Key == Key.F2 && !inText && _view.Selected is [{ IsDrive: false } one]) { _view.BeginRename(one); return true; }
        if (mods == ModifierKeys.None && e.Key == Key.Escape && _filter.IsKeyboardFocused && _filter.Text.Length > 0) { _filter.Text = ""; _view.FocusList(); return true; }
        return false;
    }

    // ----- what is said to the user stays in this window: Wander's main one is often hidden -----
    private void Note(string text)
    {
        _note.Text = text;
        _note.SetResourceReference(TextBlock.ForegroundProperty, "TDangerBrush");
        _note.Visibility = Visibility.Visible;
        AutomationProperties.SetLiveSetting(_note, AutomationLiveSetting.Assertive);
        System.Media.SystemSounds.Beep.Play();
    }

    private void ClearNote() => _note.Visibility = Visibility.Collapsed;

    // ----- folders -----
    /// <summary>A folder is selected in the list: the button opens it, as in Windows.</summary>
    private void FolderPicked(bool picked)
    {
        if (_folderPicked == picked) return;
        _folderPicked = picked;
        _ok.Content = picked ? Tr("Open") : _okText;
    }

    private void NewFolder()
    {
        string dir = _view.Path;
        if (FolderReader.IsVirtual(dir)) { Note(Tr("Open a folder first.")); return; }
        string? err = FileOperations.CreateFolder(dir, out string name);
        if (err != null) { Note(err); return; }
        if (_view.AddCreated(name, true) is { } it) _view.BeginRename(it);
    }

    private void OnRename(FileItem item, string name)
    {
        name = name.Trim();
        if (name == item.Name) return;
        string from = item.FullPath, to = Path.Combine(item.Dir, name);
        if (FileOperations.Rename(from, name) is { } err) { Note(err); _view.BeginRename(item); return; }
        _view.ApplyRename(item, name);
        LabelStore.Move(from, to);
    }

    /// <summary>A file dropped on the window is the answer, or the place to go to: nothing is copied.</summary>
    private void PickDropped(string[] paths)
    {
        if (paths.Length == 0) return;
        string p = paths[0];
        if (Directory.Exists(p)) { Go(p); return; }
        if (Path.GetDirectoryName(p) is not { Length: > 0 } dir) return;
        if (!string.Equals(dir, _view.Path, StringComparison.OrdinalIgnoreCase)) Go(dir);
        _name.Text = Path.GetFileName(p);
    }

    private void ShowQuickFolders()
    {
        var m = new ContextMenu { PlacementTarget = _quick, Placement = PlacementMode.Bottom };
        QuickFolders.Fill(m, QuickFolders.Groups((Application.Current.MainWindow as MainWindow)?.OpenFolders() ?? Array.Empty<string>(), favorites: false), p => Go(p), _view.Path);
        m.IsOpen = true;
    }

    // ----- options of the program -----
    private FrameworkElement BuildOptions()
    {
        var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Tell(Action change) => _optionsSent = _optionsSent.ContinueWith(_ => { try { change(); } catch { } }, TaskScheduler.Default);
        foreach (var o in _d.Options)
        {
            FrameworkElement c;
            if (o.Kind == DialogOptionKind.Choice)
            {
                var b = Dialogs.MakeButton("", (Style)Application.Current.Resources["WanderButton"]);
                void Say(int i) => b.Content = Shorten(i < o.Choices.Count ? o.Choices[i] : "") + "  ▾";
                Say(o.Chosen);
                b.Click += (_, _) =>
                {
                    var m = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Top };
                    for (int i = 0; i < o.Choices.Count; i++)
                    {
                        int k = i;
                        var mi = new MenuItem { Header = o.Choices[i].Replace("_", "__"), IsChecked = i == o.Chosen };
                        mi.Click += (_, _) => { Say(k); Tell(() => o.Choose(k)); };
                        m.Items.Add(mi);
                    }
                    m.IsOpen = true;
                };
                b.Margin = new Thickness(0, 0, 14, 0);
                c = b;
            }
            else
            {
                ToggleButton t = o.Kind == DialogOptionKind.Radio ? new RadioButton { GroupName = "program" } : new CheckBox();
                t.Content = o.Text; t.IsChecked = o.On;
                t.Click += (_, _) => Tell(o.Click);
                t.Margin = new Thickness(0, 0, 18, 0); t.VerticalAlignment = VerticalAlignment.Center;
                t.SetResourceReference(ForegroundProperty, "TTextBrush");
                c = t;
            }
            c.IsEnabled = o.Enabled;
            row.Children.Add(c);
        }
        if (row.Children.Count == 0) row.Visibility = Visibility.Collapsed;
        return row;
    }

    // ----- place on the screen -----
    /// <summary>Where Windows put its window, at least as big as Wander's needs, and entirely on that screen.</summary>
    internal static (int X, int Y, int W, int H) Place(int x, int y, int w, int h, (int L, int T, int R, int B, double Scale) screen)
    {
        w = Math.Min(Math.Max(w, (int)(900 * screen.Scale)), screen.R - screen.L);
        h = Math.Min(Math.Max(h, (int)(560 * screen.Scale)), screen.B - screen.T);
        return (Math.Clamp(x, screen.L, screen.R - w), Math.Clamp(y, screen.T, screen.B - h), w, h);
    }

    private static (int, int, int, int, double) ScreenOf(OtherWindow.RECT b)
    {
        IntPtr m = MonitorFromRect(ref b, 2 /* nearest */);
        var mi = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(m, ref mi)) return (b.Left, b.Top, b.Left + 4000, b.Top + 4000, 1);
        double scale = GetDpiForMonitor(m, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;
        return (mi.Work.Left, mi.Work.Top, mi.Work.Right, mi.Work.Bottom, scale);
    }

    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int Size; public OtherWindow.RECT Screen, Work; public uint Flags; }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref OtherWindow.RECT r, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(IntPtr m, ref MONITORINFO mi);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr m, int kind, out uint x, out uint y);

    private static bool IsKnownExtension(string ext)
    {
        if (ext.Length < 2) return false;
        try { using var k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(ext); return k != null; } catch { return false; }
    }
}
