using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Wander.Services;

/// <summary>
/// The windows of other programs that Wander keeps out of sight while it answers in their place. Each carries a mark (which Wander hid it, and where it was),
/// so that a Wander that is stopped or crashes never leaves a program waiting for a window nobody can see: a small guard (<c>--give-back</c>), started with
/// the first dialog, shows them again at once, and so does the next Wander that starts. The marks are window properties: they vanish with the window.
/// </summary>
internal static class HiddenWindows
{
    public const string Flag = "--give-back";
    private const string By = "Wander.HiddenBy", Since = "Wander.HiddenSince", Place = "Wander.Place";
    private const long HasPlace = 1L << 62;

    private static readonly long Born = StartOf(Environment.ProcessId);

    /// <summary>Call before the window is hidden.</summary>
    public static void Mark(IntPtr h)
    {
        SetPropW(h, By, (IntPtr)Environment.ProcessId);
        SetPropW(h, Since, (IntPtr)Born);
    }

    /// <summary>Call before the window is moved away.</summary>
    public static void MarkPlace(IntPtr h, int left, int top) => SetPropW(h, Place, (IntPtr)Pack(left, top));

    public static void Unmark(IntPtr h)
    {
        RemovePropW(h, By); RemovePropW(h, Since); RemovePropW(h, Place);
    }

    internal static long Pack(int left, int top) => HasPlace | (long)(uint)(left + 0x100000) << 24 | (uint)(top + 0x100000);
    internal static (int Left, int Top)? Unpack(long v) => (v & HasPlace) == 0 ? null : ((int)(v >> 24 & 0xFFFFFF) - 0x100000, (int)(v & 0xFFFFFF) - 0x100000);

    /// <summary>Shows again every window hidden by a Wander that is gone. Returns how many.</summary>
    /// <param name="front">Also in front: a program waits for an answer there.</param>
    public static int GiveBackOrphans(bool front = true)
    {
        var orphans = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            int by = (int)GetPropW(h, By);
            if (by != 0 && by != Environment.ProcessId && StartOf(by) != (long)GetPropW(h, Since)) orphans.Add(h);
            return true;
        }, IntPtr.Zero);
        foreach (var h in orphans)
        {
            var place = Unpack((long)GetPropW(h, Place));
            Unmark(h);
            if (place is { } p) SetWindowPos(h, IntPtr.Zero, p.Left, p.Top, 0, 0, 0x1 | 0x4 | 0x10 /* NOSIZE | NOZORDER | NOACTIVATE */);
            ShowAgain(h);
            if (front && place != null) SetForegroundWindow(h);
        }
        return orphans.Count;
    }

    /// <summary>Takes the transparency away.</summary>
    public static void ShowAgain(IntPtr h)
    {
        if (!IsWindow(h)) return;
        SetLayeredWindowAttributes(h, 0, 255, 2 /* LWA_ALPHA */);
        SetWindowLongPtrW(h, -20, (IntPtr)(GetWindowLongPtrW(h, -20) & ~0x80000L /* WS_EX_LAYERED */));
        RedrawWindow(h, IntPtr.Zero, IntPtr.Zero, 0x1 | 0x4 | 0x80 | 0x400 /* INVALIDATE | ERASE | ALLCHILDREN | FRAME */);
    }

    // ----- the guard -----
    /// <summary>Set by the application (not by the tests): Wander has something to be guarded.</summary>
    internal static bool GuardAllowed;
    private static Process? _guard;

    /// <summary>Starts the guard of this Wander, unless it is already there.</summary>
    public static void StartGuard()
    {
        if (!GuardAllowed || Environment.ProcessPath is not { } exe) return;
        try
        {
            if (_guard is { HasExited: false }) return;
            _guard?.Dispose();
            _guard = Process.Start(new ProcessStartInfo(exe, Flag + " " + Environment.ProcessId) { UseShellExecute = false, CreateNoWindow = true });
        }
        catch { _guard = null; }      // the next Wander shows them again
    }

    /// <summary>The guard itself: waits for the end of that Wander. It leaves by itself when nothing has been hidden for half a minute.</summary>
    public static int Guard(int pid)
    {
        IntPtr wander = OpenProcess(0x100000 /* SYNCHRONIZE */, false, (uint)pid);
        for (int quiet = 0; ;)
        {
            if (wander == IntPtr.Zero || WaitForSingleObject(wander, 1000) == 0) { GiveBackOrphans(); return 0; }
            quiet = AnyOf(pid) ? 0 : quiet + 1;
            if (quiet > 30) return 0;
        }
    }

    private static bool AnyOf(int pid)
    {
        bool any = false;
        EnumWindows((h, _) => { if ((int)GetPropW(h, By) == pid) any = true; return !any; }, IntPtr.Zero);
        return any;
    }

    /// <summary>When that process started (a number is given again to another process later); 0 when it is gone.</summary>
    private static long StartOf(int pid)
    {
        IntPtr p = OpenProcess(0x1000 | 0x100000 /* QUERY_LIMITED_INFORMATION | SYNCHRONIZE */, false, (uint)pid);
        if (p == IntPtr.Zero) return 0;
        try { return WaitForSingleObject(p, 0) != 0 && GetProcessTimes(p, out long start, out _, out _, out _) ? start : 0; }
        finally { CloseHandle(p); }
    }

    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetPropW(IntPtr h, string name, IntPtr value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetPropW(IntPtr h, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr RemovePropW(IntPtr h, string name);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern long GetWindowLongPtrW(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtrW(IntPtr h, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr region, uint flags);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr h, out long start, out long end, out long kernel, out long user);
}
