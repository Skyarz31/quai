using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
using Quai.Services;

namespace Quai.Native;

/// <summary>An entry of the native Windows context menu (converted to be shown in the Quai menu).</summary>
public sealed class NativeMenuItem
{
    public string Text { get; set; } = "";
    public string Shortcut { get; set; } = "";
    public uint Id { get; set; }
    public string Verb { get; set; } = "";
    public bool Separator { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Checked { get; set; }
    public ImageSource? Icon { get; set; }
    public List<NativeMenuItem> Children { get; } = new();
    /// <summary>A submenu ("Send to", "Open with"…): its entries are asked for only when it opens.</summary>
    public bool HasSubmenu => SubMenu != IntPtr.Zero;
    internal IntPtr SubMenu;
    internal int Position;
    internal bool Loaded;
}

/// <summary>The single-threaded apartment thread where shell extensions (7-Zip, Git…) live: the UI never touches them.</summary>
internal static class ShellThread
{
    private static Dispatcher? _dispatcher;
    private static readonly object Gate = new();

    public static Dispatcher Dispatcher
    {
        get
        {
            lock (Gate)
            {
                if (_dispatcher != null) return _dispatcher;
                using var ready = new ManualResetEventSlim(false);
                var t = new Thread(() =>
                {
                    _dispatcher = Dispatcher.CurrentDispatcher;
                    ready.Set();
                    Dispatcher.Run();
                }) { IsBackground = true, Name = "Quai.Shell" };
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
                ready.Wait();
                return _dispatcher!;
            }
        }
    }
}

/// <summary>
/// Native context menu through IContextMenu. Created and invoked on the shell thread; the Quai menu shows first,
/// the native entries arrive afterwards, never delaying the right-click.
/// </summary>
public sealed class ShellContextMenu : IDisposable
{
    private const uint IdFirst = 1, IdLast = 0x7FFF;
    private IContextMenu? _cm;
    private IContextMenu2? _cm2;
    private IContextMenu3? _cm3;
    private IntPtr _hmenu;
    private readonly List<IntPtr> _toFree = new();
    private IntPtr _hwnd;
    public List<NativeMenuItem> Items { get; } = new();

    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
        { "open", "cut", "copy", "paste", "pastelink", "delete", "rename", "properties", "link", "opencontaining", "pintohome", "pintohomefile", "copyaspath", "viewcustomwizard" };

    /// <summary>Builds the native menu of items (all in the same folder) or of a folder background.</summary>
    public static Task<ShellContextMenu?> CreateAsync(IReadOnlyList<string> paths, bool background, bool extended, IntPtr hwnd)
    {
        return ShellThread.Dispatcher.InvokeAsync(() =>
        {
            var m = new ShellContextMenu { _hwnd = hwnd };
            try { return m.Build(paths, background, extended) ? m : Dispose0(m); }
            catch { return Dispose0(m); }
        }).Task;
    }

    private static ShellContextMenu? Dispose0(ShellContextMenu m) { m.Dispose(); return null; }

    /// <summary>
    /// Loads the shell extensions (7-Zip, Git, OneDrive, Defender…) once, in the background, by building and dropping
    /// the menu of a program and of a folder: the first right-click then costs ~0.1 s instead of ~0.8 s.
    /// </summary>
    public static Task WarmUpAsync()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return Task.CompletedTask;
        return ShellThread.Dispatcher.InvokeAsync(() =>
        {
            foreach (var (path, background) in new[] { (exe, false), (Path.GetDirectoryName(exe) ?? exe, true) })
            {
                var m = new ShellContextMenu();
                try { m.Build(new[] { path }, background, false); }
                catch { }
                finally { m.Dispose(); }
            }
        }, DispatcherPriority.Background).Task;
    }

    /// <summary>Bench: how long the steps of the last menu took (parse, bind, query, convert), in ms.</summary>
    internal static string LastTimings = "";

    private bool Build(IReadOnlyList<string> paths, bool background, bool extended)
    {
        if (paths.Count == 0) return false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double Lap() { double ms = clock.Elapsed.TotalMilliseconds; clock.Restart(); return ms; }
        double parse, bind;
        var full = new List<IntPtr>();
        foreach (var p in paths)
        {
            string path = background ? p : p.Length == 2 && p[1] == ':' ? p + "\\" : p;
            if (SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _) != 0 || pidl == IntPtr.Zero) continue;
            full.Add(pidl); _toFree.Add(pidl);
        }
        if (full.Count == 0) return false;
        parse = Lap();

