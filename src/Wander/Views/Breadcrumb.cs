using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// Panel that always keeps the end of the path visible. What does not fit leaves by whole folders, from the start, and the first child ("…", a menu
/// of those folders) takes their place; a last folder too long for the room is shortened.
/// </summary>
public sealed class TailPanel : Panel
{
    /// <summary>Folders left out at the start (the "…" child is not counted).</summary>
    public int HiddenCount { get; private set; }

    /// <summary>How many of the parts of these widths must leave so that the rest, and the "…" when needed, fits. The last one always stays.</summary>
    internal static int Hide(IReadOnlyList<double> parts, double dots, double room)
    {
        double total = parts.Sum();
        if (total <= room + 0.5) return 0;
        int n = 0;
        while (n < parts.Count - 1 && total + dots > room + 0.5) total -= parts[n++];
        return n;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = 0, h = 0;
        foreach (UIElement c in InternalChildren)
        {
            c.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            if (!ReferenceEquals(c, InternalChildren[0])) w += c.DesiredSize.Width;
            h = Math.Max(h, c.DesiredSize.Height);
        }
        if (InternalChildren.Count > 1 && w > availableSize.Width)
        {
            var last = InternalChildren[InternalChildren.Count - 1];      // alone and still too long: shortened (never measured again while arranging, that would loop)
            double left = Math.Max(0, availableSize.Width - (InternalChildren.Count > 2 ? InternalChildren[0].DesiredSize.Width : 0));
            if (last.DesiredSize.Width > left) last.Measure(new Size(left, availableSize.Height));
        }
        return new Size(Math.Min(w, double.IsInfinity(availableSize.Width) ? w : availableSize.Width), h);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var all = InternalChildren.Cast<UIElement>().ToList();
        if (all.Count < 2) return finalSize;
        double dots = all[0].DesiredSize.Width, x = 0;
        int hidden = HiddenCount = Hide(all.Skip(1).Select(c => c.DesiredSize.Width).ToList(), dots, finalSize.Width);
        for (int i = 0; i < all.Count; i++)
        {
            bool shown = i == 0 ? hidden > 0 : i > hidden;
            double w = all[i].DesiredSize.Width;
            all[i].Arrange(new Rect(shown ? x : -10000, 0, w, finalSize.Height));
            if (shown) x += w;
        }
        return finalSize;
    }
}

/// <summary>Clickable breadcrumb; a click in the free space (or Ctrl+L / Alt+D) lets you type a path, with autocompletion.</summary>
public sealed class Breadcrumb : Border
{
    private readonly TailPanel _segments = new() { ClipToBounds = true };
    private readonly TextBox _edit = new() { Visibility = Visibility.Collapsed, BorderThickness = new Thickness(0), Background = Brushes.Transparent, MinHeight = 0, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Popup _popup = new() { AllowsTransparency = true, StaysOpen = false, Placement = PlacementMode.Bottom, PopupAnimation = PopupAnimation.Fade };
    private readonly ListBox _suggest = new() { MaxHeight = 280, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly DispatcherTimer _suggestTimer = new() { Interval = TimeSpan.FromMilliseconds(70) };
    private string _path = "";
    private bool _editing;
    private int _suggestVersion;

    public event Action<string>? PathSubmitted;
    public string Path => _path;

    public Breadcrumb()
    {
        Height = 34; CornerRadius = new CornerRadius(8); BorderThickness = new Thickness(1);
        SetResourceReference(BackgroundProperty, "TRaisedBrush");
        SetResourceReference(BorderBrushProperty, "TLineBrush");
        Cursor = Cursors.IBeam;
        var grid = new Grid { ClipToBounds = true };
        grid.Children.Add(_segments);
        grid.Children.Add(_edit);
        Child = grid;
        Background = Brushes.Transparent;
        SetResourceReference(BackgroundProperty, "TRaisedBrush");

        MouseLeftButtonDown += (_, e) => { if (!_editing && e.OriginalSource is not TextBlock && !IsOverSegment(e.OriginalSource)) { BeginEdit(); e.Handled = true; } };
        System.Windows.Automation.AutomationProperties.SetName(_edit, Tr("Address"));
        _edit.PreviewKeyDown += OnEditKey;
        _edit.LostKeyboardFocus += (_, e) => { if (!_popup.IsKeyboardFocusWithin && !_suggest.IsKeyboardFocusWithin) EndEdit(); };
        _edit.TextChanged += (_, _) => { if (_editing) { _suggestTimer.Stop(); _suggestTimer.Start(); } };
        _suggestTimer.Tick += async (_, _) => { _suggestTimer.Stop(); await UpdateSuggestionsAsync(); };

        var pb = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(0, 6, 0, 6), Margin = new Thickness(0, 4, 8, 8), Child = _suggest, MinWidth = 280 };
        pb.SetResourceReference(Border.BackgroundProperty, "TRaisedBrush");
        pb.SetResourceReference(Border.BorderBrushProperty, "TLineStrongBrush");
        _popup.Child = pb;
        _popup.PlacementTarget = this;
        _suggest.ItemContainerStyle = SuggestStyle();
        _suggest.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (_suggest.SelectedItem is string s) { Accept(s); }
        };
    }

