using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Wander.Native;

namespace Wander.Services;

/// <summary>Open a file, "Open with", properties: through the Windows shell API.</summary>
public static class FileLauncher
{
    /// <summary>Opens with the default application. Returns an error message, or null.</summary>
    public static string? Open(string path)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (OpenWithApps.LaunchKept(path)) return null;
            // our own ShellExecuteEx, without the Windows error box: a file no application opens (.env, .log2…)
            // gets the "How do you want to open this file?" picker instead, like in the Windows Explorer
            var info = new NativeMethods.SHELLEXECUTEINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.SHELLEXECUTEINFO>(),
                fMask = NativeMethods.SEE_MASK_FLAG_NO_UI | 0x100 /* SEE_MASK_NOASYNC */,
                hwnd = OwnerWindow(), lpFile = path, nShow = 1,
                lpDirectory = !string.IsNullOrEmpty(dir) && Directory.Exists(dir) ? dir : null,
            };
            if (NativeMethods.ShellExecuteExW(ref info)) return null;
            int err = Marshal.GetLastWin32Error();
            if (err == 1223) return null;                                                  // canceled by the user (UAC)
            if (err == 1155 || info.hInstApp == (IntPtr)31) return ChooseApp(path);        // ERROR_NO_ASSOCIATION / SE_ERR_NOASSOC
            return new Win32Exception(err).Message;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Bench only: called instead of showing the "Open with" picker.</summary>
    internal static Action<string>? ChooseAppHook;

    /// <summary>Wander's own "How do you want to open this file?". Shown a moment later: the menu it was asked from is closed first.</summary>
    public static string? ChooseApp(string path)
    {
        if (ChooseAppHook != null) { ChooseAppHook(path); return null; }
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Wander.Views.AppPicker.Show(path), System.Windows.Threading.DispatcherPriority.Background);
        return null;
    }

    private static IntPtr OwnerWindow()
    {
        try
        {
            var app = System.Windows.Application.Current;
            if (app == null || !app.Dispatcher.CheckAccess()) return IntPtr.Zero;
            var w = System.Linq.Enumerable.FirstOrDefault(System.Linq.Enumerable.OfType<System.Windows.Window>(app.Windows), x => x.IsActive) ?? app.MainWindow;
            return w == null ? IntPtr.Zero : new System.Windows.Interop.WindowInteropHelper(w).Handle;
        }
        catch { return IntPtr.Zero; }
    }

    /// <summary>Where a shortcut (.lnk) points, or null. Read only: used to open shortcuts to folders in Wander instead of the Windows Explorer.</summary>
    public static string? ShortcutTarget(string lnk)
    {
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return null;
            dynamic shell = Activator.CreateInstance(t)!;
            string target = shell.CreateShortcut(lnk).TargetPath;
            return string.IsNullOrEmpty(target) ? null : target;
        }
        catch { return null; }
    }

    public static void Properties(string path) => Verb(path, "properties", true);

    /// <summary>On a thread of its own: Windows waits there for the answer to its prompt, and the menu would stay on the screen meanwhile.</summary>
    public static void RunAsAdmin(string path)
    {
        var t = new System.Threading.Thread(() => Verb(path, "runas", false)) { IsBackground = true, Name = "run-as-admin" };
        t.SetApartmentState(System.Threading.ApartmentState.STA);
        t.Start();
    }

    private static void Verb(string path, string verb, bool idList)
    {
        var info = new NativeMethods.SHELLEXECUTEINFO
        {
            cbSize = Marshal.SizeOf<NativeMethods.SHELLEXECUTEINFO>(),
            fMask = idList ? NativeMethods.SEE_MASK_INVOKEIDLIST : 0x100 /* SEE_MASK_NOASYNC */,
            lpVerb = verb, lpFile = path, nShow = 1,
        };
        NativeMethods.ShellExecuteExW(ref info);
    }
}