        object? cmObj = null;
        var iidFolder = typeof(IShellFolder).GUID;
        var iidCm = typeof(IContextMenu).GUID;
        if (background)
        {
            if (SHBindToObject(IntPtr.Zero, full[0], IntPtr.Zero, ref iidFolder, out var folderPtr) != 0) return false;
            var folder = (IShellFolder)Marshal.GetObjectForIUnknown(folderPtr);
            Marshal.Release(folderPtr);
            if (folder.CreateViewObject(_hwnd, ref iidCm, out var cmPtr) != 0 || cmPtr == IntPtr.Zero) return false;
            cmObj = Marshal.GetObjectForIUnknown(cmPtr);
            Marshal.Release(cmPtr);
        }
        else
        {
            if (SHBindToParent(full[0], ref iidFolder, out var parentPtr, out _) != 0) return false;
            var parent = (IShellFolder)Marshal.GetObjectForIUnknown(parentPtr);
            Marshal.Release(parentPtr);
            var children = full.Select(ILFindLastID).ToArray();
            if (parent.GetUIObjectOf(_hwnd, (uint)children.Length, children, ref iidCm, IntPtr.Zero, out var cmPtr) != 0 || cmPtr == IntPtr.Zero) return false;
            cmObj = Marshal.GetObjectForIUnknown(cmPtr);
            Marshal.Release(cmPtr);
        }
        bind = Lap();
        _cm = (IContextMenu)cmObj;
        _cm2 = cmObj as IContextMenu2;
        _cm3 = cmObj as IContextMenu3;

