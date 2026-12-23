using System;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Wander.Services;

/// <summary>
/// Wander's icon in the notification area while it stays ready in the background (its window closed):
/// a click opens Wander, a right-click offers the favorites, the folders last opened, and Quit. Removed when Wander quits.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int WM_APP_TRAY = 0x8000 + 77;
    private readonly HwndSource _src;
    private readonly IntPtr _icon;
    private readonly uint _taskbarCreated;
    private readonly Action _open, _quit;
    private readonly Action<string> _go;
    private bool _added;

    public TrayIcon(Action open, Action<string> go, Action quit)
    {
        _open = open; _go = go; _quit = quit;
        _src = new HwndSource(new HwndSourceParameters("WanderTray") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */ });
        _src.AddHook(Hook);
        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
        IntPtr[] small = new IntPtr[1];
        ExtractIconExW(Environment.ProcessPath ?? "", 0, null, small, 1);
        _icon = small[0];
        Add();
    }

    private void Add()
    {
        var d = Data();
        d.uFlags = 0x1 | 0x2 | 0x4; // NIF_MESSAGE | NIF_ICON | NIF_TIP
        _added = Shell_NotifyIconW(0 /* NIM_ADD */, ref d);
    }

    /// <summary>Takes away the icon of another Wander (see <see cref="Leftovers"/>).</summary>
    internal static void Remove(IntPtr window)
    {
        var d = new NOTIFYICONDATAW { cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(), hWnd = window, uID = 1 };
        Shell_NotifyIconW(2 /* NIM_DELETE */, ref d);
    }

    private NOTIFYICONDATAW Data() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(), hWnd = _src.Handle, uID = 1, uCallbackMessage = WM_APP_TRAY, hIcon = _icon,
        szTip = Tr("Wander is ready: Windows' folder, Open and Save windows open in Wander"),
    };

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_APP_TRAY)
        {
            int ev = (int)lParam & 0xFFFF;
            if (ev == 0x0202 /* WM_LBUTTONUP */) _open();
            else if (ev == 0x0205 /* WM_RBUTTONUP */) ShowMenu();
            handled = true;
        }
        else if (msg == _taskbarCreated) Add();   // Explorer restarted: the icon must be added again
        return IntPtr.Zero;
    }

    private void ShowMenu()
    {
        SetForegroundWindow(_src.Handle);
        var m = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        var open = new MenuItem { Header = Tr("Open Wander"), FontWeight = System.Windows.FontWeights.SemiBold };
        open.Click += (_, _) => _open();
        var quit = new MenuItem { Header = Tr("Quit Wander") };
        quit.Click += (_, _) => _quit();
        m.Items.Add(open);
        Wander.Views.QuickFolders.Fill(m, Wander.Views.QuickFolders.Outside(), _go);
        m.Items.Add(new Separator()); m.Items.Add(quit);
        m.IsOpen = true;
    }

    public void Dispose()
    {
        if (_added) { var d = Data(); Shell_NotifyIconW(2 /* NIM_DELETE */, ref d); _added = false; }
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
        _src.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize; public IntPtr hWnd; public uint uID; public uint uFlags; public int uCallbackMessage; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(uint msg, ref NOTIFYICONDATAW data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint ExtractIconExW(string file, int index, IntPtr[]? large, IntPtr[] small, uint n);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
}
