using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Enumeration;
using System.Threading;
using System.Threading.Tasks;

namespace Wander.Core;

/// <summary>Enumerates a folder off the UI thread, in batches, cancellable.</summary>
public static class FolderReader
{
    public const string ThisPc = "::thispc";
    /// <summary>The Recycle Bin, shown inside Wander (never handed to the Windows Explorer).</summary>
    public const string RecycleBin = "::recyclebin";
    /// <summary>Computers of the network.</summary>
    public const string Network = "::network";

    /// <summary>"\\server" alone (no share): the shared folders of that computer.</summary>
    public static bool IsServer(string path)
    {
        if (path.Length < 3 || !path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith(@"\\?\", StringComparison.Ordinal)) return false;
        return path.IndexOf('\\', 2) < 0 || path.IndexOf('\\', 2) == path.Length - 1;
    }

    /// <summary>A place that is not a real folder on disk: This PC, the Recycle Bin, the Network, a computer's shares, the inside of a ZIP file.</summary>
    public static bool IsVirtual(string path) => path == ThisPc || path == RecycleBin || path == Network || IsServer(path) || Wander.Services.ZipFolder.Is(path);

    /// <summary>Size of the first batch published if reading drags on.</summary>
    public const int FirstBatch = 400;

    /// <summary>
    /// Reads the folder. If reading takes more than ~35 ms, a first (unsorted) batch is published right away with <c>final = false</c>,
    /// then the complete sorted list with <c>final = true</c>. Throws the folder access exceptions.
    /// </summary>
    public static Task ReadAsync(string path, bool showHidden, string sortColumn, bool descending,
        CancellationToken ct, Action<IReadOnlyList<FileItem>, bool> post)
        => Task.Run(() => Read(path, showHidden, sortColumn, descending, ct, post), ct);

    public static void Read(string path, bool showHidden, string sortColumn, bool descending,
        CancellationToken ct, Action<IReadOnlyList<FileItem>, bool> post)
    {
        if (path == ThisPc) { post(ReadDrives(), true); return; }
        if (IsVirtual(path))
        {
            if (path == Network) post(NetworkBrowser.MappedDrives(), false);   // mapped drives at once, computers when discovery answers
            List<FileItem> v = path == RecycleBin ? RecycleBinStore.List()
                : path == Network ? NetworkBrowser.ListComputers(ct)
                : Wander.Services.ZipFolder.Is(path) ? Wander.Services.ZipFolder.List(path, ct)
                : NetworkBrowser.ListShares(path);
            ct.ThrowIfCancellationRequested();
            Sorting.Sort(v, sortColumn, descending);
            post(v, true);
            return;
        }

        var list = new List<FileItem>(256);
        var clock = Stopwatch.StartNew();
        bool partialSent = false;
        string dir = path;

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = false,      // a folder Windows refuses to open is said to be refused, not empty
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
            AttributesToSkip = 0,
            BufferSize = 64 * 1024,
        };

        var en = new FileSystemEnumerable<FileItem>(PathUtil.ToLong(path), (ref FileSystemEntry e) =>
        {
            var item = new FileItem(dir, e.FileName.ToString(), e.IsDirectory)
            {
                Attributes = e.Attributes,
            };
            item.Size = e.IsDirectory ? -1 : e.Length;
            item.Modified = e.LastWriteTimeUtc.LocalDateTime;
            item.Created = e.CreationTimeUtc.LocalDateTime;
            return item;
        }, options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => showHidden || (e.Attributes & FileAttributes.Hidden) == 0,
        };

        foreach (var item in en)
        {
            ct.ThrowIfCancellationRequested();
            list.Add(item);
            if (!partialSent && list.Count >= FirstBatch && clock.ElapsedMilliseconds > 35)
            {
                partialSent = true;
                post(list.GetRange(0, list.Count), false);
            }
        }
        ct.ThrowIfCancellationRequested();
        Sorting.Sort(list, sortColumn, descending);
        ct.ThrowIfCancellationRequested();
        post(list, true);
    }

    public static List<FileItem> ReadDrives()
    {
        var res = new List<FileItem>();
        foreach (var d in DriveInfo.GetDrives())
        {
            string root = d.Name;
            string label = root.TrimEnd('\\');
            string type = d.DriveType switch
            {
                DriveType.Fixed => Tr("Local disk"),
                DriveType.Removable => Tr("Removable disk"),
                DriveType.Network => Tr("Network drive"),
                DriveType.CDRom => Tr("Disc drive"),
                _ => Tr("Drive"),
            };
            long total = -1, free = -1;
            try
            {
                if (d.DriveType != DriveType.Network && d.IsReady)
                {
                    total = d.TotalSize; free = d.AvailableFreeSpace;
                    string v = d.VolumeLabel;
                    label = (string.IsNullOrEmpty(v) ? type : v) + " (" + label + ")";
                }
                else if (d.DriveType == DriveType.Network) label = type + " (" + label + ")";
            }
            catch { }
            res.Add(new FileItem(root, label, true) { IsDrive = true, Path2 = root, Size = total, Free = free, TypeOverride = type });
        }
        return res;
    }
}
