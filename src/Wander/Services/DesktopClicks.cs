using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace Wander.Services;

/// <summary>What was right-clicked on the desktop: the selected files, where, and how Windows renames one in place.</summary>
public sealed record DesktopPick(IReadOnlyList<string> Paths, int X, int Y, Action Rename);

/// <summary>
/// A right-click on a file, a folder or a shortcut of the desktop opens Wander's menu. The desktop itself stays the one of Windows and explorer.exe is
/// not changed: a mouse hook, like the one of <see cref="WinEKey"/> for Win+E, keeps that click and Wander asks Windows which icon is under it.
/// Everything else goes back to Windows as it was: the empty desktop, This PC, the Recycle Bin and the other icons that are not files, a drag with the right
/// button, Shift + right-click. Movements and other clicks are passed on at once, unread. The hook goes away while a game or a film fills the screen.
/// </summary>
public static class DesktopClicks
{
    public static event Action<DesktopPick>? Picked;

    private const int Down = 0x204, Up = 0x205, Move = 0x200;
    private static readonly UIntPtr Mine = 0x57414E44;      // the clicks given back, so that they are not taken again
    private static Thread? _thread;
    private static uint _threadId;
    private static HookProc? _proc;
    private static EventProc? _front;
    private static Dispatcher? _asker;
    private static IntPtr _hook, _icons;
    private static bool _held;
    private static Point _at;

