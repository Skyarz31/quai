using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// Versions: what is installed, whether a newer one exists, and every published release with its size, date and notes.
/// Any version can be installed, so going back to an older one is as easy as updating.
/// </summary>
public sealed class VersionsWindow
{
    /// <summary>Set by the background check at startup; read by the sidebar badge.</summary>
    public static Version? Available { get; private set; }
    public static event Action? AvailabilityChanged;

    private readonly Window _w;
    private readonly Updater _updater = new();
    private readonly Func<bool> _busy;
    private readonly StackPanel _list = new();
    private readonly TextBlock _status = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly Button _check = new() { Content = Tr("Check for updates"), MinWidth = 150, Height = 34 };
    private readonly CancellationTokenSource _closing = new();
    private CancellationTokenSource? _download;
    private bool _installing;
    private List<ReleaseInfo> _releases = new();

    /// <param name="install">"Update" was clicked already: the newest version is downloaded at once, without another question.</param>
    public static void Show(Window owner, Func<bool> operationsRunning, bool install = false) => new VersionsWindow(owner, operationsRunning) { _installNewest = install };
    private bool _installNewest;

    /// <summary>Background check at startup, every ten minutes while Wander is open and when its window comes back to the front (GitHub is asked at most
    /// once in ten minutes): only records whether a newer stable release exists.</summary>
    public static async void CheckInBackground()
    {
        var s = AppSettings.Current;
        // bench / screenshots only: pretend a newer version is out (read-only settings, nothing is downloaded)
        if (App.Secondary && Environment.GetEnvironmentVariable("WANDER_FAKE_UPDATE") is { } fake && Version.TryParse(fake, out var fv)) { SetAvailable(fv); return; }
        if (!s.CheckUpdates || App.Secondary) { return; }
        if (s.KnownLatest.Length > 0 && Version.TryParse(s.KnownLatest, out var known) && known > Updater.Current) SetAvailable(known);
        if (!Due(s.LastUpdateCheck, DateTime.UtcNow) || !Due(_lastTry, DateTime.UtcNow)) return;
        _lastTry = DateTime.UtcNow.Ticks;      // offline: not at each return to the window either
        try
        {
            var list = await new Updater().ListReleasesAsync();
            s.LastUpdateCheck = DateTime.UtcNow.Ticks;
            var latest = list.FirstOrDefault(r => r.HasAsset);
            s.KnownLatest = latest?.Version.ToString() ?? "";
            AppSettings.Notify(raise: false);
            SetAvailable(latest != null && latest.Version > Updater.Current ? latest.Version : null);
        }
        catch { /* offline or rate limited: try again in ten minutes */ }
    }

    private static long _lastTry;

    /// <summary>Ten minutes have passed since the last check (a little less, for the timer), or the clock of the PC went back.</summary>
    internal static bool Due(long last, DateTime now) => (now - new DateTime(last, DateTimeKind.Utc)).TotalMinutes is < 0 or >= 9.5;

    private static void SetAvailable(Version? v)
    {
        if (Available == v) return;
        Available = v;
        AvailabilityChanged?.Invoke();
    }