    private static Style SuggestStyle()
    {
        var st = new Style(typeof(ListBoxItem));
        st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(14, 6, 14, 6)));
        st.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TTextBrush")));
        var tpl = new ControlTemplate(typeof(ListBoxItem));
        var bd = new FrameworkElementFactory(typeof(Border), "Bd");
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        bd.SetValue(Border.MarginProperty, new Thickness(6, 0, 6, 0));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        bd.AppendChild(cp);
        tpl.VisualTree = bd;
        var sel = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        sel.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("TSelectBrush"), "Bd"));
        tpl.Triggers.Add(sel);
        var hot = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hot.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("TOverlayBrush"), "Bd"));
        tpl.Triggers.Add(hot);
        st.Setters.Add(new Setter(Control.TemplateProperty, tpl));
        return st;
    }

    private bool IsOverSegment(object source)
    {
        var d = source as DependencyObject;
        while (d != null && !ReferenceEquals(d, this))
        {
            if (d is FrameworkElement fe && fe.Tag is string tag && tag == "seg") return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    public void SetPath(string path)
    {
        _path = path;
        if (_editing) EndEdit();
        Rebuild();
    }

    private void Rebuild()
    {
        _segments.Children.Clear();
        _hiddenParts.Clear();
        _segments.Children.Add(MakeDots());
        _segments.Children.Add(MakeSegment(Tr("This PC"), FolderReader.ThisPc, includeChevron: _path != FolderReader.ThisPc));
        if (_path == FolderReader.ThisPc || _path.Length == 0) return;
        if (_path == FolderReader.RecycleBin) { _segments.Children.Add(MakeSegment(Tr("Recycle Bin"), _path, includeChevron: false)); return; }
        if (_path == FolderReader.Network || FolderReader.IsServer(_path))
        {
            _segments.Children.Add(MakeSegment(Tr("Network"), FolderReader.Network, includeChevron: _path != FolderReader.Network));
            if (_path != FolderReader.Network) _segments.Children.Add(MakeSegment(_path.TrimEnd('\\'), _path, includeChevron: false));
            return;
        }
        string root = System.IO.Path.GetPathRoot(_path) ?? "";
        var parts = new List<(string Label, string Full)>();
        if (root.Length > 0) parts.Add((root.TrimEnd('\\'), root));
        string rest = _path.Substring(root.Length);
        string acc = root;
        foreach (var p in rest.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            acc = System.IO.Path.Combine(acc, p);
            parts.Add((p, acc));
        }
        for (int i = 0; i < parts.Count; i++)
            _segments.Children.Add(MakeSegment(parts[i].Label, parts[i].Full, includeChevron: i < parts.Count - 1 || true));
    }

    private readonly List<(string Label, string Full)> _hiddenParts = new();     // every part, in the order of the panel

    /// <summary>"…": the folders that did not fit, nearest first.</summary>
    private UIElement MakeDots()
    {
        var text = new TextBlock { Text = "…", VerticalAlignment = VerticalAlignment.Center, FontSize = 13, Padding = new Thickness(8, 0, 8, 0), Tag = "seg" };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        var btn = new Border { Child = text, CornerRadius = new CornerRadius(6), Height = 26, Background = Brushes.Transparent, Cursor = Cursors.Hand, Tag = "seg", VerticalAlignment = VerticalAlignment.Center };
        btn.MouseEnter += (_, _) => btn.SetResourceReference(Border.BackgroundProperty, "TOverlayBrush");
        btn.MouseLeave += (_, _) => btn.Background = Brushes.Transparent;
        btn.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            var menu = MenuUnder(btn);
            foreach (var (label, full) in _hiddenParts.Take(_segments.HiddenCount).Reverse())
            {
                var mi = new MenuItem { Header = label.Replace("_", "__") };
                mi.Click += (_, _) => PathSubmitted?.Invoke(full);
                menu.Items.Add(mi);
            }
            menu.IsOpen = true;
        };
        return btn;
    }

    private UIElement MakeSegment(string label, string full, bool includeChevron)
    {
        _hiddenParts.Add((label, full));
        var row = new DockPanel { Tag = "seg", VerticalAlignment = VerticalAlignment.Center };
        var text = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 280, VerticalAlignment = VerticalAlignment.Center, FontSize = 13, Padding = new Thickness(7, 0, 7, 0) };
        var btn = new Border { Child = text, CornerRadius = new CornerRadius(6), Height = 26, Background = Brushes.Transparent, Cursor = Cursors.Hand, Tag = "seg" };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TTextBrush");
        text.Tag = "seg";
        btn.MouseEnter += (_, _) => btn.SetResourceReference(Border.BackgroundProperty, "TOverlayBrush");
        btn.MouseLeave += (_, _) => btn.Background = Brushes.Transparent;
        btn.MouseLeftButtonUp += (_, e) => { if (e.ChangedButton == MouseButton.Left && !_editing) PathSubmitted?.Invoke(full); };
        if (label.Length > 30) btn.ToolTip = label;
        if (includeChevron && full != FolderReader.ThisPc || (full == FolderReader.ThisPc && includeChevron))
        {
            var chev = new Border { Width = 18, Height = 26, CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Cursor = Cursors.Hand, Tag = "seg" };
            var arrow = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 0,0 L 4,4 L 0,8"), StrokeThickness = 1.6, Width = 5, Height = 9, Stretch = Stretch.Uniform,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            };
            arrow.SetResourceReference(Shape.StrokeProperty, "TFaintBrush");
            chev.Child = arrow;
            chev.MouseEnter += (_, _) => chev.SetResourceReference(Border.BackgroundProperty, "TOverlayBrush");
            chev.MouseLeave += (_, _) => chev.Background = Brushes.Transparent;
            chev.MouseLeftButtonUp += (_, e) => { if (!_editing) ShowChildren(chev, full); e.Handled = true; };
            DockPanel.SetDock(chev, Dock.Right);
            row.Children.Add(chev);
        }
        row.Children.Add(btn);
        return row;
    }

    /// <summary>Placed from the window's content, not from the segment: the menu would take the inset colors of the toolbar and lose its lines.</summary>
    private static ContextMenu MenuUnder(FrameworkElement anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom, MaxHeight = 420 };
        if (Window.GetWindow(anchor)?.Content is FrameworkElement root)
        {
            menu.PlacementTarget = root;
            menu.PlacementRectangle = anchor.TransformToAncestor(root).TransformBounds(new Rect(anchor.RenderSize));
        }
        return menu;
    }

    private async void ShowChildren(FrameworkElement anchor, string full)
    {
        List<string> dirs;
        if (full == FolderReader.ThisPc) dirs = DriveInfo.GetDrives().Select(d => d.Name).ToList();
        else if (full == FolderReader.Network) dirs = NetworkBrowser.MappedDrives().Select(d => d.FullPath).ToList();
        else if (ZipFolder.Is(full)) dirs = await Task.Run(() => { try { return ZipFolder.List(full, default).Where(i => i.IsDir).Select(i => i.FullPath).ToList(); } catch { return new List<string>(); } });
        else dirs = await Task.Run(() => SafeDirs(full).Take(300).ToList());
        var menu = MenuUnder(anchor);
        if (dirs.Count == 0) menu.Items.Add(new MenuItem { Header = Tr("(no subfolders)"), IsEnabled = false });
        foreach (var d in dirs)
        {
            string label = full == FolderReader.ThisPc ? d.TrimEnd('\\') : System.IO.Path.GetFileName(d);
            var mi = new MenuItem { Header = label.Replace("_", "__") };
            string target = d;
            mi.Click += (_, _) => PathSubmitted?.Invoke(target);
            menu.Items.Add(mi);
        }
        menu.IsOpen = true;
    }

    private static IEnumerable<string> SafeDirs(string dir)
    {
        try
        {
            var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = AppSettings.Current.ShowHidden ? 0 : FileAttributes.Hidden | FileAttributes.System };
            var list = Directory.EnumerateDirectories(dir, "*", opt).ToList();
            list.Sort((a, b) => Sorting.NaturalCompare(System.IO.Path.GetFileName(a), System.IO.Path.GetFileName(b)));
            return list;
        }
        catch { return Array.Empty<string>(); }
    }

    // ----------------------------------------------------------------------------------------------
    //  Typing a path
    // ----------------------------------------------------------------------------------------------

    public void BeginEdit()
    {
        if (_editing) { _edit.Focus(); _edit.SelectAll(); return; }
        _editing = true;
        _segments.Visibility = Visibility.Collapsed;
        _edit.Visibility = Visibility.Visible;
        _edit.Text = _path == FolderReader.ThisPc ? "" : _path == FolderReader.RecycleBin || _path == FolderReader.Network ? PathUtil.DisplayTitle(_path) : _path;
        SetResourceReference(BorderBrushProperty, "TAccentBrush");
        _edit.Focus();
        Keyboard.Focus(_edit);
        _edit.SelectAll();
    }

    private void EndEdit()
    {
        if (!_editing) return;
        _editing = false;
        _popup.IsOpen = false;
        _edit.Visibility = Visibility.Collapsed;
        _segments.Visibility = Visibility.Visible;
        SetResourceReference(BorderBrushProperty, "TLineBrush");
    }

    public event Action? EditEnded;
    /// <summary>Something to start was typed instead of a folder. Without a listener it is refused like an unknown path.</summary>
    public event Action<string>? CommandSubmitted;

    private void OnEditKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true; EndEdit(); EditEnded?.Invoke(); break;
            case Key.Enter:
                // the line chosen with the arrows is the one that opens, not the beginning that was typed
                if (_popup.IsOpen && _suggest.SelectedItem is string chosen) _edit.Text = chosen;
                e.Handled = true; Submit(); break;
            case Key.Down:
                if (_popup.IsOpen && _suggest.Items.Count > 0)
                {
                    e.Handled = true;
                    _suggest.SelectedIndex = Math.Min(_suggest.Items.Count - 1, _suggest.SelectedIndex + 1);
                    _suggest.ScrollIntoView(_suggest.SelectedItem);
                }
                break;
            case Key.Up:
                if (_popup.IsOpen && _suggest.Items.Count > 0)
                {
                    e.Handled = true;
                    _suggest.SelectedIndex = Math.Max(0, _suggest.SelectedIndex - 1);
                    _suggest.ScrollIntoView(_suggest.SelectedItem);
                }
                break;
            case Key.Tab:
                if (_popup.IsOpen && _suggest.Items.Count > 0)
                {
                    e.Handled = true;
                    Accept((string)(_suggest.SelectedItem ?? _suggest.Items[0]!));
                }
                break;
        }
    }

    private void Accept(string path)
    {
        _edit.Text = path.EndsWith('\\') ? path : path + "\\";
        _edit.CaretIndex = _edit.Text.Length;
        _edit.Focus();
        _suggestTimer.Stop(); _suggestTimer.Start();
    }

    /// <summary>Wander's own places by name ("recycle bin", "network", "\\\\computer", "shell:startup"), in English or in the app's language.</summary>
    private static string? PlaceByName(string text)
    {
        if (text.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return Wander.Services.ShellFolders.Resolve(text);
        if (FolderReader.IsServer(text)) return text.TrimEnd('\\');
        foreach (var (path, names) in new[]
        {
            (FolderReader.ThisPc, new[] { "this pc", Tr("This PC") }),
            (FolderReader.RecycleBin, new[] { "recycle bin", Tr("Recycle Bin") }),
            (FolderReader.Network, new[] { "network", Tr("Network") }),
        })
            if (names.Any(n => string.Equals(n, text, StringComparison.CurrentCultureIgnoreCase))) return path;
        return null;
    }

    private static string? UserFolder(string text)
    {
        foreach (var (path, names) in new[]
        {
            (Known.Desktop, new[] { "desktop", Tr("Desktop") }), (Known.Downloads, new[] { "downloads", Tr("Downloads") }),
            (Known.Documents, new[] { "documents", Tr("Documents") }), (Known.Pictures, new[] { "pictures", Tr("Pictures") }),
            (Known.Music, new[] { "music", Tr("Music") }), (Known.Videos, new[] { "videos", Tr("Videos") }),
        })
            if (path.Length > 0 && names.Any(n => string.Equals(n, text, StringComparison.CurrentCultureIgnoreCase))) return path;
        return null;
    }

    private int _submitted;

    private async void Submit()
    {
        string text = Environment.ExpandEnvironmentVariables(_edit.Text.Trim().Trim('"'));
        if (text.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.IsFile) text = uri.LocalPath;
        if (text.Length == 0) { EndEdit(); PathSubmitted?.Invoke(FolderReader.ThisPc); return; }
        if (PlaceByName(text) is { } place) { EndEdit(); PathSubmitted?.Invoke(place); return; }
        if (text.Length == 2 && text[1] == ':') text += "\\";
        // "folder\\sub" starts from the open folder, not from where the program happens to run
        string raw = _edit.Text.Trim();
        bool full = System.IO.Path.IsPathRooted(text);
        try { text = full || FolderReader.IsVirtual(_path) ? System.IO.Path.GetFullPath(text) : System.IO.Path.GetFullPath(System.IO.Path.Combine(_path, text)); } catch { }
        bool dirThere, fileThere;
        if (Reach.IsRemote(text))
        {
            // a computer of the network may take long to answer: the window stays usable, and typing something else forgets this one
            int mine = ++_submitted;
            string typed = _edit.Text;
            _edit.Opacity = 0.6;
            (dirThere, fileThere) = await Task.Run(() => { bool d = Directory.Exists(text); return (d, !d && File.Exists(text)); });
            if (mine == _submitted) _edit.Opacity = 1;
            if (mine != _submitted || !_editing || _edit.Text != typed) return;
        }
        else { _submitted++; _edit.Opacity = 1; dirThere = Directory.Exists(text); fileThere = !dirThere && File.Exists(text); }
        // the inside of an archive (only the main window goes there: a file to open or save cannot be in one)
        if (!dirThere && CommandSubmitted != null && ZipFolder.Is(text)) dirThere = true;
        if (dirThere) { EndEdit(); PathSubmitted?.Invoke(text); return; }
        if (fileThere)
        {
            EndEdit();
            string? dir = System.IO.Path.GetDirectoryName(text);
            if (dir != null) PathSubmitted?.Invoke(dir + "|" + System.IO.Path.GetFileName(text));
            return;
        }
        // "Documents", "Downloads": the folders of the account, unless the open folder has one of that name
        if (!full && UserFolder(raw.Trim('"')) is { } mine2) { EndEdit(); PathSubmitted?.Invoke(mine2); return; }
        // not a place: a web address, "ms-settings:display" or a program ("cmd", "notepad a.txt") opens, as in the Windows explorer
        if (!full && CommandSubmitted != null && Wander.Services.RunCommand.Resolve(raw, Reach.IsRemote(_path) ? "" : _path) is { } run
            && (run.Kind != Wander.Services.RunKind.Program || !run.Target.Contains('\\') || System.IO.Path.IsPathRooted(run.Target)))
        {
            EndEdit(); EditEnded?.Invoke(); CommandSubmitted(raw);
            return;
        }
        // path not found: the field briefly turns red, without losing anything that was typed
        _edit.SetResourceReference(Control.ForegroundProperty, "TDangerBrush");
        SetResourceReference(BorderBrushProperty, "TDangerBrush");
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        t.Tick += (_, _) => { t.Stop(); _edit.SetResourceReference(Control.ForegroundProperty, "TTextBrush"); if (_editing) SetResourceReference(BorderBrushProperty, "TAccentBrush"); };
        t.Start();
    }

    private async Task UpdateSuggestionsAsync()
    {
        if (!_editing) return;
        string text = _edit.Text;
        int version = ++_suggestVersion;
        string expanded = Environment.ExpandEnvironmentVariables(text.TrimStart().TrimStart('"')).Replace('/', '\\');
        string dir, prefix;
        if (expanded.Length == 2 && expanded[1] == ':') expanded += "\\";
        int slash = expanded.LastIndexOf('\\');
        dir = expanded.Substring(0, slash + 1);
        prefix = expanded.Substring(slash + 1);
        if (!System.IO.Path.IsPathRooted(dir))
        {
            // the beginning of a folder of the open folder
            if (expanded.Length == 0 || FolderReader.IsVirtual(_path) || Reach.IsRemote(_path)) { _popup.IsOpen = false; return; }
            try { dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(_path, dir)); } catch { _popup.IsOpen = false; return; }
        }
        var names = System.Globalization.CultureInfo.CurrentCulture.CompareInfo;
        var results = await Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(dir)) return new List<string>();
                return SafeDirs(dir)
                    .Where(d => prefix.Length == 0 || names.IsPrefix(System.IO.Path.GetFileName(d), prefix, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace))
                    .Take(8).ToList();
            }
            catch { return new List<string>(); }
        });
        if (version != _suggestVersion || !_editing) return;
        if (results.Count == 0 || (results.Count == 1 && string.Equals(results[0].TrimEnd('\\'), expanded.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
        {
            _popup.IsOpen = false;
            return;
        }
        _suggest.ItemsSource = results;
        _suggest.SelectedIndex = -1;
        _popup.Width = Math.Max(280, ActualWidth);
        _popup.IsOpen = true;
    }
}
