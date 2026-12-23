using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Wander.Core;
using IComData = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Wander.Services;

/// <summary>
/// Files dragged from a program that has them but not on the disk: a message or an attachment of Outlook, a picture of a web page. They are written
/// to a temporary folder, then copied like any other file (names already taken, undo), and that folder is removed.
/// </summary>
internal static class VirtualDrop
{
    private const string Descriptor = "FileGroupDescriptorW", Contents = "FileContents";
    internal static string Root => Path.Combine(Path.GetTempPath(), "Wander", "drops");

    public static bool Has(System.Windows.IDataObject data)
    {
        try { return data.GetDataPresent(System.Windows.DataFormats.FileDrop) ? IsLater(data) : data.GetDataPresent(Descriptor); } catch (COMException) { return false; }
    }

    // ---------------------------------------------------------------------------------- files that are only downloaded once dropped

    /// <summary>
    /// An attachment dragged from a web mail: the browser announces a file but has none yet. It downloads it when asked after the drop, and only by a
    /// program that says it can wait (IDataObjectAsyncCapability), as the Windows explorer does.
    /// </summary>
    public static bool IsLater(System.Windows.IDataObject data)
    {
        try
        {
            if (!data.GetDataPresent(System.Windows.DataFormats.FileDrop) || Files(data) != null) return false;
            return Source(data) is IAsyncCapability a && a.GetAsyncMode(out bool can) == 0 && can;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { return false; }
    }

    /// <summary>The paths of files already on the disk, or null. A browser that has not downloaded its file yet answers with an error.</summary>
    public static string[]? Files(System.Windows.IDataObject data)
    {
        try { return data.GetData(System.Windows.DataFormats.FileDrop) is string[] { Length: > 0 } paths ? paths : null; }
        catch (COMException) { return null; }
    }

    /// <summary>
    /// Starts at once (the drop is still being answered), waits for the browser away from the window, and gives copies of its files, in a folder of ours
    /// like the other files of this class.
    /// </summary>
    public static System.Threading.Tasks.Task<List<string>> SaveLater(System.Windows.IDataObject data)
    {
        object source = Source(data) ?? throw new InvalidCastException();
        ((IAsyncCapability)source).StartOperation(IntPtr.Zero);
        var iid = typeof(IComData).GUID;
        Marshal.ThrowExceptionForHR(CoMarshalInterThreadInterfaceInStream(ref iid, source, out IntPtr parcel));
        return System.Threading.Tasks.Task.Run(() =>
        {
            Marshal.ThrowExceptionForHR(CoGetInterfaceAndReleaseStream(parcel, ref iid, out IntPtr p));
            object here;
            try { here = Marshal.GetUniqueObjectForIUnknown(p); } finally { Marshal.Release(p); }
            string dir = Path.Combine(Root, Guid.NewGuid().ToString("N")[..12]);
            int result = unchecked((int)0x80004005);
            try
            {
                var f = new FORMATETC { cfFormat = 15 /* CF_HDROP */, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL };
                ((IComData)here).GetData(ref f, out var m);        // the browser downloads during this call
                var files = new List<string>();
                try
                {
                    uint n = DragQueryFileW(m.unionmember, 0xFFFFFFFF, null, 0);
                    for (uint i = 0; i < n; i++)
                    {
                        var name = new StringBuilder((int)DragQueryFileW(m.unionmember, i, null, 0) + 1);
                        DragQueryFileW(m.unionmember, i, name, (uint)name.Capacity);
                        files.Add(name.ToString());
                    }
                }
                finally { ReleaseStgMedium(ref m); }
                Directory.CreateDirectory(dir);
                foreach (var from in files)
                {
                    string to = Path.Combine(dir, PathUtil.UniqueName(dir, Path.GetFileName(from), false));
                    File.Copy(PathUtil.ToLong(from), PathUtil.ToLong(to));
                    if (!File.Exists(to + ":Zone.Identifier")) try { File.WriteAllText(to + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); } catch (IOException) { }
                }
                result = 0;
                return Directory.GetFileSystemEntries(dir).ToList();
            }
            catch { Forget(dir); throw; }
            finally
            {
                try { ((IAsyncCapability)here).EndOperation(result, IntPtr.Zero, result == 0 ? 1u /* copied */ : 0); } catch (COMException) { }
                Marshal.FinalReleaseComObject(here);
            }
        });
    }

    /// <summary>The object of the other program itself: WPF wraps it, and its wrapper only passes on the usual interface.</summary>
    private static object? Source(object? data)
    {
        for (int depth = 0; data != null && depth < 4; depth++)
        {
            if (Marshal.IsComObject(data)) return data;
            data = data.GetType().GetField("_innerData", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(data);
        }
        return null;
    }

    [ComImport, Guid("3D8B0590-F691-11D2-8EA9-006097DF5BD4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAsyncCapability
    {
        [PreserveSig] int SetAsyncMode([MarshalAs(UnmanagedType.Bool)] bool on);
        [PreserveSig] int GetAsyncMode([MarshalAs(UnmanagedType.Bool)] out bool on);
        void StartOperation(IntPtr reserved);
        [PreserveSig] int InOperation([MarshalAs(UnmanagedType.Bool)] out bool on);
        [PreserveSig] int EndOperation(int result, IntPtr reserved, uint effects);
    }

    [DllImport("ole32.dll")] private static extern int CoMarshalInterThreadInterfaceInStream(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] object o, out IntPtr stream);
    [DllImport("ole32.dll")] private static extern int CoGetInterfaceAndReleaseStream(IntPtr stream, ref Guid iid, out IntPtr o);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint DragQueryFileW(IntPtr drop, uint index, StringBuilder? name, uint size);

    // ---------------------------------------------------------------------------------- files given at once

    /// <summary>Writes the files. Only while the drop is being answered: after it, the other program has forgotten them.</summary>
    public static List<string> Save(System.Windows.IDataObject data)
    {
        if (data is not IComData com || data.GetData(Descriptor) is not MemoryStream list) return new();
        try { foreach (var old in Directory.Exists(Root) ? Directory.GetDirectories(Root) : Array.Empty<string>()) if (Directory.GetCreationTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) Forget(old); }     // left by a power cut
        catch (IOException) { }
        string dir = Path.Combine(Root, Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(dir);
        try
        {
            var names = Names(list.ToArray());
            for (int i = 0; i < names.Count; i++)
            {
                var (name, folder) = names[i];
                string to = Path.Combine(dir, name);
                if (folder) { Directory.CreateDirectory(to); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                if (PathUtil.Exists(to)) to = Path.Combine(Path.GetDirectoryName(to)!, PathUtil.UniqueName(Path.GetDirectoryName(to)!, Path.GetFileName(to), false));     // two messages with the same subject
                Write(com, i, to);
                // it comes from a message or a web page: Windows and Office keep their warnings
                try { File.WriteAllText(to + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); } catch (IOException) { }
            }
            return Directory.GetFileSystemEntries(dir).ToList();
        }
        catch { Forget(dir); throw; }
    }

    /// <summary>Whether these files are ours to remove once copied: the folder that holds them.</summary>
    public static string? FolderOf(IReadOnlyList<string> paths)
    {
        string? d = paths.Count > 0 ? Path.GetDirectoryName(paths[0]) : null;
        return d != null && string.Equals(Path.GetDirectoryName(d), Root, StringComparison.OrdinalIgnoreCase) ? d : null;
    }

    public static void Forget(string dir) { try { if (FolderOf(new[] { Path.Combine(dir, "x") }) != null) Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }

    /// <summary>FILEGROUPDESCRIPTORW: a count, then 592 bytes for each file. A name comes from another program: it may not leave the folder.</summary>
    internal static List<(string Name, bool Folder)> Names(byte[] d)
    {
        var l = new List<(string, bool)>();
        int n = d.Length < 4 ? 0 : BitConverter.ToInt32(d, 0);
        for (int i = 0; i < n && 4 + (i + 1) * 592 <= d.Length; i++)
        {
            int at = 4 + i * 592;
            string raw = Encoding.Unicode.GetString(d, at + 72, 520);
            int end = raw.IndexOf('\0');
            if (end >= 0) raw = raw[..end];
            var parts = raw.Split('\\', '/').Where(p => p.Length > 0 && p is not ("." or "..")).Select(ShellExtras.SafeName).ToArray();
            bool folder = (BitConverter.ToInt32(d, at) & 4) != 0 && (BitConverter.ToInt32(d, at + 36) & 0x10) != 0;
            l.Add((parts.Length == 0 ? "_" : Path.Combine(parts), folder));
        }
        return l;
    }

    private static void Write(IComData com, int index, string to)
    {
        var f = new FORMATETC { cfFormat = (short)System.Windows.DataFormats.GetDataFormat(Contents).Id, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = index, tymed = TYMED.TYMED_ISTREAM | TYMED.TYMED_HGLOBAL | TYMED.TYMED_ISTORAGE };
        com.GetData(ref f, out var m);
        try
        {
            if (m.tymed == TYMED.TYMED_ISTREAM)
            {
                var s = (IStream)Marshal.GetObjectForIUnknown(m.unionmember);
                IntPtr got = Marshal.AllocCoTaskMem(4);
                try
                {
                    using var file = new FileStream(to, FileMode.CreateNew);
                    var buffer = new byte[1 << 16];
                    try { s.Seek(0, 0, IntPtr.Zero); } catch (COMException) { }        // some cannot go back: they are at the start
                    for (int n; ; file.Write(buffer, 0, n)) { s.Read(buffer, buffer.Length, got); n = Marshal.ReadInt32(got); if (n <= 0) break; }
                }
                finally { Marshal.FreeCoTaskMem(got); Marshal.ReleaseComObject(s); }
            }
            else if (m.tymed == TYMED.TYMED_HGLOBAL)
            {
                var bytes = new byte[(long)GlobalSize(m.unionmember)];
                IntPtr p = GlobalLock(m.unionmember);
                try { Marshal.Copy(p, bytes, 0, bytes.Length); } finally { GlobalUnlock(m.unionmember); }
                File.WriteAllBytes(to, bytes);
            }
            else if (m.tymed == TYMED.TYMED_ISTORAGE)          // a message of Outlook (.msg)
            {
                var from = (IStorage)Marshal.GetObjectForIUnknown(m.unionmember);
                Marshal.ThrowExceptionForHR(StgCreateDocfile(to, 0x1012 /* CREATE | SHARE_EXCLUSIVE | READWRITE */, 0, out var file));
                try { from.CopyTo(0, IntPtr.Zero, IntPtr.Zero, file); file.Commit(0); }
                finally { Marshal.FinalReleaseComObject(file); Marshal.ReleaseComObject(from); }
            }
            else throw new IOException(Tr("This program does not give the content of its file."));
        }
        finally { ReleaseStgMedium(ref m); }
    }

    [ComImport, Guid("0000000b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStorage
    {
        void CreateStream(); void OpenStream(); void CreateStorage(); void OpenStorage();
        void CopyTo(int excluded, IntPtr iids, IntPtr names, IStorage to);
        void MoveElementTo();
        void Commit(int flags);
    }

    [DllImport("ole32.dll", CharSet = CharSet.Unicode)] private static extern int StgCreateDocfile(string name, uint mode, uint reserved, out IStorage storage);
    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM m);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(IntPtr h);
}
