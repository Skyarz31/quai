using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// Quick Look: press Space on a file to see it large (images, text, PDF, audio and video), Space or Esc to close,
/// Left/Right to move to the previous/next file of the folder. Nothing is written or locked.
/// </summary>
public sealed class QuickLook
{
    private static QuickLook? _open;
    private static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".tif", ".tiff", ".webp", ".jfif" };
    private const int MaxText = 256 * 1024;

    private readonly Window _w;
    private readonly Grid _body = new();
    private readonly TextBlock _info = new() { FontSize = 12.5, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Func<int, FileItem?> _neighbor;
    private CancellationTokenSource? _cts;
    private MediaView? _media;
    private PdfView? _pdf;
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
            case Key.Space when _media == null || _media.Failed || Keyboard.Modifiers != ModifierKeys.None:
            case Key.Escape:
                _w.Close(); e.Handled = true; break;
            case Key.Space: _media.Toggle(); e.Handled = true; break;
            case Key.PageDown when _pdf != null: _pdf.ScrollPage(1); e.Handled = true; break;
            case Key.PageUp when _pdf != null: _pdf.ScrollPage(-1); e.Handled = true; break;
            case Key.Right or Key.Down: Step(1); e.Handled = true; break;
            case Key.Left or Key.Up: Step(-1); e.Handled = true; break;
        }
    }

    private void Step(int d)
    {
        var next = _neighbor(d);
        if (next != null) _ = Load(next);
    }

    private void StopMedia() { _media?.Stop(); _media = null; _pdf = null; }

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
            if (ZipFolder.Is(it.Dir))
            {
                string? copy = it.Size > PreviewPane.ZipPreviewMax ? null : await ZipFolder.LocalAsync(it.FullPath);
                if (ct.IsCancellationRequested) return;
                if (copy == null) { _body.Children.Add(Message(it.Size > PreviewPane.ZipPreviewMax ? Tr("Preview unavailable.") : Tr("This file is damaged or protected by a password."))); return; }
                it = new FileItem(Path.GetDirectoryName(copy)!, Path.GetFileName(copy), false) { Size = it.Size, Modified = it.Modified };
            }
            if (Images.Contains(ext))
            {
                var img = await Task.Run(() => PreviewFiles.LoadImage(it.FullPath, 2400), ct);
                if (ct.IsCancellationRequested) return;
                if (img is not { } picture) { _body.Children.Add(Message(Tr("Preview unavailable."))); return; }
                _body.Children.Add(new Image { Source = picture.Image, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly });
                _info.Text += $" · {picture.Width} × {picture.Height}";
            }
            else if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                var (pdf, why) = await PdfView.Open(it.FullPath);
                if (ct.IsCancellationRequested) return;
                if (pdf == null) { _body.Children.Add(Message(why ?? Tr("Preview unavailable."))); return; }
                _pdf = pdf;
                _body.Children.Add(pdf);
                if (pdf.PageCount > 1) _info.Text += " · " + Tr("{0} pages, Page Up and Page Down to read", pdf.PageCount.ToString("N0"));
            }
            else if (MediaView.IsVideo(ext) || MediaView.IsAudio(ext))
            {
                _media = new MediaView(it);
                _body.Children.Add(_media);
                _media.Toggle();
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

    /// <summary>Text up to 256 KB; null for a binary file.</summary>
    public static string? ReadText(string path) => PreviewFiles.ReadText(path, MaxText);
}
