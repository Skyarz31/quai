using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Wander.Services;

/// <summary>
/// Win+E opens Wander, and the Windows explorer never starts: recent versions of Windows 11 open it whatever the registry says, so its
/// empty window showed for a moment before Wander closed it. While Wander runs as the default, this keyboard hook takes that one combination.
/// Every other key is passed on at once, unread: nothing is recorded, kept or sent. It lives on a thread of its own, so typing never waits
/// for Wander's window, and it disappears with Wander. A program running as administrator in front keeps its keys: Windows answers there.
/// </summary>
public static class WinEKey
{
    public static event Action? Pressed;

    private const int KeyE = 0x45, LeftWin = 0x5B, RightWin = 0x5C, Unassigned = 0xE8;
    private static Thread? _thread;
    private static uint _threadId;
    private static HookProc? _proc;
    private static bool _held;

    public static void Start()
    {
        if (_thread != null) return;
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            PeekMessageW(out _, IntPtr.Zero, 0, 0, 0);      // creates the message queue, for Stop
            _proc = OnKey; _held = false;
            IntPtr hook = SetWindowsHookExW(13 /* WH_KEYBOARD_LL */, _proc, GetModuleHandleW(null), 0);
            ready.Set();
            while (GetMessageW(out _, IntPtr.Zero, 0, 0) > 0) { }
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        }) { IsBackground = true, Name = "win-e", Priority = ThreadPriority.Highest };
        _thread.Start();
        ready.Wait(2000);
    }

    public static void Stop()
    {
        if (_thread == null) return;
        PostThreadMessageW(_threadId, 0x12 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
        _thread = null;
    }

    private static IntPtr OnKey(int code, IntPtr message, ref KeyInfo key)
    {
        if (code == 0 && key.Code == KeyE)
        {
            bool down = (int)message is 0x100 or 0x104;
            if (!down && _held) { _held = false; return 1; }
            if (down && (_held || IsWinE(Down(LeftWin) || Down(RightWin), Down(0x10), Down(0x11), Down(0x12))))
            {
                if (_held) return 1;                        // the key repeats while it is held
                _held = true;
                // Windows opens the Start menu when it sees the Windows key alone: a key that means nothing prevents it
                keybd_event(Unassigned, 0, 0, UIntPtr.Zero); keybd_event(Unassigned, 0, 2, UIntPtr.Zero);
                ThreadPool.QueueUserWorkItem(_ => Pressed?.Invoke());
                return 1;
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, message, ref key);
    }

    internal static bool IsWinE(bool win, bool shift, bool ctrl, bool alt) => win && !shift && !ctrl && !alt;

    private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    [StructLayout(LayoutKind.Sequential)] private struct KeyInfo { public int Code, Scan, Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public IntPtr Hwnd; public uint Id; public IntPtr W, L; public uint Time; public int X, Y; }
    private delegate IntPtr HookProc(int code, IntPtr message, ref KeyInfo key);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookExW(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, ref KeyInfo key);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern int GetMessageW(out Message m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out Message m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);
}
