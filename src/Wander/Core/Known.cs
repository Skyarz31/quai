using System;
using System.Runtime.InteropServices;

namespace Wander.Core;

/// <summary>Dossiers utilisateur courants.</summary>
public static class Known
{
    public static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    public static string Pictures => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
    public static string Music => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
    public static string Videos => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string Downloads => Folder(new Guid("374DE290-123F-4565-9164-39C4925E467B")) ?? System.IO.Path.Combine(Home, "Downloads");

    public static string? Folder(Guid id)
    {
        try
        {
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p) != 0) return null;
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        }
        catch { return null; }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid rfid, uint flags, IntPtr token, out IntPtr path);
}
