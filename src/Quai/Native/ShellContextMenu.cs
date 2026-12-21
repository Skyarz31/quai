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
        long queued = System.Diagnostics.Stopwatch.GetTimestamp();
        return ShellThread.Dispatcher.InvokeAsync(() =>
        {
            var m = new ShellContextMenu { _hwnd = hwnd };
            double wait = System.Diagnostics.Stopwatch.GetElapsedTime(queued).TotalMilliseconds;
            try { var ok = m.Build(paths, background, extended); LastTimings = $"wait={wait:F0} " + LastTimings; return ok ? m : Dispose0(m); }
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
            try { InvokeNow(id, pt.HasValue ? new POINT { x = pt.Value.X, y = pt.Value.Y } : null); }
            finally { Dispose(); }
        }).Task;
    }

    private void InvokeNow(uint id, POINT? pt)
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
                    ptInvoke = pt ?? default,
                };
                _cm?.InvokeCommand(ref ci);
            }
            catch { }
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

    // ----- "Show more options": the full classic Windows menu -----

    /// <summary>The mouse position, in screen pixels.</summary>
    public static System.Drawing.Point CursorPos() => GetCursorPos(out var p) ? new System.Drawing.Point(p.x, p.y) : default;

    /// <summary>Bench only: called once the classic menu is on screen, with its rectangle and entries; return true to close it.</summary>
    internal static Func<System.Drawing.Rectangle, List<string>, bool>? ClassicShownHook;

    private static System.Windows.Interop.HwndSource? _owner;
    private static ShellContextMenu? _tracking;

    /// <summary>
    /// Shows the whole Windows menu (everything the Explorer shows under "Show more options") at x, y, on the shell thread,
    /// and runs the chosen entry. Returns "rename" when the user chose Rename (Quai renames in its own view), otherwise null.
    /// The menu is released afterwards.
    /// </summary>
    public Task<string?> ShowClassicAsync(int x, int y)
    {
        return ShellThread.Dispatcher.InvokeAsync<string?>(() =>
        {
            try
            {
                if (_cm == null || _hmenu == IntPtr.Zero) return null;
                _owner ??= new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("Quai.ShellMenu")
                {
                    Width = 0, Height = 0, PositionX = -32000, PositionY = -32000,
                    WindowStyle = unchecked((int)0x80000000) /* WS_POPUP */, ExtendedWindowStyle = 0x80 /* WS_EX_TOOLWINDOW */,
                });
                if (_owner.Handle == IntPtr.Zero) return null;
                _owner.RemoveHook(OwnerHook);
                _owner.AddHook(OwnerHook);
                _tracking = this;
                _shownReported = false;
                SetForegroundWindow(_owner.Handle);
                uint cmd = TrackPopupMenuEx(_hmenu, 0x100 /* TPM_RETURNCMD */ | 0x2 /* TPM_RIGHTBUTTON */, x, y, _owner.Handle, IntPtr.Zero);
                PostMessage(_owner.Handle, 0, IntPtr.Zero, IntPtr.Zero);
                _tracking = null;
                if (cmd < IdFirst) return null;
                if (Verb(cmd).Equals("rename", StringComparison.OrdinalIgnoreCase)) return "rename";
                InvokeNow(cmd, new POINT { x = x, y = y });
                return null;
            }
            catch { return null; }
            finally { _tracking = null; Dispose(); }
        }).Task;
    }

    private static bool _shownReported;
    internal static IntPtr LastClassicWindow;

    internal static void CloseClassicForTest() => ShellThread.Dispatcher.BeginInvoke(() => EndMenu());

    /// <summary>The owner window of the classic menu: hands the menu messages to the shell extensions ("Send to", "Open with", icons…).</summary>
    private static IntPtr OwnerHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        var t = _tracking;
        if (t == null) return IntPtr.Zero;
        if (msg == 0x121 /* WM_ENTERIDLE */ && !_shownReported && ClassicShownHook != null)
        {
            _shownReported = true;
            var r = default(RECT);
            // the visible menu window of this process (hidden "#32768" windows exist everywhere)
            uint me = (uint)Environment.ProcessId;
            EnumWindows((h, _) =>
            {
                var cls = new StringBuilder(32);
                GetClassNameW(h, cls, 32);
                if (cls.ToString() == "#32768" && IsWindowVisible(h) && GetWindowThreadProcessId(h, out var pid) != 0 && pid == me) { GetWindowRect(h, out r); LastClassicWindow = h; return false; }
                return true;
            }, IntPtr.Zero);
            var texts = new List<string>();
            int n = GetMenuItemCount(t._hmenu);
            for (int i = 0; i < n; i++)
            {
                var sb = new StringBuilder(256);
                GetMenuStringW(t._hmenu, (uint)i, sb, 256, 0x400 /* MF_BYPOSITION */);
                texts.Add(sb.Length == 0 ? "-----" : StripMnemonic(sb.ToString()));
            }
            if (ClassicShownHook(System.Drawing.Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom), texts)) EndMenu();
            return IntPtr.Zero;
        }
        if (msg is 0x117 /* WM_INITMENUPOPUP */ or 0x2B /* WM_DRAWITEM */ or 0x2C /* WM_MEASUREITEM */ or 0x120 /* WM_MENUCHAR */)
        {
            try
            {
                if (t._cm3 != null) { t._cm3.HandleMenuMsg2((uint)msg, wParam, lParam, out var res); handled = true; return res; }
                if (t._cm2 != null) { t._cm2.HandleMenuMsg((uint)msg, wParam, lParam); handled = true; return IntPtr.Zero; }
            }
            catch { }
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(IntPtr hmenu, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EndMenu();
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetMenuStringW(IntPtr hmenu, uint item, StringBuilder sb, int max, uint flags);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int left, top, right, bottom; }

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
