using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>Two folders made alike: chosen, compared, shown, and only then copied.</summary>
internal sealed class SyncWindow
{
    private readonly Window _w;
    private readonly TextBox _a, _b;
    private readonly TextBlock _state = Dialogs.Muted("");
    private readonly StackPanel _list = new();
    private readonly CheckBox _there = new() { IsChecked = true, Margin = new Thickness(0, 10, 0, 4) }, _back = new() { IsChecked = true, Margin = new Thickness(0, 10, 0, 4) };
    private readonly Button _go, _compare;
    private readonly Action<OperationJob> _enqueue;
    private CancellationTokenSource? _cts;
    private FolderSync? _plan;
    private string _from = "", _to = "";

    public static void Show(Window owner, string a, string b, Action<OperationJob> enqueue) => new SyncWindow(owner, a, b, enqueue)._w.Show();

    private SyncWindow(Window owner, string a, string b, Action<OperationJob> enqueue)
    {
        _enqueue = enqueue;
        _w = Dialogs.Create(owner, Tr("Synchronize two folders"), 680);
        var root = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        root.Children.Add(new TextBlock { Text = Tr("Synchronize two folders"), FontSize = 16, FontWeight = FontWeights.SemiBold });
        var help = Dialogs.Muted(Tr("Files missing on one side, or older there, are copied from the other. Nothing is deleted, and a replaced file goes to the Recycle Bin when its drive has one."));
        help.Margin = new Thickness(0, 4, 0, 10);
        root.Children.Add(help);
        _a = Field(root, Tr("First folder"), a); _b = Field(root, Tr("Second folder"), b);
        _compare = Dialogs.MakeButton(Tr("Compare"), (Style)Application.Current.Resources["WanderButton"], true);
        _compare.Click += (_, _) => Compare();
        _state.TextWrapping = TextWrapping.Wrap; _state.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(_state);
        root.Children.Add(new ScrollViewer { Content = _list, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        _go = Dialogs.MakeButton(Tr("Synchronize"), (Style)Application.Current.Resources["AccentButton"]);
        _go.IsEnabled = false;
        _go.Click += (_, _) => Go();
        _there.Click += (_, _) => Ready(); _back.Click += (_, _) => Ready();
        var close = Dialogs.MakeButton(Tr("Cancel"), (Style)Application.Current.Resources["WanderButton"], false, true);
        close.Click += (_, _) => _w.Close();
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Children = { close, _compare, _go } });
        _a.TextChanged += (_, _) => Forget(); _b.TextChanged += (_, _) => Forget();
        _w.Content = root;
        _w.Closed += (_, _) => _cts?.Cancel();
        _w.Loaded += (_, _) => { if (_a.Text.Length > 0 && _b.Text.Length > 0) Compare(); else (_a.Text.Length == 0 ? _a : _b).Focus(); };
    }

