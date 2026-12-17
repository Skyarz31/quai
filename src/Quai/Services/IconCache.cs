using System.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Quai.Core;
using Quai.Native;

namespace Quai.Services;

/// <summary>
/// Icons and thumbnails loaded lazily. "By extension" icons come from the in-memory cache (instant);
/// only icons specific to a file (.exe, .lnk, .ico…) and thumbnails go through a background queue.
/// Thumbnails rely on the Windows thumbnail cache (on disk) through IShellItemImageFactory.
/// </summary>
public static class IconCache
{
    private static readonly ConcurrentDictionary<string, ImageSource> ByExt = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, string> TypeNames = new(StringComparer.OrdinalIgnoreCase);
    private static ImageSource? _folder;
    private static ImageSource? _drive;

    private static readonly HashSet<string> PerFile = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".lnk", ".ico", ".url", ".scr", ".msi", ".cpl", ".appref-ms", ".dll", ".ocx" };

    private static readonly HashSet<string> ThumbExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".avif", ".ico",
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".pdf", ".svg",
    };

    public static bool HasThumbnail(FileItem f) => !f.IsDir && ThumbExts.Contains(f.Ext);

    // LIFO queue: what just appeared on screen goes first.
    private static readonly Stack<(FileItem Item, int Size, bool Thumb)> Queue = new();
    private static readonly object Gate = new();
    private static int _workers;

    /// <summary>Icon available right away (folder, known extension), otherwise a generic icon.</summary>
    public static ImageSource? GetFast(FileItem f)
    {
        if (f.IsDrive) return _drive ??= Load("C:\\", NativeMethods.SHGFI_ICON, 0, false) ?? FolderIcon();
        if (f.IsDir) return FolderIcon();
        string ext = f.Ext;
        if (PerFile.Contains(ext)) return GenericFor(ext);
        return GenericFor(ext);
    }

    private static ImageSource? FolderIcon() =>
        _folder ??= Load("folder", NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_USEFILEATTRIBUTES, NativeMethods.FILE_ATTRIBUTE_DIRECTORY, true);

    private static ImageSource? GenericFor(string ext)
    {
        string key = ext.Length == 0 ? "." : ext;
        if (ByExt.TryGetValue(key, out var icon)) return icon;
        var loaded = Load("file" + ext, NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_USEFILEATTRIBUTES, NativeMethods.FILE_ATTRIBUTE_NORMAL, true);
        if (loaded != null) ByExt[key] = loaded;
        return loaded;
    }

    /// <summary>Type name displayed by Windows ("Text Document", "File folder"…), cached by extension.</summary>
    public static string TypeName(FileItem f)
    {
        if (f.TypeOverride != null) return f.TypeOverride;
        string key = f.IsDir ? "\\dir" : f.Ext;
        if (TypeNames.TryGetValue(key, out var t)) return t;
        var info = new NativeMethods.SHFILEINFO();
        uint attrs = f.IsDir ? NativeMethods.FILE_ATTRIBUTE_DIRECTORY : NativeMethods.FILE_ATTRIBUTE_NORMAL;
        string probe = f.IsDir ? "folder" : "file" + f.Ext;
        NativeMethods.SHGetFileInfo(probe, attrs, ref info, (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(),
            NativeMethods.SHGFI_TYPENAME | NativeMethods.SHGFI_USEFILEATTRIBUTES);
        t = info.szTypeName;
        // No registered description (or a bare identifier such as "txtfile"): "GITIGNORE file", like Explorer.
        if (string.IsNullOrEmpty(t) || (t.Length > 0 && t.All(c => char.IsLower(c) || char.IsDigit(c) || c is '.' or '_' or '-')))
            t = f.Ext.Length > 1 ? Tr("{0} file", f.Ext.Substring(1).ToUpperInvariant()) : Tr("File");
        TypeNames[key] = t;
        return t;
    }

    /// <summary>Requests the file-specific icon and/or the thumbnail (in the background).</summary>
    public static void Request(FileItem f, int size, bool wantThumb)
    {
        bool perFile = !f.IsDir && !f.IsDrive && PerFile.Contains(f.Ext);
        bool thumb = wantThumb && HasThumbnail(f);
        if (!perFile && !thumb) return;
        lock (Gate)
        {
            Queue.Push((f, size, thumb));
            if (_workers < 2)
            {
                _workers++;
                var t = new Thread(Work) { IsBackground = true, Name = "Quai.Icons", Priority = ThreadPriority.BelowNormal };
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
            }
        }
    }

    private static void Work()
    {
        while (true)
        {
            (FileItem Item, int Size, bool Thumb) job;
            lock (Gate)
            {
                if (Queue.Count == 0) { _workers--; return; }
                job = Queue.Pop();
            }
            try
            {
                var f = job.Item;
                ImageSource? img = job.Thumb ? LoadThumbnail(f.FullPath, job.Size) : null;
                if (job.Thumb)
                {
                    if (img != null) Application.Current?.Dispatcher.BeginInvoke(() => f.Thumb = img);
                }
                else
                {
                    // Folders of OneDrive: the shell's own icon carries a sync overlay that is wrong outside Explorer (a red "problem" mark
                    // even when everything is up to date). Quai draws the real status itself, so those folders get the plain folder icon.
                    var icon = f.IsDir && !f.IsDrive && Quai.Core.CloudSync.RootOf(f.Dir) != null ? FolderIcon() : Load(f.FullPath, NativeMethods.SHGFI_ICON, 0, false);
                    if (icon != null) Application.Current?.Dispatcher.BeginInvoke(() => f.Icon = icon);
                }
            }
            catch { /* a missing icon is never an error */ }
        }
    }

    /// <summary>Icon of a specific path (sidebar, tabs).</summary>
    public static ImageSource? ForPath(string path) => Load(path, NativeMethods.SHGFI_ICON, 0, false);

    private static ImageSource? Load(string path, uint flags, uint attrs, bool _)
    {
        var info = new NativeMethods.SHFILEINFO();
        IntPtr r = NativeMethods.SHGetFileInfo(path, attrs, ref info, (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(), flags);
        if (r == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        finally { NativeMethods.DestroyIcon(info.hIcon); }
    }

    private static ImageSource? LoadThumbnail(string path, int size)
    {
        var iid = typeof(NativeMethods.IShellItemImageFactory).GUID;
        if (NativeMethods.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory) != 0) return null;
        try
        {
            int hr = factory.GetImage(new NativeMethods.SIZE { cx = size, cy = size },
                NativeMethods.SIIGBF_BIGGERSIZEOK | NativeMethods.SIIGBF_THUMBNAILONLY, out var hbm);
            if (hr != 0 || hbm == IntPtr.Zero) return null;
            try { return FromHBitmap(hbm); }
            finally { NativeMethods.DeleteObject(hbm); }
        }
        finally { Marshal.ReleaseComObject(factory); }
    }

    /// <summary>Converts a 32-bit HBITMAP (premultiplied alpha) to a WPF image with transparency.</summary>
    internal static BitmapSource? FromHBitmap(IntPtr hbm)
    {
        if (NativeMethods.GetObject(hbm, Marshal.SizeOf<NativeMethods.BITMAP>(), out var bm) == 0) return null;
        BitmapSource src;
        if (bm.bmBitsPixel == 32 && bm.bmBits != IntPtr.Zero)
        {
            int stride = bm.bmWidthBytes;
            src = BitmapSource.Create(bm.bmWidth, Math.Abs(bm.bmHeight), 96, 96, PixelFormats.Pbgra32, null, bm.bmBits, stride * Math.Abs(bm.bmHeight), stride);
        }
        else
            src = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        src.Freeze();
        return src;
    }
}
