using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Quai.Native;

namespace Quai.Services;

/// <summary>Open a file, "Open with", properties: through the Windows shell API.</summary>
public static class FileLauncher
{
    /// <summary>Opens with the default application. Returns an error message, or null.</summary>
    public static string? Open(string path)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            var psi = new ProcessStartInfo(path) { UseShellExecute = true };
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) psi.WorkingDirectory = dir;
            Process.Start(psi)?.Dispose();
            return null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return null; } // canceled by the user (UAC)
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Where a shortcut (.lnk) points, or null. Read only: used to open shortcuts to folders in Quai instead of the Windows Explorer.</summary>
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

    /// <summary>The Windows "Open with…" dialog.</summary>
    public static void OpenWith(string path) => Verb(path, "openas", false);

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
