using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Quai.Native;

namespace Quai.Services;

/// <summary>Ouvrir un fichier, « Ouvrir avec », propriétés : via l'API shell de Windows.</summary>
public static class FileLauncher
{
    /// <summary>Ouvre avec l'application par défaut. Retourne un message d'erreur, ou null.</summary>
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
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return null; } // annulé par l'utilisateur (UAC)
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Boîte « Ouvrir avec… » de Windows.</summary>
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
