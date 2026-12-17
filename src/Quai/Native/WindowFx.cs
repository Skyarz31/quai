using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Quai.Native;

/// <summary>
/// Quai has no window animation: opening, closing, minimizing and restoring are instant.
/// Windows plays those animations itself (DWM); this asks it not to, for Quai's windows only (a per-window attribute, nothing global,
/// nothing written to the registry).
/// </summary>
public static class WindowFx
{
    private const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;

    /// <summary>Call right after creating the window, before it is shown.</summary>
    public static void NoTransitions(Window w)
    {
        w.SourceInitialized += (_, _) => Apply(new WindowInteropHelper(w).Handle);
        if (new WindowInteropHelper(w).Handle != IntPtr.Zero) Apply(new WindowInteropHelper(w).Handle);
    }

    private static void Apply(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            int on = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, ref on, sizeof(int));
        }
        catch { /* DWM unavailable: the animations simply stay */ }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
