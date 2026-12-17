using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Enumeration;
using System.Threading;
using System.Threading.Tasks;

namespace Quai.Core;

/// <summary>Énumération d'un dossier hors du thread d'interface, par lots, annulable.</summary>
public static class FolderReader
{
    public const string ThisPc = "::thispc";

    /// <summary>Taille du premier lot publié si la lecture traîne.</summary>
    public const int FirstBatch = 400;

    /// <summary>
    /// Lit le dossier. Si la lecture dépasse ~35 ms, un premier lot (non trié) est publié aussitôt avec <c>final = false</c>,
    /// puis la liste complète, triée, avec <c>final = true</c>. Lève les exceptions d'accès au dossier.
    /// </summary>
    public static Task ReadAsync(string path, bool showHidden, string sortColumn, bool descending,
        CancellationToken ct, Action<IReadOnlyList<FileItem>, bool> post)
        => Task.Run(() => Read(path, showHidden, sortColumn, descending, ct, post), ct);

    public static void Read(string path, bool showHidden, string sortColumn, bool descending,
        CancellationToken ct, Action<IReadOnlyList<FileItem>, bool> post)
    {
        if (path == ThisPc) { post(ReadDrives(), true); return; }

        var list = new List<FileItem>(256);
        var clock = Stopwatch.StartNew();
        bool partialSent = false;
        string dir = path;

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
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
                DriveType.Fixed => "Disque local",
                DriveType.Removable => "Disque amovible",
                DriveType.Network => "Lecteur réseau",
                DriveType.CDRom => "Lecteur de disque",
                _ => "Lecteur",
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
