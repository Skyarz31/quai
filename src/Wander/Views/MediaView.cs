using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// Plays a video or a sound with what Windows can play: a picture, a play button, a bar to move in it, the time and the sound switch. Nothing is
/// opened before Play is pressed, so that a file that is only selected can still be renamed or deleted.
/// </summary>
internal sealed class MediaView : Grid
{
    private static readonly HashSet<string> VideoExts = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v", ".mpg", ".mpeg", ".3gp", ".mts", ".m2ts" };
    private static readonly HashSet<string> AudioExts = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".wav", ".flac", ".m4a", ".aac", ".wma", ".ogg", ".opus" };
    public static bool IsVideo(string ext) => VideoExts.Contains(ext);
    public static bool IsAudio(string ext) => AudioExts.Contains(ext);

    /// <summary>Kept from one file to the next while Wander runs.</summary>
    internal static bool Muted;

    private readonly string _path;
    private readonly Image _picture = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
    private readonly Grid _screen = new() { Background = Brushes.Transparent, Cursor = Cursors.Hand };
    private readonly Button _play = new() { FontFamily = Skin.Icons, Content = "\uE768", Width = 34, Height = 34 };
    private readonly Button _sound = new() { FontFamily = Skin.Icons, Width = 34, Height = 34 };
    private readonly ProgressBar _bar = new() { Height = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _seek = new() { Background = Brushes.Transparent, Height = 24, Cursor = Cursors.Hand, Margin = new Thickness(8, 0, 10, 0) };
    private readonly TextBlock _time = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private MediaElement? _media;

    public bool Playing { get; private set; }
    public TimeSpan Position => _media?.Position ?? TimeSpan.Zero;
    public bool Failed { get; private set; }

    public MediaView(FileItem item)
    {
        _path = item.FullPath;
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _picture.Source = item.Icon ?? IconCache.GetFast(item);
        _picture.MaxWidth = _picture.MaxHeight = 96;
        _screen.Children.Add(_picture);
        _screen.MouseLeftButtonUp += (_, _) => Toggle();
        Children.Add(_screen);

        var bar = new DockPanel { Margin = new Thickness(0, 6, 0, 2) };
        foreach (var b in new[] { _play, _sound }) b.Style = (Style)Application.Current.Resources["IconButton"];
        _play.ToolTip = Tr("Play or pause"); _sound.ToolTip = Tr("Sound on or off");
        System.Windows.Automation.AutomationProperties.SetName(_play, Tr("Play or pause"));
        System.Windows.Automation.AutomationProperties.SetName(_sound, Tr("Sound on or off"));
        _play.Click += (_, _) => Toggle();
        _sound.Click += (_, _) => { Muted = !Muted; if (_media != null) _media.IsMuted = Muted; ShowSound(); };
        _time.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        _bar.Style = (Style)Application.Current.Resources["Gauge"];
        _bar.Maximum = 1000;
        _seek.Child = _bar;
        _seek.MouseLeftButtonDown += (_, e) => { _seek.CaptureMouse(); SeekTo(e.GetPosition(_seek).X / Math.Max(1, _seek.ActualWidth)); e.Handled = true; };
        _seek.MouseMove += (_, e) => { if (_seek.IsMouseCaptured) SeekTo(e.GetPosition(_seek).X / Math.Max(1, _seek.ActualWidth)); };
        _seek.MouseLeftButtonUp += (_, _) => _seek.ReleaseMouseCapture();
        DockPanel.SetDock(_play, Dock.Left); DockPanel.SetDock(_sound, Dock.Right); DockPanel.SetDock(_time, Dock.Right);
        bar.Children.Add(_play); bar.Children.Add(_sound); bar.Children.Add(_time); bar.Children.Add(_seek);
        SetRow(bar, 1); Children.Add(bar);
        ShowSound();

        _tick.Tick += (_, _) => ShowTime();
        Unloaded += (_, _) => Stop();
        _ = ShowPicture();
    }

    private void ShowSound() => _sound.Content = Muted ? "\uE74F" : "\uE767";

    /// <summary>The picture Windows keeps of the video, or the cover of the album.</summary>
    private async Task ShowPicture()
    {
        var img = await IconCache.ThumbnailAsync(_path, 768);
        if (img == null || _media is { HasVideo: true }) return;
        _picture.MaxWidth = _picture.MaxHeight = double.PositiveInfinity;
        _picture.Source = img;
    }

    public void Toggle()
    {
        if (Failed) return;
        if (_media == null) { Open(); return; }
        if (Playing) _media.Pause(); else _media.Play();
        SetPlaying(!Playing);
    }

    private void SetPlaying(bool on)
    {
        Playing = on;
        _play.Content = on ? "\uE769" : "\uE768";
        if (on) _tick.Start(); else _tick.Stop();
    }

    private void Open()
    {
        _media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, ScrubbingEnabled = true, IsMuted = Muted, Source = new Uri(_path) };
        _media.MediaOpened += (_, _) => { if (_media is { HasVideo: true }) _picture.Visibility = Visibility.Hidden; ShowTime(); };
        _media.MediaEnded += (_, _) => { Stop(); ShowTime(); };       // the file is free again
        _media.MediaFailed += (_, _) =>
        {
            Stop(); Failed = true; _play.IsEnabled = false;
            var t = new TextBlock { Text = Tr("This media cannot be played here."), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            _screen.Children.Add(t);
        };
        _screen.Children.Add(_media);
        _media.Play();
        SetPlaying(true);
    }

    private void SeekTo(double part)
    {
        if (_media == null && !Failed) Open();
        if (_media is { NaturalDuration: { HasTimeSpan: true } d }) { _media.Position = d.TimeSpan * Math.Clamp(part, 0, 1); ShowTime(); }
    }

    private void ShowTime()
    {
        if (_media is not { NaturalDuration: { HasTimeSpan: true } d }) { _bar.Value = 0; return; }
        var all = d.TimeSpan;
        _bar.Value = all.TotalSeconds > 0 ? 1000 * _media.Position.TotalSeconds / all.TotalSeconds : 0;
        _time.Text = $"{Clock(_media.Position)} / {Clock(all)}";
    }

    internal static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    /// <summary>Stops and closes the file.</summary>
    public void Stop()
    {
        SetPlaying(false);
        if (_media == null) return;
        _media.Stop(); _media.Close();
        _screen.Children.Remove(_media);
        _media = null;
        _picture.Visibility = Visibility.Visible;
    }

    /// <summary>Length, title, artist, album and picture size, as Windows knows them.</summary>
    public static Task<List<(string Label, string Value)>> Facts(string path) => Task.Run(async () =>
    {
        var l = new List<(string, string)>();
        try
        {
            if (Reach.IsRemote(path)) return l;
            var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            if (IsVideo(System.IO.Path.GetExtension(path)))
            {
                var v = await file.Properties.GetVideoPropertiesAsync();
                if (v.Duration > TimeSpan.Zero) l.Add((Tr("Length"), Clock(v.Duration)));
                if (v.Width > 0) l.Add((Tr("Dimensions"), $"{v.Width} × {v.Height}"));
            }
            else
            {
                var m = await file.Properties.GetMusicPropertiesAsync();
                if (m.Duration > TimeSpan.Zero) l.Add((Tr("Length"), Clock(m.Duration)));
                if (m.Title.Length > 0) l.Add((Tr("Title"), m.Title));
                if (m.Artist.Length > 0) l.Add((Tr("Artist"), m.Artist));
                if (m.Album.Length > 0) l.Add((Tr("Album"), m.Album));
            }
        }
        catch { }
        return l;
    });
}
