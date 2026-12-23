using System;
using System.IO;
using System.Text;
using System.Windows.Media.Imaging;
using Wander.Core;

namespace Wander.Services;

/// <summary>What the preview pane and Quick Look read from a file: the beginning of a text in the encoding it was written in, and a picture.</summary>
public static class PreviewFiles
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern uint GetACP();
    private static Encoding? _ansi;
    /// <summary>The encoding of the older Windows programs (Western Europe: 1252).</summary>
    public static Encoding Ansi
    {
        get
        {
            if (_ansi != null) return _ansi;
            try { _ansi = CodePagesEncodingProvider.Instance.GetEncoding(GetACP() is var cp && cp == 65001 ? 1252 : (int)cp); } catch { }
            return _ansi ??= Encoding.Latin1;
        }
    }

    /// <summary>The beginning of a text file, at most <paramref name="max"/> bytes; null for a binary or unreadable file.</summary>
    public static string? ReadText(string path, int max)
    {
        try
        {
            using var fs = new FileStream(PathUtil.ToLong(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buf = new byte[(int)Math.Min(max, Math.Max(fs.Length, 4096))];
            int n = fs.ReadAtLeast(buf, buf.Length, false);
            bool cut = fs.Length > n;
            string? s = Decode(buf, n);
            return s != null && cut ? s + "\n…" : s;
        }
        catch { return null; }
    }

    /// <summary>Text of these bytes: UTF-8 or UTF-16 with or without a mark, else the Windows encoding. Null when it is not text.</summary>
    public static string? Decode(byte[] buf, int n)
    {
        if (n >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF) return Encoding.UTF8.GetString(buf, 3, n - 3);
        if (n >= 4 && buf[0] == 0xFF && buf[1] == 0xFE && buf[2] == 0 && buf[3] == 0) return Encoding.UTF32.GetString(buf, 4, (n - 4) & ~3);
        if (n >= 2 && buf[0] == 0xFF && buf[1] == 0xFE) return Encoding.Unicode.GetString(buf, 2, (n - 2) & ~1);
        if (n >= 2 && buf[0] == 0xFE && buf[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(buf, 2, (n - 2) & ~1);
        int head = Math.Min(n, 4096), even = 0, odd = 0;
        for (int i = 0; i < head; i++) if (buf[i] == 0) { if ((i & 1) == 0) even++; else odd++; }
        if (even + odd > 0)
        {
            // UTF-16 without a mark: nearly every second byte of a Western text is zero, always on the same side
            if (head >= 8 && even == 0 && odd > head * 0.35) return Encoding.Unicode.GetString(buf, 0, n & ~1);
            if (head >= 8 && odd == 0 && even > head * 0.35) return Encoding.BigEndianUnicode.GetString(buf, 0, n & ~1);
            return null;
        }
        // the end may be in the middle of a character: it is not a reason to say the text is not UTF-8
        int end = n;
        for (int back = 1; back <= Math.Min(3, n); back++)
        {
            byte b = buf[n - back];
            if ((b & 0xC0) == 0x80) continue;
            if (b >= 0xC0 && back < (b >= 0xF0 ? 4 : b >= 0xE0 ? 3 : 2)) end = n - back;
            break;
        }
        try { return new UTF8Encoding(false, true).GetString(buf, 0, end); }
        catch (DecoderFallbackException) { return Ansi.GetString(buf, 0, n); }
    }

    /// <summary>
    /// A picture the right way up (phones store it lying down and say how to turn it), never wider than <paramref name="maxWidth"/> in memory
    /// and never enlarged, with the size of the picture itself.
    /// </summary>
    public static (BitmapSource Image, int Width, int Height)? LoadImage(string path, int maxWidth)
    {
        try
        {
            using var fs = new FileStream(PathUtil.ToLong(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            int w = frame.PixelWidth, h = frame.PixelHeight, turn = Orientation(frame);
            fs.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = fs;                       // not the address: WPF would show the old picture of a file that has changed
            if (w > maxWidth) bmp.DecodePixelWidth = maxWidth;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.Rotation = turn switch { 3 => Rotation.Rotate180, 6 => Rotation.Rotate90, 8 => Rotation.Rotate270, _ => Rotation.Rotate0 };
            bmp.EndInit();
            bmp.Freeze();
            return turn is 6 or 8 ? (bmp, h, w) : (bmp, w, h);
        }
        catch { return null; }
    }

    private static int Orientation(BitmapFrame frame)
    {
        try { return frame.Metadata is BitmapMetadata m && m.GetQuery("System.Photo.Orientation") is { } v ? Convert.ToInt32(v) : 1; }
        catch { return 1; }
    }
}
