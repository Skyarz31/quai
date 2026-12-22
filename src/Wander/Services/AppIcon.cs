using System;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Wander.Services;

/// <summary>The application logo (Resources/wander.png, drawn by tools/logo/make_logo.py): window and taskbar icon, sidebar brand.</summary>
public static class AppIcon
{
    private static BitmapImage? _image;

    public static BitmapImage Image
    {
        get
        {
            if (_image != null) return _image;
            var b = new BitmapImage();
            b.BeginInit();
            b.UriSource = new Uri("pack://application:,,,/Resources/wander.png");
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.EndInit();
            b.Freeze();
            return _image = b;
        }
    }

    /// <summary>Gives every window of the app the logo (the taskbar shows it).</summary>
    public static void Register()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is Window { Icon: null } w) { try { w.Icon = Image; } catch { } }
        }));
    }
}
