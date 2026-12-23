using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// Quick Look: press Space on a file to see it large (images, text, PDF first page, audio and video), Space or Esc to close,
/// Left/Right to move to the previous/next file of the folder. Nothing is written or locked.
/// </summary>
public sealed class QuickLook
{
    private static QuickLook? _open;
    private static readonly HashSet<string> Video = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v", ".mpg", ".mpeg" };
    private static readonly HashSet<string> Audio = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".wav", ".flac", ".m4a", ".aac", ".wma", ".ogg", ".opus" };
    private static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".tif", ".tiff", ".webp", ".jfif" };
    private const int MaxText = 256 * 1024;

    private readonly Window _w;
    private readonly Grid _body = new();
    private readonly TextBlock _info = new() { FontSize = 12.5, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Func<int, FileItem?> _neighbor;
    private CancellationTokenSource? _cts;
    private MediaElement? _media;
    private FileItem? _item;

    /// <summary>Opens Quick Look for <paramref name="item"/>, or closes it if it is already open.</summary>
    public static void Toggle(Window owner, FileItem item, Func<int, FileItem?> neighbor)
    {
        if (_open != null) { _open._w.Close(); return; }
        _open = new QuickLook(owner, item, neighbor);
    }

    private QuickLook(Window owner, FileItem item, Func<int, FileItem?> neighbor)
    {
        _neighbor = neighbor;
        _w = Dialogs.Create(owner, item.Name, Math.Max(640, owner.ActualWidth * 0.72));
        _w.SizeToContent = SizeToContent.Manual;
        _w.Height = Math.Max(420, owner.ActualHeight * 0.78);
        _w.ResizeMode = ResizeMode.CanResize;
        var root = new Grid { Margin = new Thickness(16, 12, 16, 12) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(_body);
        _info.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        Grid.SetRow(_info, 1); root.Children.Add(_info);
        _w.Content = root;
        _w.PreviewKeyDown += OnKey;
        _w.Closed += (_, _) => { _cts?.Cancel(); StopMedia(); _open = null; owner.Activate(); };
        _w.Show();
        _ = Load(item);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space when _media == null || Keyboard.Modifiers != ModifierKeys.None:
            case Key.Escape:
                _w.Close(); e.Handled = true; break;
            case Key.Space: TogglePlayback(); e.Handled = true; break;
            case Key.Right or Key.Down: Step(1); e.Handled = true; break;
            case Key.Left or Key.Up: Step(-1); e.Handled = true; break;
        }
    }

    private void Step(int d)
    {
        var next = _neighbor(d);
        if (next != null) _ = Load(next);
    }

    private bool _paused;
    private void TogglePlayback() { if (_media == null) return; if (_paused) _media.Play(); else _media.Pause(); _paused = !_paused; }
    private void StopMedia() { if (_media != null) { _media.Stop(); _media.Close(); _media = null; } }

    private static TextBlock Message(string text)
    {
        var t = new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, FontSize = 14, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        return t;
    }

    private static Image Portrait(FileItem it) => new() { Source = IconCache.Large(it), Width = 160, Height = 160 };

    private async Task Load(FileItem it)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var ct = cts.Token;
        StopMedia();
        _item = it;
        _w.Title = it.Name;
        _body.Children.Clear();
        _info.Text = it.IsDir ? Tr("Folder") : $"{IconCache.TypeName(it)} · {Format.Size(it.Size)} · {Format.Date(it.Modified)}";
        string ext = it.Ext;
        try
        {
            if (it.IsDir || it.IsDrive)
            {
                _body.Children.Add(Portrait(it));
                if (it.IsDrive || Reach.IsRemote(it.FullPath)) return;
                string counts = await Task.Run(() => PreviewPane.CountChildren(it.FullPath, ct), ct);
                if (!ct.IsCancellationRequested) _info.Text = Tr("Folder") + " · " + counts + " · " + Format.Date(it.Modified);
                return;
            }
            if (Images.Contains(ext))
            {
                var bmp = await Task.Run(() => LoadBitmap(it.FullPath), ct);
                if (ct.IsCancellationRequested) return;
                if (bmp == null) { _body.Children.Add(Message(Tr("Preview unavailable."))); return; }
                _body.Children.Add(new Image { Source = bmp, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly });
                _info.Text += " · " + (await Task.Run(() => MediaInfo.ReadImageSize(it.FullPath), ct) ?? $"{bmp.PixelWidth} × {bmp.PixelHeight}");
            }
            else if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                var page = await RenderPdfFirstPage(it.FullPath);
                if (ct.IsCancellationRequested) return;
                if (page == null) { _body.Children.Add(Message(Tr("Preview unavailable."))); return; }
                _body.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Image { Source = page, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center } });
                _info.Text += " · " + Tr("first page");
            }
            else if (Video.Contains(ext) || Audio.Contains(ext))
            {
                _media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform, Source = new Uri(it.FullPath) };
                if (Audio.Contains(ext)) _body.Children.Add(Portrait(it));
                _body.Children.Add(_media);
                _paused = false;
                _media.MediaFailed += (_, _) => { _body.Children.Clear(); _body.Children.Add(Message(Tr("This media cannot be played here."))); _media = null; };
                _media.Play();
                _info.Text += " · " + Tr("Space: pause");
            }
            else
            {
                string? text = await Task.Run(() => ReadText(it.FullPath), ct);
                if (ct.IsCancellationRequested) return;
                if (text == null) { _body.Children.Add(Portrait(it)); return; }
                _body.Children.Add(new TextBox
                {
                    Text = text, IsReadOnly = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, TextWrapping = TextWrapping.NoWrap,
                    BorderThickness = new Thickness(0), Background = Brushes.Transparent, AcceptsReturn = true,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                });
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!ct.IsCancellationRequested) { _body.Children.Clear(); _body.Children.Add(Message(ex.Message)); } }
    }

    private static int PixelWidthOf(string path) => MediaInfo.ReadImageSize(path) is { } s && int.TryParse(s.Split(' ')[0], out int w) ? w : 0;

    private static BitmapImage? LoadBitmap(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(PathUtil.ToLong(path));
            // a small picture keeps its size: blown up to 2400 it was blurred, and took 50 times the memory
            if (PixelWidthOf(path) > 2400) bmp.DecodePixelWidth = 2400;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.EndInit(); bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>Text up to 256 KB; null for binary files (a NUL byte in the first 4 KB).</summary>
    public static string? ReadText(string path)
    {
        try
        {
            using var fs = new FileStream(PathUtil.ToLong(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buf = new byte[MaxText];
            int n = fs.Read(buf, 0, buf.Length);
            if (Array.IndexOf(buf, (byte)0, 0, Math.Min(n, 4096)) >= 0) return null;
            string s = new System.Text.UTF8Encoding(false).GetString(buf, 0, n);
            return fs.Length > n ? s + "\n…" : s;
        }
        catch { return null; }
    }

    /// <summary>First page of a PDF through the Windows PDF renderer (built into Windows 10/11, no extra component).</summary>
    private static async Task<BitmapImage?> RenderPdfFirstPage(string path)
    {
        try
        {
            var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            var doc = await global::Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
            if (doc.PageCount == 0) return null;
            using var page = doc.GetPage(0);
            using var ms = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(ms, new global::Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = 1400 });
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(ms.GetInputStreamAt(0));
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit(); bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }
}