    public static void Start()
    {
        if (_thread != null) return;
        var asker = new Thread(() =>
        {
            _asker = Dispatcher.CurrentDispatcher;
            _asker.BeginInvoke(DesktopIcons.WarmUp);       // the first question to Windows takes a fifth of a second: not at the first click
            Dispatcher.Run();
        }) { IsBackground = true, Name = "desktop-icons" };
        asker.SetApartmentState(ApartmentState.STA);
        asker.Start();
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            PeekMessageW(out _, IntPtr.Zero, 0, 0, 0);      // creates the message queue, for Stop
            _proc = OnMouse; _held = false; _front = (_, _, _, _, _, _, _) => Look();
            Look();
            IntPtr watch = SetWinEventHook(3, 3 /* EVENT_SYSTEM_FOREGROUND */, IntPtr.Zero, _front, 0, 0, 0);
            UIntPtr timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, 3000, IntPtr.Zero);     // a window that fills the screen without changing place in the order
            ready.Set();
            while (GetMessageW(out var m, IntPtr.Zero, 0, 0) > 0) { if (m.Id == 0x113 /* WM_TIMER */) Look(); else DispatchMessageW(ref m); }
            KillTimer(IntPtr.Zero, timer);
            UnhookWinEvent(watch);
            if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }) { IsBackground = true, Name = "desktop-clicks", Priority = ThreadPriority.Highest };
        _thread.Start();
        ready.Wait(2000);
    }

    public static void Stop()
    {
        if (_thread == null) return;
        PostThreadMessageW(_threadId, 0x12 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
        _thread = null;
        _asker?.InvokeShutdown();
        _asker = null;
    }

    /// <summary>The hook is there, except behind a window that fills the screen.</summary>
    private static void Look()
    {
        bool want = !FillsTheScreen(GetForegroundWindow());
        if (want && _hook == IntPtr.Zero) _hook = SetWindowsHookExW(14 /* WH_MOUSE_LL */, _proc!, GetModuleHandleW(null), 0);
        else if (!want && _hook != IntPtr.Zero && !_held) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
    }

    private static bool FillsTheScreen(IntPtr h)
    {
        if (h == IntPtr.Zero || IsZoomed(h) || ClassOf(h) is "Progman" or "WorkerW" || !GetWindowRect(h, out var w)) return false;
        var mi = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfoW(MonitorFromWindow(h, 2), ref mi) && w.L <= mi.All.L && w.T <= mi.All.T && w.R >= mi.All.R && w.B >= mi.All.B;
    }

    private static IntPtr OnMouse(int code, IntPtr message, ref MouseInfo mouse)
    {
        int m = (int)message;
        if (code != 0 || (m == Move && !_held) || m is not (Move or Down or Up) || mouse.Extra == Mine) return CallNextHookEx(IntPtr.Zero, code, message, ref mouse);
        if (m == Down)
        {
            IntPtr icons = IconsAt(mouse.At);
            if (icons == IntPtr.Zero || (GetAsyncKeyState(0x10) & 0x8000) != 0 || MenuOpen(0) || MenuOpen(GetWindowThreadProcessId(icons, out _))) return CallNextHookEx(IntPtr.Zero, code, message, ref mouse);
            _icons = icons; _at = mouse.At; _held = true;
            return 1;
        }
        if (_held && m == Move && IsDrag(_at.X, _at.Y, mouse.At.X, mouse.At.Y))
        {
            _held = false;
            Send(8 /* right button down */);          // a drag with the right button: Windows does it, from here
        }
        else if (_held && m == Up)
        {
            _held = false;
            var (icons, at, asker) = (_icons, _at, _asker);
            if (asker == null) { Send(8 | 16); return 1; }
            asker.BeginInvoke(() =>
            {
                DesktopPick? pick = null;
                try { pick = DesktopIcons.Pick(icons, at.X, at.Y); } catch { }
                if (pick == null) Send(8 | 16); else Picked?.Invoke(pick);
            });
            return 1;
        }
        return CallNextHookEx(IntPtr.Zero, code, message, ref mouse);
    }

    internal static bool IsDrag(int x0, int y0, int x, int y) => Math.Abs(x - x0) > 5 || Math.Abs(y - y0) > 5;

    /// <summary>The list of icons of the desktop, if it is what is under the mouse.</summary>
    private static IntPtr IconsAt(Point p)
    {
        IntPtr h = WindowFromPoint(p);
        return h != IntPtr.Zero && ClassOf(h) == "SysListView32" && ClassOf(GetAncestor(h, 2)) is "Progman" or "WorkerW" ? h : IntPtr.Zero;
    }

    private static string ClassOf(IntPtr h) { var s = new StringBuilder(32); GetClassNameW(h, s, s.Capacity); return s.ToString(); }

    /// <summary>A menu of Windows is open: the click is there to close it.</summary>
    private static bool MenuOpen(uint thread)
    {
        var g = new GuiInfo { Size = Marshal.SizeOf<GuiInfo>() };
        return GetGUIThreadInfo(thread, ref g) && (g.Flags & (4 | 8 | 16)) != 0;
    }

    /// <summary>Gives the right button back to Windows, where the mouse is.</summary>
    private static void Send(uint buttons)
    {
        if ((buttons & 8) != 0) mouse_event(8, 0, 0, 0, Mine);
        if ((buttons & 16) != 0) mouse_event(16, 0, 0, 0, Mine);
    }

    /// <summary>Windows only lets the program that got the last input come to the front: a movement of nothing is one.</summary>
    internal static void BringToFront(IntPtr h) { mouse_event(1, 0, 0, 0, Mine); SetForegroundWindow(h); }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInfo { public Point At; public int Data, Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Box All, Work; public int Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct GuiInfo { public int Size, Flags; public IntPtr Active, Focus, Capture, Menu, Moving, Caret; public Box CaretBox; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public IntPtr Hwnd; public uint Id; public IntPtr W, L; public uint Time; public int X, Y; }
    private delegate IntPtr HookProc(int code, IntPtr message, ref MouseInfo mouse);
    private delegate void EventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookExW(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, ref MouseInfo mouse);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, EventProc proc, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern UIntPtr SetTimer(IntPtr h, UIntPtr id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr h, UIntPtr id);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint what);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Box r);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(IntPtr m, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern int GetMessageW(out Message m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref Message m);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out Message m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);
}

/// <summary>The icons of the desktop, asked to Windows through its public interfaces (IFolderView, accessibility). Used on one thread.</summary>
internal static class DesktopIcons
{
    private static IFolderView? _view;
    private static IntPtr _of;

