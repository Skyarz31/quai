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

    /// <summary>The Windows "How do you want to open this file?" picker (it can also make the choice the default).</summary>
    public static string? ChooseApp(string path)
    {
        if (ChooseAppHook != null) { ChooseAppHook(path); return null; }
        var oai = new NativeMethods.OPENASINFO { pcszFile = path, oaifInFlags = 0x1 | 0x2 | 0x4 /* ALLOW_REGISTRATION | REGISTER_EXT | EXEC */ };
        int hr = NativeMethods.SHOpenWithDialog(OwnerWindow(), ref oai);
        if (hr >= 0 || hr == unchecked((int)0x800704C7)) return null;                      // shown, or closed without a choice
        return new Win32Exception(hr & 0xFFFF).Message;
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

    /// <summary>The Windows "Open with…" picker. Returns an error message, or null.
    /// Not the "openas" verb: Windows 11 answers it with the "no associated application" error box.</summary>
    public static string? OpenWith(string path) => ChooseApp(path);

    public static void Properties(string path) => Verb(path, "properties", true);

    public static void RunAsAdmin(string path) => Verb(path, "runas", false);

    private static void Verb(string path, string verb, bool idList)
    {
        var info = new NativeMethods.SHELLEXECUTEINFO
        {
            cbSize = Marshal.SizeOf<NativeMethods.SHELLEXECUTEINFO>(),
            fMask = idList ? NativeMethods.SEE_MASK_INVOKEIDLIST : 0,
            lpVerb = verb, lpFile = path, nShow = 1,
        };
        NativeMethods.ShellExecuteExW(ref info);
    }
}