        _hmenu = CreatePopupMenu();
        uint flags = 0x0 /* CMF_NORMAL */ | (extended ? 0x100u : 0u) /* CMF_EXTENDEDVERBS */;
        int hr = _cm.QueryContextMenu(_hmenu, 0, IdFirst, IdLast, flags);
        if (hr < 0) return false;
        double query = Lap();
        Convert(_hmenu, Items);
        Clean(Items);
        LastTimings = $"parse={parse:F0} bind={bind:F0} query={query:F0} convert={Lap():F0}";
        return Items.Count > 0;
    }

    private void Convert(IntPtr hmenu, List<NativeMenuItem> into)
    {
        int count = GetMenuItemCount(hmenu);
        for (int i = 0; i < count; i++)
        {
            var info = new MENUITEMINFO { cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>(), fMask = MIIM_FTYPE | MIIM_ID | MIIM_STATE | MIIM_SUBMENU | MIIM_BITMAP | MIIM_STRING };
            info.dwTypeData = IntPtr.Zero;
            if (!GetMenuItemInfoW(hmenu, (uint)i, true, ref info)) continue;
            var item = new NativeMenuItem { Id = info.wID, Enabled = (info.fState & (MFS_DISABLED | MFS_GRAYED)) == 0, Checked = (info.fState & MFS_CHECKED) != 0 };
            if ((info.fType & MFT_SEPARATOR) != 0) { item.Separator = true; into.Add(item); continue; }
            string text = "";
            if (info.cch > 0)
            {
                IntPtr buf = Marshal.AllocHGlobal((int)(info.cch + 2) * 2);
                try
                {
                    var info2 = new MENUITEMINFO { cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>(), fMask = MIIM_STRING, dwTypeData = buf, cch = info.cch + 1 };
                    if (GetMenuItemInfoW(hmenu, (uint)i, true, ref info2)) text = Marshal.PtrToStringUni(buf) ?? "";
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            int tab = text.IndexOf('\t');
            if (tab >= 0) { item.Shortcut = text.Substring(tab + 1); text = text.Substring(0, tab); }
            item.Text = StripMnemonic(text);
            long hb = info.hbmpItem.ToInt64();
            if (hb > 11 || hb < -1)
            {
                try { item.Icon = IconCache.FromHBitmap(info.hbmpItem); } catch { }
            }
            if (info.hSubMenu != IntPtr.Zero)
            {
                // Filled only when it opens (LoadChildrenAsync): "Send to" and "Open with" are the slow part of the menu.
                if (item.Text.Length == 0) continue;
                item.SubMenu = info.hSubMenu;
                item.Position = i;
            }
            else
            {
                item.Verb = Verb(info.wID);
                if (item.Verb.Length > 0 && Skip.Contains(item.Verb)) continue;
            }
            if (item.Text.Length == 0 && item.Children.Count == 0) continue;
            into.Add(item);
        }
    }

    private string Verb(uint id)
    {
        try
        {
            IntPtr buf = Marshal.AllocHGlobal(512);
            try
            {
                Marshal.WriteInt16(buf, 0);
                int hr = _cm!.GetCommandString((UIntPtr)(id - IdFirst), 0x4 /* GCS_VERBW */, IntPtr.Zero, buf, 256);
                return hr == 0 ? Marshal.PtrToStringUni(buf) ?? "" : "";
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        catch { return ""; }
    }

    private static string StripMnemonic(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '&') { if (i + 1 < s.Length && s[i + 1] == '&') { sb.Append('&'); i++; } continue; }
            sb.Append(s[i]);
        }
        return sb.ToString().Trim();
    }

    /// <summary>Removes leading, trailing and duplicate separators.</summary>
    private static void Clean(List<NativeMenuItem> items)
    {
        for (int i = items.Count - 1; i >= 0; i--)
            if (items[i].Separator && (i == 0 || i == items.Count - 1 || items[i - 1].Separator)) items.RemoveAt(i);
        while (items.Count > 0 && items[0].Separator) items.RemoveAt(0);
        while (items.Count > 0 && items[^1].Separator) items.RemoveAt(items.Count - 1);
    }

    /// <summary>Runs a native entry (on the shell thread), then releases the menu.</summary>
    public Task InvokeAsync(uint id, System.Drawing.Point? pt = null)
    {
        return ShellThread.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                var ci = new CMINVOKECOMMANDINFOEX
                {
                    cbSize = (uint)Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                    fMask = 0x4000 /* CMIC_MASK_UNICODE */ | 0x20000000 /* CMIC_MASK_PTINVOKE */,
                    hwnd = _hwnd,
                    lpVerb = (IntPtr)(id - IdFirst),
                    lpVerbW = (IntPtr)(id - IdFirst),
                    nShow = 1,
                    ptInvoke = pt.HasValue ? new POINT { x = pt.Value.X, y = pt.Value.Y } : default,
                };
                _cm?.InvokeCommand(ref ci);
            }
            catch { }
            finally { Dispose(); }
        }).Task;
    }

    /// <summary>The entries of a submenu, asked for when the user opens it (on the shell thread, once).</summary>
    public Task<List<NativeMenuItem>> LoadChildrenAsync(NativeMenuItem parent)
    {
        return ShellThread.Dispatcher.InvokeAsync(() =>
        {
            if (parent.Loaded || _cm == null || _hmenu == IntPtr.Zero) return parent.Children;
            parent.Loaded = true;
            try
            {
                // 0x117 = WM_INITMENUPOPUP: "Open with", "Send to"… fill in at that moment
                IntPtr lp = (IntPtr)(parent.Position & 0xFFFF);
                if (_cm3 != null) _cm3.HandleMenuMsg2(0x117, parent.SubMenu, lp, out _);
                else _cm2?.HandleMenuMsg(0x117, parent.SubMenu, lp);
            }
            catch { }
            try { Convert(parent.SubMenu, parent.Children); Clean(parent.Children); }
            catch { }
            return parent.Children;
        }).Task;
    }

    public void DisposeAsync() => ShellThread.Dispatcher.BeginInvoke(Dispose);

    public void Dispose()
    {
        if (_hmenu != IntPtr.Zero) { DestroyMenu(_hmenu); _hmenu = IntPtr.Zero; }
        if (_cm != null) { try { Marshal.ReleaseComObject(_cm); } catch { } _cm = null; _cm2 = null; _cm3 = null; }
        foreach (var p in _toFree) CoTaskMemFree(p);
        _toFree.Clear();
    }

    // ---------------------------------------------------------------------------------------------
    //  Interop
    // ---------------------------------------------------------------------------------------------

    private const uint MIIM_STATE = 0x1, MIIM_ID = 0x2, MIIM_SUBMENU = 0x4, MIIM_STRING = 0x40, MIIM_BITMAP = 0x80, MIIM_FTYPE = 0x100;
    private const uint MFT_SEPARATOR = 0x800;
    private const uint MFS_GRAYED = 0x3, MFS_DISABLED = 0x3, MFS_CHECKED = 0x8;

    [StructLayout(LayoutKind.Sequential)]
    private struct MENUITEMINFO
    {
        public uint cbSize, fMask, fType, fState, wID;
        public IntPtr hSubMenu, hbmpChecked, hbmpUnchecked, dwItemData, dwTypeData;
        public uint cch;
        public IntPtr hbmpItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CMINVOKECOMMANDINFOEX
    {
        public uint cbSize, fMask;
        public IntPtr hwnd, lpVerb, lpParameters, lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public IntPtr hIcon, lpTitle, lpVerbW, lpParametersW, lpDirectoryW, lpTitleW;
        public POINT ptInvoke;
    }

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string name, out uint eaten, out IntPtr pidl, ref uint attrs);
        [PreserveSig] int EnumObjects(IntPtr hwnd, int flags, out IntPtr enumIdList);
        [PreserveSig] int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        [PreserveSig] int CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetAttributesOf(uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref uint attrs);
        [PreserveSig] int GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref Guid riid, IntPtr reserved, out IntPtr ppv);
        [PreserveSig] int GetDisplayNameOf(IntPtr pidl, uint flags, IntPtr strret);
        [PreserveSig] int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out IntPtr pidlOut);
    }

    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cch);
    }

    // Interfaces declared flat (no inheritance): the method order is exactly that of the COM vtable.
    [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cch);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
    }

    [ComImport, Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cch);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
        [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr wParam, IntPtr lParam, out IntPtr result);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr pbc, out IntPtr pidl, uint attrsIn, out uint attrsOut);
    [DllImport("shell32.dll")]
    private static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr pidlLast);
    [DllImport("shell32.dll")]
    private static extern int SHBindToObject(IntPtr psf, IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
    [DllImport("shell32.dll")]
    private static extern IntPtr ILFindLastID(IntPtr pidl);
    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr p);
    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr h);
    [DllImport("user32.dll")]
    private static extern int GetMenuItemCount(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMenuItemInfoW(IntPtr h, uint item, bool byPosition, ref MENUITEMINFO info);
}
