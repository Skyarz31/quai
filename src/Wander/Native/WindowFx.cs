using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Wander.Native;

/// <summary>
/// Window helpers. Wander's windows keep the standard caption/frame styles (the custom title bar is drawn over them by WindowChrome),
/// so Windows plays its own open / close / minimize / restore animations; they follow the system's "animation effects" switch.
/// </summary>
public static class WindowFx
{
    /// <summary>
    /// Makes the title-bar buttons (minimize, maximize / restore, close) work in every Wander window.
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
}
