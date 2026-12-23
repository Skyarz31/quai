using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// Making and opening ZIP files as operations of the queue: progress, pause, cancel. Canceled or failed, nothing half done is left: the archive
/// is written under a temporary name, and the folder of an extraction, which is always a new one, is removed.
/// </summary>
public static class ArchiveJobs
{
    public static OperationJob Zip(IReadOnlyList<string> paths, string destDir) => new(OpKind.Zip, paths, destDir)
    {
        Work = job =>
        {
            Measure(job, paths);
            job.Made = ShellExtras.Zip(paths, destDir, job.LeftOut, job);
        },
    };

    private static void Measure(OperationJob job, IReadOnlyList<string> paths)
    {
        job.Current = Tr("Analyzing…");
        long bytes = 0; int items = 0;
        foreach (var p in paths) FileOperations.Scan(p, job.Token, (n, size) => { System.Threading.Interlocked.Add(ref items, n); System.Threading.Interlocked.Add(ref bytes, size); });
        job.TotalItems = items; job.TotalBytes = bytes;
    }

    /// <summary>Adds items to an archive that exists. They stay where they are too, and nothing of the archive is replaced: a name already taken gets a number.</summary>
    /// <param name="where">The archive, or a folder in it ("C:\\a.zip\\photos").</param>
    public static OperationJob Add(IReadOnlyList<string> paths, string where)
    {
        string zip = where, inner = "";
        if (!File.Exists(PathUtil.ToLong(where)) && !ZipFolder.Split(where, out zip, out inner)) throw new FileNotFoundException();
        // the archive is among what it uses: an extraction of it asked for before must end first
        return new(OpKind.Zip, paths.Append(zip), Path.GetDirectoryName(zip)!)
        {
            Title = Tr("Adding to {0}", Path.GetFileName(zip)), NotAgain = true,
            Work = job => { Measure(job, paths); ZipAppend.Run(zip, inner, paths, job.LeftOut, job); },
        };
    }

    /// <param name="sources">One archive, to take everything out; or items of one same folder of an archive ("C:\\a.zip\\photos\\1.jpg").</param>
    public static OperationJob Extract(IReadOnlyList<string> sources)
    {
        bool all = File.Exists(PathUtil.ToLong(sources[0]));
        string zip = sources[0], inner = "";
        if (!all)
        {
            if (!ZipFolder.Split(sources[0], out zip, out inner)) throw new FileNotFoundException();
            inner = Path.GetDirectoryName(inner) ?? "";
        }
        var names = all ? null : sources.Select(s => Path.GetFileName(s)).ToList();
        return new(OpKind.Extract, sources, Path.GetDirectoryName(zip)!)
        {
            Work = job =>
            {
                string dir = job.DestDir, target = Path.Combine(dir, PathUtil.UniqueName(dir, Path.GetFileNameWithoutExtension(zip), true));
                job.Writing?.Invoke(target, true);
                bool whole = false;
                try
                {
                    if (ShellExtras.ExtractSome(zip, inner, names, target, job.LeftOut, job) == 0 && (job.LeftOut.Count > 0 || !all)) throw new InvalidDataException(Tr("the archive is damaged or protected by a password"));
                    job.Made = target;
                    whole = true;
                }
                finally
                {
                    if (!whole) try { FileOperations.DeleteTree(target); } catch { }
                    job.Writing?.Invoke(target, false);
                }
            },
        };
    }
}
