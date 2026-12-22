using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Wander.Services;

/// <summary>An application that can open a file type, as Windows lists it for "Open with".</summary>
public sealed class OpenWithApp
{
    public required string Name { get; init; }
    public required string Id { get; init; }
    public bool Recommended { get; init; }
    public bool IsDefault { get; init; }
    public ImageSource? Icon { get; init; }
    internal OpenWithApps.IAssocHandler Handler { get; init; } = null!;
}

/// <summary>
/// The applications Windows offers for a file type (SHAssocEnumHandlers), so Wander can draw its own "Open with" menu,
/// and opening a file with one of them (IAssocHandler.Invoke, the call the Windows Explorer makes). Read only:
/// nothing here changes the default applications.
/// </summary>
public static class OpenWithApps
{
    /// <summary>Bench only: called instead of starting the application (the file's data object is still built).</summary>
    internal static Action<OpenWithApp, string>? LaunchHook;

    /// <summary>The applications for this file: the default one first, then the recommended ones, then the others. Must run on the UI thread.</summary>
    public static List<OpenWithApp> For(string path)
    {
        var list = new List<OpenWithApp>();
        string ext = Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext)) return list;
        string defExe = Query(ext, 2 /* ASSOCSTR_EXECUTABLE */), defName = Query(ext, 4 /* ASSOCSTR_FRIENDLYAPPNAME */);
        if (SHAssocEnumHandlers(ext, 0 /* ASSOC_FILTER_NONE */, out var e) != 0 || e == null) return list;
        try
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (e.Next(1, out var h, out uint got) == 0 && got == 1 && h != null)
            {
                try
                {
                    h.GetName(out var id); h.GetUIName(out var name);
                    if (string.IsNullOrWhiteSpace(name) || !seen.Add(name)) { Marshal.ReleaseComObject(h); continue; }
                    string? iconPath = null; int iconIndex = 0;
                    try { h.GetIconLocation(out iconPath, out iconIndex); } catch { }
                    bool isDefault = (defExe.Length > 0 && string.Equals(id, defExe, StringComparison.OrdinalIgnoreCase))
                                  || (defName.Length > 0 && string.Equals(name, defName, StringComparison.OrdinalIgnoreCase));
                    list.Add(new OpenWithApp
                    {
                        Name = name, Id = id ?? "", Recommended = h.IsRecommended() == 0, IsDefault = isDefault,
                        Icon = LoadIcon(iconPath, iconIndex, id), Handler = h,
                    });
                }
                catch { Marshal.ReleaseComObject(h); }
            }
        }
        finally { Marshal.ReleaseComObject(e); }
        // one default at most: the first match
        int first = list.FindIndex(a => a.IsDefault);
        for (int i = first + 1; first >= 0 && i < list.Count; i++) if (list[i].IsDefault) list[i] = Copy(list[i], false);
        return list.OrderByDescending(a => a.IsDefault).ThenByDescending(a => a.Recommended)
                   .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static OpenWithApp Copy(OpenWithApp a, bool isDefault) => new()
    { Name = a.Name, Id = a.Id, Recommended = a.Recommended, IsDefault = isDefault, Icon = a.Icon, Handler = a.Handler };

    /// <summary>Releases the applications of a menu that closed.</summary>
    public static void Release(IEnumerable<OpenWithApp> apps)
    {
        foreach (var a in apps) try { Marshal.ReleaseComObject(a.Handler); } catch { }
    }

    /// <summary>Opens the file with this application. Returns an error message, or null.</summary>
    public static string? Launch(OpenWithApp app, string path)
    {
        IntPtr pdo = IntPtr.Zero; object? item = null;
        try
        {
            var iid = typeof(IShellItem).GUID;
            int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item);
            if (hr != 0 || item is not IShellItem si) return Marshal.GetExceptionForHR(hr)?.Message ?? "?";
            Guid bhid = new("B8C0BD9F-ED24-455c-83E6-D5390C4FE8C4"), iidDo = new("0000010e-0000-0000-C000-000000000046");
            hr = si.BindToHandler(IntPtr.Zero, ref bhid, ref iidDo, out pdo);
            if (hr != 0 || pdo == IntPtr.Zero) return Marshal.GetExceptionForHR(hr)?.Message ?? "?";
            if (LaunchHook != null) { LaunchHook(app, path); return null; }
            hr = app.Handler.Invoke(pdo);
            return hr == 0 ? null : Marshal.GetExceptionForHR(hr)?.Message;
        }
        catch (Exception ex) { return ex.Message; }
        finally
        {
            if (pdo != IntPtr.Zero) Marshal.Release(pdo);
            if (item != null) Marshal.ReleaseComObject(item);
        }
    }

    private static string Query(string ext, int what)
    {
        uint n = 1024; var sb = new StringBuilder(1024);
        return AssocQueryStringW(0x40 /* ASSOCF_NOTRUNCATE */, what, ext, null, sb, ref n) == 0 ? sb.ToString() : "";
    }

    /// <summary>The application's icon: "file,index" for a program, an "@{package?ms-resource:…}" image for a Store app.</summary>
    private static ImageSource? LoadIcon(string? path, int index, string? id)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && path.StartsWith("@", StringComparison.Ordinal))
            {
                var sb = new StringBuilder(1024);
                if (SHLoadIndirectString(path, sb, sb.Capacity, IntPtr.Zero) == 0 && File.Exists(sb.ToString()))
                {
                    var bi = new BitmapImage();
                    bi.BeginInit(); bi.UriSource = new Uri(sb.ToString()); bi.DecodePixelWidth = 32; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit();
                    bi.Freeze();
                    return bi;
                }
                return null;
            }
            string file = !string.IsNullOrEmpty(path) ? Environment.ExpandEnvironmentVariables(path) : id ?? "";
            if (file.Length == 0) return null;
            if (SHDefExtractIconW(file, index, 0, out var large, out var small, (16 << 16) | 32) == 0)
            {
                try
                {
                    var h = large != IntPtr.Zero ? large : small;
                    if (h == IntPtr.Zero) return null;
                    var src = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
                finally
                {
                    if (large != IntPtr.Zero) Wander.Native.NativeMethods.DestroyIcon(large);
                    if (small != IntPtr.Zero) Wander.Native.NativeMethods.DestroyIcon(small);
                }
            }
            return File.Exists(file) ? IconCache.ForPath(file) : null;
        }
        catch { return null; }
    }

    // ---------- interop ----------
    [ComImport, Guid("973810ae-9599-4b88-9e4d-6ee98c9552da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEnumAssocHandlers
    {
        [PreserveSig] int Next(uint celt, [MarshalAs(UnmanagedType.Interface)] out IAssocHandler? rgelt, out uint fetched);
    }

    [ComImport, Guid("F04061AC-1659-4a3f-A954-775AA57FC083"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAssocHandler
    {
        void GetName([MarshalAs(UnmanagedType.LPWStr)] out string ppsz);
        void GetUIName([MarshalAs(UnmanagedType.LPWStr)] out string ppsz);
        void GetIconLocation([MarshalAs(UnmanagedType.LPWStr)] out string ppszPath, out int pIndex);
        [PreserveSig] int IsRecommended();
        [PreserveSig] int MakeDefault([MarshalAs(UnmanagedType.LPWStr)] string description);
        [PreserveSig] int Invoke(IntPtr pdo);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHAssocEnumHandlers(string pszExtra, int afFilter, out IEnumAssocHandlers? ppEnumHandler);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object? ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHDefExtractIconW(string pszIconFile, int iIndex, uint uFlags, out IntPtr phiconLarge, out IntPtr phiconSmall, int nIconSize);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string pszSource, StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryStringW(int flags, int str, string pszAssoc, string? pszExtra, StringBuilder pszOut, ref uint pcchOut);
}
