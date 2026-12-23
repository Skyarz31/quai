using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// The Recycle Bin through Windows, for what <see cref="FastRecycle"/> leaves. Asked to "allow undo", Windows deletes for good, without a word,
/// an item that has no bin (network, USB stick, bin turned off, item larger than the bin). Here such an item is left where it is:
/// the caller sees that it still exists and asks the user. Two guards: what is known beforehand, then Windows' own answer for each item.
/// </summary>
internal static class ShellRecycle
{
    /// <summary>Moves what has a bin to the bin. What could not go there still exists afterwards.</summary>
    public static void Move(IReadOnlyList<string> paths)
    {
        var some = paths.Where(HasBin).ToList();
        if (some.Count == 0) return;
        var t = new Thread(() =>
        {
            if (Perform(some)) return;
            foreach (var p in some) if (PathUtil.Exists(p)) Perform(new[] { p });       // one of them stopped the others: each on its own
        }) { IsBackground = true, Name = "recycle" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
    }

    /// <summary>False when the item would surely be deleted for good.</summary>
    internal static bool HasBin(string path)
    {
        if (PathUtil.IsOdd(path)) return false;      // the shell would take "notes" for "notes."
        try
        {
            string full = Path.GetFullPath(path);
            var root = new StringBuilder(1024); var name = new StringBuilder(64);
            if (!GetVolumePathNameW(PathUtil.ToLong(full), root, root.Capacity)) return false;
            if (GetDriveTypeW(root.ToString()) != 3 /* DRIVE_FIXED */) return false;
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using var k = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer");
                if (k?.GetValue("NoRecycleFiles") is int and not 0) return false;
            }
            if (!GetVolumeNameForVolumeMountPointW(root.ToString(), name, name.Capacity)) return true;      // Windows will say
            string v = name.ToString();
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + v.Substring(v.IndexOf('{')).TrimEnd('\\'));
            if (key?.GetValue("NukeOnDelete") is int and not 0) return false;
            if (key?.GetValue("MaxCapacity") is int max && Size(full) > (long)(uint)max << 20) return false;
            return true;
        }
        catch { return true; }      // cannot be measured: Windows answers for each item
    }

    private static long Size(string path) => !Directory.Exists(path) ? new FileInfo(PathUtil.ToLong(path)).Length
        : (File.GetAttributes(PathUtil.ToLong(path)) & FileAttributes.ReparsePoint) != 0 ? 0
        : TreeWalk.Size(path, new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, BufferSize = 64 * 1024 }, default);

    /// <summary>False when the operation stopped before its end.</summary>
    private static bool Perform(IReadOnlyList<string> paths)
    {
        IFileOperation? op = null;
        try
        {
            op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"))!)!;
            // ALLOWUNDO, NOCONFIRMATION, NOERRORUI, SILENT, and RECYCLEONDELETE
            op.SetOperationFlags(0x40 | 0x10 | 0x400 | 0x4 | 0x80000);
            var guard = new Guard();
            int any = 0;
            foreach (var p in paths)
            {
                if (SHCreateItemFromParsingName(p, IntPtr.Zero, typeof(IShellItem).GUID, out var item) != 0) continue;       // still there afterwards: reported
                op.DeleteItem(item, guard); any++;
            }
            if (any == 0) return true;
            return op.PerformOperations() == 0 && op.GetAnyOperationsAborted(out bool stopped) == 0 && !stopped;
        }
        catch { return false; }
        finally { if (op != null) Marshal.FinalReleaseComObject(op); }
    }

    /// <summary>Windows says before each item whether it goes to the bin. If not, the answer is no.</summary>
    [ComVisible(true)]
    private sealed class Guard : IFileOperationProgressSink
    {
        public int PreDeleteItem(uint flags, IntPtr item) => (flags & 0x80 /* TSF_DELETE_RECYCLE_IF_POSSIBLE */) != 0 ? 0 : unchecked((int)0x80004004);
        public int StartOperations() => 0;
        public int FinishOperations(int hr) => 0;
        public int PreRenameItem(uint f, IntPtr i, IntPtr n) => 0;
        public int PostRenameItem(uint f, IntPtr i, IntPtr n, int hr, IntPtr c) => 0;
        public int PreMoveItem(uint f, IntPtr i, IntPtr d, IntPtr n) => 0;
        public int PostMoveItem(uint f, IntPtr i, IntPtr d, IntPtr n, int hr, IntPtr c) => 0;
        public int PreCopyItem(uint f, IntPtr i, IntPtr d, IntPtr n) => 0;
        public int PostCopyItem(uint f, IntPtr i, IntPtr d, IntPtr n, int hr, IntPtr c) => 0;
        public int PostDeleteItem(uint f, IntPtr i, int hr, IntPtr c) => 0;
        public int PreNewItem(uint f, IntPtr d, IntPtr n) => 0;
        public int PostNewItem(uint f, IntPtr d, IntPtr n, IntPtr t, uint a, int hr, IntPtr c) => 0;
        public int UpdateProgress(uint total, uint done) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem { }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int hr);
        [PreserveSig] int PreRenameItem(uint f, IntPtr i, IntPtr n);
        [PreserveSig] int PostRenameItem(uint f, IntPtr i, IntPtr n, int hr, IntPtr c);
        [PreserveSig] int PreMoveItem(uint f, IntPtr i, IntPtr d, IntPtr n);
        [PreserveSig] int PostMoveItem(uint f, IntPtr i, IntPtr d, IntPtr n, int hr, IntPtr c);
        [PreserveSig] int PreCopyItem(uint f, IntPtr i, IntPtr d, IntPtr n);
        [PreserveSig] int PostCopyItem(uint f, IntPtr i, IntPtr d, IntPtr n, int hr, IntPtr c);
        [PreserveSig] int PreDeleteItem(uint f, IntPtr i);
        [PreserveSig] int PostDeleteItem(uint f, IntPtr i, int hr, IntPtr c);
        [PreserveSig] int PreNewItem(uint f, IntPtr d, IntPtr n);
        [PreserveSig] int PostNewItem(uint f, IntPtr d, IntPtr n, IntPtr t, uint a, int hr, IntPtr c);
        [PreserveSig] int UpdateProgress(uint total, uint done);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }

    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(IFileOperationProgressSink sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage(IntPtr message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr props);
        void SetOwnerWindow(IntPtr owner);
        void ApplyPropertiesToItem(IShellItem item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IShellItem item, IntPtr name, IFileOperationProgressSink? sink);
        void RenameItems(IntPtr items, IntPtr name);
        void MoveItem(IShellItem item, IShellItem to, IntPtr name, IFileOperationProgressSink? sink);
        void MoveItems(IntPtr items, IShellItem to);
        void CopyItem(IShellItem item, IShellItem to, IntPtr name, IFileOperationProgressSink? sink);
        void CopyItems(IntPtr items, IShellItem to);
        void DeleteItem(IShellItem item, IFileOperationProgressSink? sink);
        void DeleteItems(IntPtr items);
        void NewItem(IShellItem to, uint attributes, IntPtr name, IntPtr template, IFileOperationProgressSink? sink);
        [PreserveSig] int PerformOperations();
        [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path, IntPtr bind, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IShellItem item);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GetDriveTypeW(string root);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool GetVolumePathNameW(string path, StringBuilder root, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool GetVolumeNameForVolumeMountPointW(string mount, StringBuilder name, int size);
}