    private VersionsWindow(Window owner, Func<bool> busy)
    {
        _busy = busy;
        _w = Dialogs.Create(owner, Tr("Versions"), 700);
        _w.SizeToContent = SizeToContent.Manual; _w.Height = 640; _w.MinHeight = 420; _w.MinWidth = 520; _w.ResizeMode = ResizeMode.CanResize;
        var root = new Grid { Margin = new Thickness(22, 18, 22, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var head = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel();
        title.Children.Add(new TextBlock { Text = Tr("Wander {0}", Updater.Current), FontSize = 18, FontWeight = FontWeights.SemiBold });
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        _status.Margin = new Thickness(0, 4, 12, 0);
        title.Children.Add(_status);
        head.Children.Add(title);
        _check.Style = (Style)Application.Current.Resources["WanderButton"];
        Grid.SetColumn(_check, 1); head.Children.Add(_check);
        root.Children.Add(head);
        var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list };
        Grid.SetRow(sv, 1); root.Children.Add(sv);
        _w.Content = root;
        _check.Click += (_, _) => Refresh();
        _w.Closed += (_, _) => { _closing.Cancel(); _download?.Cancel(); };
        _w.Loaded += (_, _) => Refresh();
        _w.Show();
    }

    private async void Refresh()
    {
        if (_installing) return;
        _check.IsEnabled = false;
        _status.Text = Tr("Checking…");
        try
        {
            _releases = await _updater.ListReleasesAsync(_closing.Token);
            AppSettings.Current.LastUpdateCheck = DateTime.UtcNow.Ticks;
            var latest = _releases.FirstOrDefault(r => r.HasAsset);
            AppSettings.Current.KnownLatest = latest?.Version.ToString() ?? "";
            AppSettings.Notify(raise: false);
            SetAvailable(latest != null && latest.Version > Updater.Current ? latest.Version : null);
            _status.Text = Available != null ? Tr("Version {0} is available.", Available) : Tr("You are up to date.");
            Render();
            if (_installNewest && Available != null && _list.Children[_releases.IndexOf(latest!)] is ReleaseCard card) Install(latest!, card, asked: true);
            _installNewest = false;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _status.Text = Tr("Could not check for updates: {0}", ex is System.Net.Http.HttpRequestException ? Tr("no connection") : ex.Message); }
        finally { _check.IsEnabled = true; }
    }

    private void Render()
    {
        _list.Children.Clear();
        var latest = _releases.FirstOrDefault(r => r.HasAsset);
        foreach (var r in _releases) _list.Children.Add(new ReleaseCard(this, r, r == latest));
        if (_releases.Count == 0) _list.Children.Add(new TextBlock { Text = Tr("No published version yet."), Margin = new Thickness(0, 12, 0, 0) });
    }

    private async void Install(ReleaseInfo r, ReleaseCard card, bool asked = false)
    {
        if (_installing) return;
        string? exe = Environment.ProcessPath;
        if (exe == null) return;
        if (_busy()) { Toast.Show(Tr("Wait for the running file operations to finish before changing version."), true); return; }
        if (!Updater.CanWriteNextTo(exe)) { Dialogs.Info(_w, Tr("Cannot install here"), Tr("Wander cannot write to its own folder ({0}). Move Wander.exe to a folder you own, then try again. Wander never asks for administrator rights on its own.", Path.GetDirectoryName(exe) ?? "")); return; }
        bool newer = r.Version > Updater.Current;
        string message = r.Version == Updater.Current
            ? Tr("Reinstall version {0}? Wander restarts. Your settings are kept.", r.Version)
            : newer ? Tr("Update to version {0}? Wander restarts. Your settings are kept.", r.Version)
                    : Tr("Go back to version {0}? Wander restarts. Your settings are kept, but features added since may be missing.", r.Version);
        if (!asked && !Dialogs.Confirm(_w, newer ? Tr("Update") : Tr("Change version"), message, null, newer ? Tr("Update") : Tr("Install"), false)) return;

        _installing = true; _check.IsEnabled = false;
        var cts = _download = new CancellationTokenSource();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var progress = new Progress<(long Done, long Total)>(p => card.ShowProgress(p.Done, p.Total, clock.Elapsed.TotalSeconds));
            card.BeginDownload(() => cts.Cancel());
            string file = await _updater.DownloadAsync(r, exe, progress, cts.Token);
            card.ShowStatus(Tr("Installing…"));
            Updater.Install(file, exe);
            Updater.Relaunch(exe);
            App.Quitting = true;
            Application.Current.MainWindow?.Close();
        }
        catch (OperationCanceledException) { card.Reset(); }
        catch (Exception ex) { card.Reset(); Toast.Show(Tr("Installation failed: {0}", ex.Message), true); }
        finally { _installing = false; _check.IsEnabled = true; }
    }

    // ------------------------------------------------------------------------------------------------

    private sealed class ReleaseCard : Border
    {
        private readonly VersionsWindow _owner;
        private readonly ReleaseInfo _r;
        private readonly Border _notesHost = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
        private readonly Button _chevron = new() { Content = "\uE70D", FontFamily = Skin.Icons, Width = 30, Height = 30, FontSize = 12 };
        private readonly ContentControl _action = new() { VerticalAlignment = VerticalAlignment.Center };
        private bool _notesLoaded;