    private TextBox Field(StackPanel root, string label, string path)
    {
        root.Children.Add(Dialogs.Muted(label, 12.5));
        var box = new TextBox { Text = path, Height = 32, VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        var pick = Dialogs.MakeButton(Tr("Browse"), (Style)Application.Current.Resources["WanderButton"]);
        pick.Click += (_, _) => { var d = new Microsoft.Win32.OpenFolderDialog { Title = label }; if (Directory.Exists(box.Text)) d.InitialDirectory = box.Text; if (d.ShowDialog(_w) == true) box.Text = d.FolderName; };
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 8) };
        DockPanel.SetDock(pick, Dock.Right);
        row.Children.Add(pick); row.Children.Add(box);
        root.Children.Add(row);
        return box;
    }

    /// <summary>The folders have changed: what was compared is no longer what would be copied.</summary>
    private void Forget() { _cts?.Cancel(); _plan = null; _list.Children.Clear(); _state.Text = ""; _go.IsEnabled = false; }

    private async void Compare()
    {
        Forget();
        string a = PathUtil.Tidy(_a.Text.Trim().Trim('"')), b = PathUtil.Tidy(_b.Text.Trim().Trim('"'));
        var cts = _cts = new CancellationTokenSource();
        _state.Text = Tr("Comparing…");
        try
        {
            string? no = await Task.Run(() =>
                !Path.IsPathFullyQualified(a) || !Directory.Exists(a) ? Tr("Folder not found: {0}", a) : !Path.IsPathFullyQualified(b) || !Directory.Exists(b) ? Tr("Folder not found: {0}", b)
                : Overlap(a, b) ? Tr("Choose two folders that are not inside one another.") : null);
            if (cts.IsCancellationRequested) return;
            if (no != null) { _state.Text = no; return; }
            var plan = await Task.Run(() => FolderSync.Compare(a, b, cts.Token, n => _w.Dispatcher.BeginInvoke(() => { if (_plan == null && !cts.IsCancellationRequested) _state.Text = Tr("Comparing…") + " " + n.ToString("N0"); })));
            if (cts.IsCancellationRequested) return;
            _plan = plan; _from = a; _to = b;
            Render(plan);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { _state.Text = ex.Message; }
    }

    internal static bool Overlap(string a, string b)
    {
        a = Path.TrimEndingDirectorySeparator(SameItem.RealPath(a) ?? a); b = Path.TrimEndingDirectorySeparator(SameItem.RealPath(b) ?? b);
        return a.Equals(b, StringComparison.OrdinalIgnoreCase) || PathUtil.IsSubPath(a, b) || PathUtil.IsSubPath(b, a);
    }

    private void Render(FolderSync p)
    {
        _state.Text = p.There.Count + p.Back.Count == 0 && p.Unclear.Count + p.Unread.Count == 0 ? Tr("The two folders are already the same.") : p.Same > 0 ? Tr("Already the same: {0}", Format.Count(p.Same, "file", "files")) : "";
        Side(_there, p.There, _to); Side(_back, p.Back, _from);
        Left(Tr("Left alone: same date but another content"), p.Unclear);
        Left(Tr("Could not be read"), p.Unread);
        Ready();

        void Side(CheckBox box, List<FolderSync.Item> items, string to)
        {
            if (items.Count == 0) return;
            int newer = items.Count(i => i.Replaces);
            box.Content = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, MaxWidth = 590, Text = Tr("To {0}", to) + "\n" + string.Join(" · ", new[] { items.Count > newer ? Format.Count(items.Count - newer, "new file", "new files") : "", newer > 0 ? Format.Count(newer, "newer file", "newer files") : "", Format.Size(items.Sum(i => i.Size)) }.Where(s => s.Length > 0)) };
            _list.Children.Add(box);
            Names(items.Select(i => (i.Replaces ? "↻  " : "+  ") + i.Name), items.Count);
        }
        void Left(string title, List<string> names)
        {
            if (names.Count == 0) return;
            _list.Children.Add(new TextBlock { Text = $"{title} ({names.Count:N0})", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4), TextWrapping = TextWrapping.Wrap });
            Names(names, names.Count);
        }
        void Names(IEnumerable<string> names, int count)
        {
            foreach (var n in names.Take(100)) { var t = Dialogs.Muted(n, 12.5); t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; t.Margin = new Thickness(24, 0, 0, 0); _list.Children.Add(t); }
            if (count > 100) { var t = Dialogs.Muted(Tr("… and {0} more", count - 100), 12.5); t.Margin = new Thickness(24, 0, 0, 0); _list.Children.Add(t); }
        }
    }

    private void Ready() => _go.IsEnabled = _plan != null && (_there.IsChecked == true && _plan.There.Count > 0 || _back.IsChecked == true && _plan.Back.Count > 0);

    private void Go()
    {
        if (_plan == null) return;
        var none = new List<FolderSync.Item>();
        foreach (var job in FolderSync.Jobs(_from, _to, _there.IsChecked == true ? _plan.There : none, _back.IsChecked == true ? _plan.Back : none)) _enqueue(job);
        _w.Close();
    }
}
