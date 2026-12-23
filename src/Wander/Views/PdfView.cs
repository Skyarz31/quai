using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wander.Core;
using Pdf = global::Windows.Data.Pdf;

namespace Wander.Views;

/// <summary>
/// All the pages of a PDF, one under the other, drawn by the PDF reader built into Windows. Only the pages on screen are drawn, and those
/// scrolled far away are let go: a book of a thousand pages opens like a letter. The file is not kept open.
/// </summary>
internal sealed class PdfView : Grid
{
    private const int KeepOpen = 64 * 1024 * 1024;

    private readonly Pdf.PdfDocument _doc;
    private readonly Stream _stream;
    private readonly List<(Border Frame, Image Image)> _pages = new();
    private readonly StackPanel _stack = new() { Margin = new Thickness(0, 0, 14, 0) };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private readonly TextBlock _where = new() { FontSize = 12, Foreground = Brushes.White };
    private bool _drawing, _closed;

    public int PageCount => (int)_doc.PageCount;

    /// <summary>Opens a PDF; null with a reason when Windows cannot show it.</summary>
    public static async Task<(PdfView? View, string? Why)> Open(string path)
    {
        Stream? s = null;
        try
        {
            var opened = await Task.Run(async () =>
            {
                Stream file = new FileStream(PathUtil.ToLong(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (file.Length <= KeepOpen)
                {
                    // in memory, so that the file can be moved or deleted while it is on screen
                    var copy = new MemoryStream((int)file.Length);
                    using (file) await file.CopyToAsync(copy);
                    copy.Position = 0;
                    file = copy;
                }
                s = file;
                return await Pdf.PdfDocument.LoadFromStreamAsync(WindowsRuntimeStreamExtensions.AsRandomAccessStream(file));
            });
            if (opened.PageCount == 0) { s!.Dispose(); return (null, null); }
            return (new PdfView(opened, s!), null);
        }
        catch (Exception ex)
        {
            s?.Dispose();
            return (null, ex.HResult == unchecked((int)0x8007052B) ? Tr("This PDF is protected by a password.") : null);
        }
    }

    private PdfView(Pdf.PdfDocument doc, Stream stream)
    {
        _doc = doc; _stream = stream;
        double shape;
        using (var first = doc.GetPage(0)) shape = first.Size.Height / Math.Max(1, first.Size.Width);
        for (int i = 0; i < Math.Min(PageCount, 5000); i++)
        {
            var image = new Image { Stretch = Stretch.Fill };
            var frame = new Border { Background = Brushes.White, Margin = new Thickness(0, 0, 0, 10), Child = image, Tag = shape };
            frame.SetResourceReference(Border.BorderBrushProperty, "TLineBrush");
            frame.BorderThickness = new Thickness(1);
            _pages.Add((frame, image));
            _stack.Children.Add(frame);
        }
        _scroll.Content = _stack;
        Children.Add(_scroll);
        if (PageCount > 1)
        {
            var tag = new Border { Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(0, 0, 22, 8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Child = _where };
            Children.Add(tag);
        }
        _scroll.ScrollChanged += (_, _) => _ = Draw();
        _stack.SizeChanged += (_, e) => { if (e.WidthChanged) SetHeights(); };
        Unloaded += (_, _) => Close();
    }

    private void SetHeights()
    {
        foreach (var (frame, _) in _pages) frame.Height = Math.Max(20, _stack.ActualWidth * (double)frame.Tag);
    }

    public void ScrollPage(int d) { if (d > 0) _scroll.PageDown(); else _scroll.PageUp(); }

    private void Close()
    {
        if (_closed) return;
        _closed = true;
        foreach (var (_, image) in _pages) image.Source = null;
        if (!_drawing) _stream.Dispose();
    }

    /// <summary>Draws the pages that are on screen, one after the other, then the next one.</summary>
    private async Task Draw()
    {
        if (_drawing || _closed || _stack.ActualWidth < 10) return;
        _drawing = true;
        try
        {
            while (!_closed)
            {
                double top = _scroll.VerticalOffset, bottom = top + _scroll.ViewportHeight, y = 0;
                int wanted = -1, seen = -1;
                double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                uint width = (uint)Math.Clamp(Math.Ceiling(_stack.ActualWidth * dpi), 100, 2400);
                for (int i = 0; i < _pages.Count; i++)
                {
                    var (frame, image) = _pages[i];
                    double h = frame.Height + 10;
                    bool on = y + h > top && y < bottom;
                    if (seen < 0 && y + h > top + _scroll.ViewportHeight / 3) seen = i;
                    if (image.Source is BitmapSource b)
                    {
                        if (y > bottom + 6 * _scroll.ViewportHeight || y + h < top - 6 * _scroll.ViewportHeight) image.Source = null;
                        else if (on && wanted < 0 && b.PixelWidth < width * 0.8) wanted = i;      // the window was made larger
                    }
                    else if (wanted < 0 && y + h > top && y < bottom + _scroll.ViewportHeight) wanted = i;
                    y += h;
                }
                _where.Text = Tr("Page {0} of {1}", Math.Max(1, seen + 1), PageCount);
                if (wanted < 0) break;
                var drawn = await DrawPage(wanted, width);
                if (_closed) break;
                var (f, img) = _pages[wanted];
                img.Source = drawn.Image;
                if (Math.Abs((double)f.Tag - drawn.Shape) > 0.001) { f.Tag = drawn.Shape; f.Height = Math.Max(20, _stack.ActualWidth * drawn.Shape); _stack.UpdateLayout(); }
            }
        }
        catch { if (!_closed) Children.Add(new TextBlock { Text = Tr("Preview unavailable."), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }); _closed = true; }
        finally { _drawing = false; if (_closed) _stream.Dispose(); }
    }

    private Task<(BitmapSource Image, double Shape)> DrawPage(int index, uint width) => Task.Run(async () =>
    {
        using var page = _doc.GetPage((uint)index);
        using var ms = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(ms, new Pdf.PdfPageRenderOptions { DestinationWidth = width });
        // through memory: from a stream that cannot go back, WPF loads the picture "later" and refuses to hand it to the window
        var png = new MemoryStream();
        using (var from = WindowsRuntimeStreamExtensions.AsStreamForRead(ms.GetInputStreamAt(0))) from.CopyTo(png);
        png.Position = 0;
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.StreamSource = png;
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.EndInit(); bmp.Freeze();
        return ((BitmapSource)bmp, page.Size.Height / Math.Max(1, page.Size.Width));
    });
}
