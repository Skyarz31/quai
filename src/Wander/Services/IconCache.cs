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
using Wander.Core;
using Wander.Native;

namespace Wander.Services;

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
    // A new row asks up to four times for the same picture: it is loaded once, however many times it sits in the stack.
    private static readonly HashSet<(FileItem, string, int, bool)> Waiting = new(), Loading = new();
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
        return TypeNameFor(f.IsDir ? "\\dir" : f.Ext, f.IsDir, f.Ext);
    }

    private static string TypeNameFor(string key, bool isDir, string ext)
    {
        if (TypeNames.TryGetValue(key, out var t)) return t;
        var info = new NativeMethods.SHFILEINFO();
        uint attrs = isDir ? NativeMethods.FILE_ATTRIBUTE_DIRECTORY : NativeMethods.FILE_ATTRIBUTE_NORMAL;
        string probe = isDir ? "folder" : "file" + ext;
        NativeMethods.SHGetFileInfo(probe, attrs, ref info, (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(),
            NativeMethods.SHGFI_TYPENAME | NativeMethods.SHGFI_USEFILEATTRIBUTES);
        t = info.szTypeName;
        // No registered description (or a bare identifier such as "txtfile"): "GITIGNORE file", like Explorer.
        if (string.IsNullOrEmpty(t) || (t.Length > 0 && t.All(c => char.IsLower(c) || char.IsDigit(c) || c is '.' or '_' or '-')))
            t = ext.Length > 1 ? Tr("{0} file", ext.Substring(1).ToUpperInvariant()) : Tr("File");
        TypeNames[key] = t;
        return t;
    }

    // ---- non-blocking variants for the list rows ----
    // Asking the shell for the icon and the type name of a new extension costs a few ms each. Done on the UI thread while the rows of a
    // folder are laid out, a folder with many kinds of files felt slow (a folder with one kind did not). The rows use these instead: a
    // placeholder (or an empty type) now, the real thing a moment later, loaded on a pool thread and announced by ExtWarmed.
    private static readonly ConcurrentDictionary<string, byte> Warming = new();
    private static ImageSource? _plain;

    /// <summary>Starts loading the folder icon and the common types while the window is being built, so the first folder shows them at once.</summary>
    public static void WarmStartup() { foreach (var k in new[] { "\\dir", ".txt", ".lnk", ".exe", ".png", ".pdf", ".zip" }) WarmAsync(k); }

    /// <summary>Raised on the UI thread when the icon and type name of an extension (or "\dir") became available.</summary>
    public static event Action<string>? ExtWarmed;

    private static string KeyOf(FileItem f) => f.IsDir ? "\\dir" : f.Ext;

    private static void WarmAsync(string key)
    {
        if (!Warming.TryAdd(key, 0)) return;
        System.Threading.ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                // Windows can refuse while it is busy: a few more tries, then the next row that needs this icon asks again
                for (int i = 0; ; i++)
                {
                    if ((key == "\\dir" ? FolderIcon() : GenericFor(key)) != null) break;
                    if (i == 5) { Warming.TryRemove(key, out byte _); break; }
                    Thread.Sleep(40 << i);
                }
                TypeNameFor(key, key == "\\dir", key == "\\dir" ? "" : key);
            }
            catch { }
            Application.Current?.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => ExtWarmed?.Invoke(key));
        });
    }

    /// <summary>Like <see cref="GetFast"/> but never waits for the shell: an extension not seen yet gets a plain file icon and is loaded in the background.</summary>
    public static ImageSource? GetFastAsync(FileItem f)
    {
        if (f.IsDrive) return GetFast(f);
        if (f.IsDir) { if (_folder != null) return _folder; WarmAsync("\\dir"); return _plain ??= GenericFor("."); }
        string key = f.Ext.Length == 0 ? "." : f.Ext;
        if (ByExt.TryGetValue(key, out var icon)) return icon;
        WarmAsync(f.Ext);
        return _plain ??= GenericFor(".");
    }

    /// <summary>Like <see cref="TypeName"/> but never waits for the shell: empty until the background load is done.</summary>
    public static string TypeNameFast(FileItem f)
    {
        if (f.TypeOverride != null) return f.TypeOverride;
        string key = KeyOf(f);
        if (TypeNames.TryGetValue(key, out var t)) return t;
        WarmAsync(key);
        return "";
    }

    // ---- large icons (Icons view, Quick Look, preview) ----
    // The icons above are 32 pixels wide: enlarged to a tile they were blurred. These come from the same place as those of the Explorer, in 256.
    private const int LargeSize = 256;
    private static readonly ConcurrentDictionary<string, ImageSource?> LargeByKey = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> LargeAsked = new(StringComparer.OrdinalIgnoreCase);

    private static bool SharesIcon(FileItem f) => !f.IsDrive && !HasOwnIcon(f) && !Reach.IsRemote(f.FullPath);

    /// <summary>A program, a shortcut… or a folder given its own icon (Windows marks those read-only or system).</summary>
    private static bool HasOwnIcon(FileItem f) => !f.IsDrive && (f.IsDir
        ? (f.Attributes & (FileAttributes.ReadOnly | FileAttributes.System)) != 0 && !Reach.IsRemote(f.FullPath) && Wander.Core.CloudSync.RootOf(f.Dir) == null
        : PerFile.Contains(f.Ext));

    /// <summary>The large icon of this kind of file if it is ready; otherwise null, and it is loaded in the background and announced by ExtWarmed.</summary>
    public static ImageSource? LargeAsync(FileItem f)
    {
        if (!SharesIcon(f)) return null;
        string key = KeyOf(f), path = f.FullPath;
        if (LargeByKey.TryGetValue(key, out var ready)) return ready;
        if (!LargeAsked.TryAdd(key, 0)) return null;
        var t = new Thread(() =>
        {
            ImageSource? icon = null;
            try { icon = LoadThumbnail(path, LargeSize, icon: true); } catch { /* the small one stays */ }
            if (icon == null) { LargeAsked.TryRemove(key, out byte _); return; }      // the file may just have gone: the next one tries again
            LargeByKey[key] = icon;
            Application.Current?.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => ExtWarmed?.Invoke(key));
        }) { IsBackground = true, Name = "Wander.LargeIcon", Priority = ThreadPriority.BelowNormal };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return null;
    }

    /// <summary>The large icon of one file, now (about 5 ms): for a single picture on screen.</summary>
    public static ImageSource? Large(FileItem f)
    {
        if (LargeByKey.TryGetValue(KeyOf(f), out var ready) && SharesIcon(f)) return ready;
        try { if (!Reach.IsRemote(f.FullPath) && LoadThumbnail(f.FullPath, LargeSize, icon: true) is { } icon) return icon; } catch { }
        return f.Icon ?? GetFast(f);
    }

    /// <summary>Requests the file-specific icon and/or the thumbnail (in the background).</summary>
    public static void Request(FileItem f, int size, bool wantThumb)
    {
        bool perFile = HasOwnIcon(f);
        bool thumb = wantThumb && (f.IsDrive ? !Reach.IsRemote(f.FullPath) : HasThumbnail(f) || perFile);
        if (!perFile && !thumb) return;
        lock (Gate)
        {
            var key = (f, f.FullPath, size, thumb);   // the path: a renamed item is a new request
            if (Loading.Contains(key)) return;
            Waiting.Add(key);
            Queue.Push((f, size, thumb));   // pushed again even when already waiting: what was just asked for goes first
            if (_workers < 4)
            {
                _workers++;
                var t = new Thread(Work) { IsBackground = true, Name = "Wander.Icons", Priority = ThreadPriority.BelowNormal };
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
            (FileItem, string, int, bool) key;
            lock (Gate)
            {
                if (Queue.Count == 0) { _workers--; return; }
                job = Queue.Pop();
                key = (job.Item, job.Item.FullPath, job.Size, job.Thumb);
                if (!Waiting.Remove(key)) continue;   // an older copy of a request already served
                if (job.Thumb && job.Item.Visual == null) continue;   // scrolled away meanwhile: asked again if it comes back
                Loading.Add(key);
            }
            try
            {
                var f = job.Item;
                ImageSource? img = job.Thumb ? LoadThumbnail(f.FullPath, job.Size, f.IsDrive || !HasThumbnail(f)) : null;
                if (job.Thumb)
                {
                    if (img != null) Application.Current?.Dispatcher.BeginInvoke(() => f.Thumb = img);
                }
                else
                {
                    // Folders of OneDrive: the shell's own icon carries a sync overlay that is wrong outside Explorer (a red "problem" mark
                    // even when everything is up to date). Wander draws the real status itself, so those folders get the plain folder icon.
                    var icon = f.IsDir && !f.IsDrive && Wander.Core.CloudSync.RootOf(f.Dir) != null ? FolderIcon() : Load(f.FullPath, NativeMethods.SHGFI_ICON, 0, false);
                    if (icon != null) Application.Current?.Dispatcher.BeginInvoke(() => f.Icon = icon);
                }
            }
            catch { /* a missing icon is never an error */ }
            finally { lock (Gate) Loading.Remove(key); }
        }
    }

    private static readonly ConcurrentDictionary<string, System.Threading.Tasks.TaskCompletionSource<ImageSource?>> Ahead = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Loads the icons of these paths on a side thread, for <see cref="ForPath"/> to pick up: the shell takes about 10 ms per
    /// folder, and the sidebar asks for them in the middle of the first layout of the window.</summary>
    public static void PrefetchPaths(IEnumerable<string> paths)
    {
        var jobs = new List<(string Path, System.Threading.Tasks.TaskCompletionSource<ImageSource?> Done)>();
        foreach (var path in paths)
        {
            if (Reach.IsRemote(path)) continue;
            var done = new System.Threading.Tasks.TaskCompletionSource<ImageSource?>();
            if (Ahead.TryAdd(path, done)) jobs.Add((path, done));
        }
        var t = new Thread(() =>
        {
            foreach (var (path, done) in jobs)
            {
                try { done.SetResult(LoadPath(path)); }
                catch { done.SetResult(null); }
            }
        }) { IsBackground = true, Name = "Wander.SidebarIcons" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    /// <summary>Loads the icons of these paths on a side thread and hands each one over on the window's thread.</summary>
    public static void LoadLater(IReadOnlyList<string> paths, Action<string, ImageSource> done)
    {
        if (paths.Count == 0) return;
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var t = new Thread(() =>
        {
            foreach (var path in paths)
            {
                try { if (LoadPath(path) is { } icon) ui.BeginInvoke(() => done(path, icon)); }
                catch { /* the ordinary drive icon stays */ }
            }
        }) { IsBackground = true, Name = "Wander.DriveIcons" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    private static ImageSource? LoadPath(string path) => Load(path, NativeMethods.SHGFI_ICON, 0, false);

    /// <summary>Icon of a specific path (sidebar, tabs). A folder of the network gets the ordinary one: its computer may be off, and asking takes 40 s.</summary>
    public static ImageSource? ForPath(string path) =>
        Reach.IsRemote(path) ? FolderIcon() : Ahead.TryRemove(path, out var ahead) && ahead.Task.Result is { } ready ? ready : LoadPath(path);

    /// <summary>Windows prepares its list of icons at the first request of a program, and refuses the others that come at the same moment.
    /// The common types are asked for together at the start: without this, .txt, .png, .pdf and .zip kept a blank page.</summary>
    private static readonly Lazy<bool> Prepared = new(() => { try { return NativeMethods.FileIconInit(true); } catch { return false; } });

    private static ImageSource? Load(string path, uint flags, uint attrs, bool _)
    {
        _ = Prepared.Value;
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

    /// <summary>The picture of a file (its thumbnail, or else its icon), for a window that shows only a few. Handed over on the window's thread.</summary>
    public static void Picture(string path, int size, Action<ImageSource> done)
    {
        path = Wander.Core.PathUtil.Plain(path);
        if (Reach.IsRemote(path) || Wander.Core.PathUtil.IsOdd(path)) { if (Load(Path.GetFileName(path), NativeMethods.SHGFI_ICON | 0x10 /* by its type only */, 0x80, false) is { } plain) done(plain); return; }
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var t = new Thread(() =>
        {
            try { if ((LoadThumbnail(path, size) ?? LoadPath(path)) is { } img) ui.BeginInvoke(() => done(img)); } catch { /* no picture */ }
        }) { IsBackground = true, Name = "Wander.Picture" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    /// <summary>The large picture Windows makes of a file (first image of a video, cover of an album…), or null.</summary>
    public static System.Threading.Tasks.Task<ImageSource?> ThumbnailAsync(string path, int size)
    {
        var done = new System.Threading.Tasks.TaskCompletionSource<ImageSource?>();
        var t = new Thread(() => { try { done.SetResult(LoadThumbnail(path, size)); } catch { done.SetResult(null); } }) { IsBackground = true, Name = "Wander.Thumbnail" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return done.Task;
    }

    private static ImageSource? LoadThumbnail(string path, int size, bool icon = false)
    {
        var iid = typeof(NativeMethods.IShellItemImageFactory).GUID;
        if (NativeMethods.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory) != 0) return null;
        try
        {
            int hr = factory.GetImage(new NativeMethods.SIZE { cx = size, cy = size },
                NativeMethods.SIIGBF_BIGGERSIZEOK | (icon ? NativeMethods.SIIGBF_ICONONLY : NativeMethods.SIIGBF_THUMBNAILONLY), out var hbm);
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
