using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Wander.Core;

/// <summary>
/// Asking Windows whether a folder of a computer that is off exists takes up to 40 s, and freezes the window if it is asked there.
/// A folder of the network is therefore taken as existing: reading it, in the background, says the truth.
/// </summary>
internal static class Reach
{
    public static bool IsRemote(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return true;
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return !path.StartsWith(@"\\?\", StringComparison.Ordinal) && !path.StartsWith(@"\\.\", StringComparison.Ordinal);
        return path.Length >= 2 && path[1] == ':' && GetDriveTypeW(path.Substring(0, 2) + "\\") == 4 /* DRIVE_REMOTE */;       // asks the list of drives, not the computer
    }

    /// <summary>False only when the folder surely does not exist. Never waits for the network.</summary>
    public static bool MayExist(string path) => FolderReader.IsVirtual(path) || IsRemote(path) || Directory.Exists(path);

    /// <summary>A folder of a drive that is not there now (USB stick, memory card, encrypted disk still locked): it may well come back.</summary>
    public static bool DriveGone(string path)
    {
        if (IsRemote(path) || path.Length < 3 || path[1] != ':') return false;
        try { return !Directory.Exists(path.Substring(0, 2) + "\\"); } catch { return false; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GetDriveTypeW(string root);
}