    /// <summary>What is selected once the icon at this point is right-clicked, or null: nothing there, or not only files of the desktop.</summary>
    public static DesktopPick? Pick(IntPtr icons, int x, int y)
    {
        if (AccessibleObjectFromPoint((uint)x | (long)y << 32, out _, out object child) != 0 || child is not int n || n <= 0) return null;
        int index = n - 1;
        if (_view == null || (_of != icons && _of != IntPtr.Zero) || _view.ItemCount(2, out _) != 0) { _view = View(); _of = icons; }       // Windows makes a new one when its explorer restarts
        if (_view is not { } view) return null;
        bool selected = ((long)SendMessageW(icons, 0x102C /* LVM_GETITEMSTATE */, index, 2 /* LVIS_SELECTED */) & 2) != 0;
        if (!selected && view.SelectItem(index, 1 | 4 | 16 /* select, only this one, focus */) != 0) return null;
        var paths = Selected(view);
        if (paths == null || !AllOnDesktop(paths, DesktopFolders())) return null;
        return new DesktopPick(paths, x, y, () =>
        {
            DesktopClicks.BringToFront(GetAncestor(icons, 2));
            view.SelectItem(index, 3 | 4 | 8 | 16 /* edit the name, only this one, in view, focus */);
        });
    }

    internal static void WarmUp() { _view = View(); _of = IntPtr.Zero; }

    internal static string[] DesktopFolders() => new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory }.Select(Environment.GetFolderPath).Where(d => d.Length > 0).ToArray();

    /// <summary>The icon of your user folder has a path too, but it is not on the desktop: deleting it would delete everything.</summary>
    internal static bool AllOnDesktop(IReadOnlyCollection<string> paths, string[] desktops) =>
        paths.Count > 0 && paths.All(p => Path.GetDirectoryName(p) is { } dir && desktops.Any(d => string.Equals(d.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)));

    private static List<string>? Selected(IFolderView view)
    {
        Guid id = typeof(IShellItemArray).GUID;
        if (view.Items(1 /* the selection */, ref id, out object? o) != 0 || o is not IShellItemArray all || all.GetCount(out int count) != 0) return null;
        var paths = new List<string>(count);
        for (int i = 0; i < count; i++)
        {
            if (all.GetItemAt(i, out object? item) != 0 || item is not IShellItem s || s.GetDisplayName(0x80058000 /* its path */, out IntPtr text) != 0) return null;
            paths.Add(Marshal.PtrToStringUni(text)!);
            Marshal.FreeCoTaskMem(text);
        }
        return paths;
    }

    /// <summary>The view of the desktop, kept until it no longer answers.</summary>
    internal static IFolderView? View()
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            object place = 0, none = Type.Missing;
            object? desktop = ((IShellWindows)(object)shell.Windows()).FindWindowSW(ref place, ref none, 8 /* the desktop */, out _, 1);
            Guid service = new("4C96BE40-915C-11CF-99D3-00AA004AE837"), id = typeof(IShellBrowser).GUID;
            if (desktop is not IServiceProvider p || p.QueryService(ref service, ref id, out object? b) != 0 || b is not IShellBrowser browser) return null;
            return browser.QueryActiveShellView(out object? v) == 0 ? v as IFolderView : null;
        }
        catch { return null; }
    }

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    private interface IShellWindows
    {
        [DispId(0x60020008)] [return: MarshalAs(UnmanagedType.IDispatch)]
        object? FindWindowSW([In, MarshalAs(UnmanagedType.Struct)] ref object place, [In, MarshalAs(UnmanagedType.Struct)] ref object root, int kind, out int hwnd, int options);
    }
    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider { [PreserveSig] int QueryService(ref Guid service, ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object? o); }
    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void A(); void B(); void C(); void D(); void E(); void F(); void G(); void H(); void I(); void J(); void K(); void L();
        [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object? view);
    }
    [ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IFolderView
    {
        void A(); void B(); void C(); void D();
        [PreserveSig] int ItemCount(uint which, out int n);
        [PreserveSig] int Items(uint which, ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object? o);
        void G(); void H(); void I(); void J(); void K(); void L();
        [PreserveSig] int SelectItem(int index, uint how);
    }
    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void A(); void B(); void C(); void D();
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int GetItemAt(int i, [MarshalAs(UnmanagedType.IUnknown)] out object? item);
    }
    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem { void A(); void B(); [PreserveSig] int GetDisplayName(uint kind, out IntPtr text); }

    [DllImport("oleacc.dll")] private static extern int AccessibleObjectFromPoint(long point, [MarshalAs(UnmanagedType.IUnknown)] out object? o, [MarshalAs(UnmanagedType.Struct)] out object child);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint what);
}
