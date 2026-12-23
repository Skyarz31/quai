using System;
using System.Windows;
using System.Windows.Input;

namespace Wander.Views;

/// <summary>A click on something that is not a button: pressed and released on it. A press that began elsewhere, such as a selection drawn with the mouse, does nothing.</summary>
internal static class Press
{
    public static void On(FrameworkElement on, Action<MouseButtonEventArgs> clicked)
    {
        bool down = false;
        on.MouseLeftButtonDown += (_, _) => down = true;
        on.MouseLeave += (_, _) => down = false;
        on.MouseLeftButtonUp += (_, e) =>
        {
            if (!down) return;
            down = false;
            clicked(e);
        };
    }
}