        public ReleaseCard(VersionsWindow owner, ReleaseInfo r, bool latest)
        {
            _owner = owner; _r = r;
            Style = (Style)Application.Current.Resources["Tile"];
            Padding = new Thickness(14, 12, 14, 12); Margin = new Thickness(0, 0, 0, 8);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _chevron.Style = (Style)Application.Current.Resources["IconButton"];
            _chevron.ToolTip = Tr("What's new in this version");
            _chevron.Click += (_, _) => ToggleNotes();
            grid.Children.Add(_chevron);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new TextBlock { Text = r.Version.ToString(), FontSize = 15, FontWeight = FontWeights.SemiBold });
            if (r.Version == Updater.Current) line.Children.Add(Badge(Tr("Installed"), "TOkBrush"));
            if (latest) line.Children.Add(Badge(Tr("Latest"), "TAccentBrush"));
            info.Children.Add(line);
            string sub = r.Published == default ? "" : r.Published.ToString("d", System.Globalization.CultureInfo.CurrentCulture);
            sub += (sub.Length > 0 ? " · " : "") + (r.HasAsset ? (r.Version == Updater.Current ? Format.Size(r.AssetSize) : Tr("{0} to download", Format.Size(r.AssetSize))) : Tr("No file for this edition"));
            var subText = new TextBlock { Text = sub, FontSize = 12.5, Margin = new Thickness(0, 2, 0, 0) };
            subText.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            info.Children.Add(subText);
            Grid.SetColumn(info, 1); grid.Children.Add(info);

            Reset();
            Grid.SetColumn(_action, 2); grid.Children.Add(_action);
            Grid.SetRow(_notesHost, 1); Grid.SetColumnSpan(_notesHost, 3); grid.Children.Add(_notesHost);
            Child = grid;
        }

        private static Border Badge(string text, string brushKey)
        {
            var b = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(8, 1, 0, 0), BorderThickness = new Thickness(1) };
            b.SetResourceReference(Border.BorderBrushProperty, brushKey);
            var t = new TextBlock { Text = text, FontSize = 11.5 };
            t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            b.Child = t;
            return b;
        }

        /// <summary>The action button: Update, Go back to this version, or Reinstall.</summary>
        public void Reset()
        {
            string label = _r.Version == Updater.Current ? Tr("Reinstall") : _r.Version > Updater.Current ? Tr("Update") : Tr("Go back to this version");
            var btn = new Button { Content = label, MinWidth = 120, Height = 32, IsEnabled = _r.HasAsset };
            btn.Style = (Style)Application.Current.Resources[_r.Version > Updater.Current ? "AccentButton" : "WanderButton"];
            btn.Click += (_, _) => _owner.Install(_r, this);
            _action.Content = btn;
        }

        private TextBlock? _progressText;
        private ProgressBar? _bar;

        public void BeginDownload(Action cancel)
        {
            _bar = new ProgressBar { Style = (Style)Application.Current.Resources["Gauge"], Height = 6, Width = 200, Maximum = 1 };
            _progressText = new TextBlock { FontSize = 12, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            _progressText.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            var cancelBtn = new Button { Content = "\uE711", FontFamily = Skin.Icons, Width = 28, Height = 28, FontSize = 11, ToolTip = Tr("Cancel"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 0, 0, 0) };
            cancelBtn.Style = (Style)Application.Current.Resources["IconButton"];
            cancelBtn.Click += (_, _) => cancel();
            var left = new StackPanel(); left.Children.Add(_bar); left.Children.Add(_progressText);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(left); row.Children.Add(cancelBtn);
            _action.Content = row;
        }

        public void ShowProgress(long done, long total, double seconds)
        {
            if (_bar == null || _progressText == null || total <= 0) return;
            _bar.Value = (double)done / total;
            string speed = seconds > 0.5 ? $" · {Format.Size((long)(done / seconds))}/s" : "";
            _progressText.Text = $"{Format.Size(done)} / {Format.Size(total)}{speed}";
        }

        public void ShowStatus(string text)
        {
            var t = new TextBlock { Text = text, FontSize = 13 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            _action.Content = t;
        }

        private async void ToggleNotes()
        {
            bool show = _notesHost.Visibility != Visibility.Visible;
            _notesHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _chevron.Content = show ? "\uE70E" : "\uE70D";
            if (!show || _notesLoaded) return;
            _notesLoaded = true;
            _notesHost.Child = new TextBlock { Text = Tr("Loading…"), FontSize = 13 };
            string md;
            try { md = await _owner._updater.NotesAsync(_r, Loc.Current, _owner._closing.Token); }
            catch (OperationCanceledException) { return; }
            catch { md = _r.Body; }
            _notesHost.Child = md.Trim().Length == 0 ? new TextBlock { Text = Tr("No notes for this version.") } : NotesView.Build(md);
        }
    }
}
