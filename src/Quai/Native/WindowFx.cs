using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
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

    /// <summary>
    /// Makes the title-bar buttons (minimize, maximize / restore, close) work in every Quai window.
    /// They are templated buttons bound to the standard system commands, which only run if something handles them.
    /// </summary>
    public static void RegisterCaptionCommands()
    {
        void Add(RoutedCommand cmd, Action<Window> run, Func<Window, bool> can) =>
            CommandManager.RegisterClassCommandBinding(typeof(Window), new CommandBinding(cmd,
                (s, _) => { if (s is Window w) run(w); },
                (s, e) => { e.CanExecute = s is Window w && can(w); e.Handled = true; }));
        Add(SystemCommands.CloseWindowCommand, SystemCommands.CloseWindow, _ => true);
        Add(SystemCommands.MinimizeWindowCommand, SystemCommands.MinimizeWindow, w => w.ResizeMode != ResizeMode.NoResize);
        Add(SystemCommands.MaximizeWindowCommand, SystemCommands.MaximizeWindow, w => w.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip);
        Add(SystemCommands.RestoreWindowCommand, SystemCommands.RestoreWindow, w => w.ResizeMode != ResizeMode.NoResize);
    }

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

    private const int DWMWA_CLOAK = 13;

    /// <summary>Hides or shows a window to the compositor without any transition (a cloaked window is still alive and still rendered by the app).</summary>
    public static void Cloak(IntPtr hwnd, bool on)
    {
        if (hwnd == IntPtr.Zero) return;
        try { int v = on ? 1 : 0; DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref v, sizeof(int)); } catch { }
    }

    /// <summary>
    /// The window stays invisible until its first frame is drawn, then appears at once: no opening animation, and no half-drawn frame
    /// (a window that is shown before it is painted looks like it "builds up"). A timer shows it anyway if no frame ever comes.
    /// </summary>
    public static void AppearWhenReady(Window w)
    {
        bool shown = false;
        void Show()
        {
            if (shown) return;
            shown = true;
            Cloak(new WindowInteropHelper(w).Handle, false);
        }
        w.SourceInitialized += (_, _) =>
        {
            Cloak(new WindowInteropHelper(w).Handle, true);
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            t.Tick += (_, _) => { t.Stop(); Show(); };
            t.Start();
        };
        w.ContentRendered += (_, _) => w.Dispatcher.BeginInvoke(new Action(Show), System.Windows.Threading.DispatcherPriority.Render);
    }

    /// <summary>Call when the window is really closing (not cancelled): it disappears at once instead of playing the closing animation.</summary>
    public static void VanishNow(Window w) => Cloak(new WindowInteropHelper(w).Handle, true);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
