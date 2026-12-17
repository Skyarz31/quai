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
/// Icônes et miniatures chargées en différé. Les icônes « par extension » viennent du cache mémoire (instantané) ;
/// seules les icônes propres à un fichier (.exe, .lnk, .ico…) et les miniatures passent par une file en arrière-plan.
/// Les miniatures s'appuient sur le cache de miniatures de Windows (sur disque) via IShellItemImageFactory.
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

    // File d'attente LIFO : ce qui vient d'apparaître à l'écran passe en premier.
    private static readonly Stack<(FileItem Item, int Size, bool Thumb)> Queue = new();
    private static readonly object Gate = new();
    private static int _workers;

    /// <summary>Icône disponible tout de suite (dossier, extension connue), sinon une icône générique.</summary>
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

    /// <summary>Nom du type affiché par Windows (« Document texte », « Dossier de fichiers »…), mis en cache par extension.</summary>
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
        // Pas de description enregistrée (ou simple identifiant « txtfile ») : « Fichier GITIGNORE », comme l'Explorateur.
        if (string.IsNullOrEmpty(t) || (t.Length > 0 && t.All(c => char.IsLower(c) || char.IsDigit(c) || c is '.' or '_' or '-')))
            t = f.Ext.Length > 1 ? "Fichier " + f.Ext.Substring(1).ToUpperInvariant() : "Fichier";
        TypeNames[key] = t;
        return t;
    }

    /// <summary>Demande l'icône propre au fichier et/ou la miniature (en arrière-plan).</summary>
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
                    var icon = Load(f.FullPath, NativeMethods.SHGFI_ICON, 0, false);
                    if (icon != null) Application.Current?.Dispatcher.BeginInvoke(() => f.Icon = icon);
                }
            }
            catch { /* une icône manquante n'est jamais une erreur */ }
        }
    }

    /// <summary>Icône d'un chemin précis (barre latérale, onglets).</summary>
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

    /// <summary>Convertit un HBITMAP 32 bits (alpha prémultiplié) en image WPF avec transparence.</summary>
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
