using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Quai.Core;
using Quai.Native;

namespace Quai.Services;

public enum OpKind { Copy, Move, Recycle, Delete }
public enum JobState { Queued, Running, Paused, Done, Failed, Canceled }
public enum ConflictChoice { Replace, Skip, KeepBoth, Cancel }

/// <summary>Details of a name conflict, presented to the user.</summary>
public sealed record ConflictInfo(string Source, string Dest, bool IsDir, long SourceSize, long DestSize, DateTime SourceDate, DateTime DestDate);

public sealed record ConflictAnswer(ConflictChoice Choice, bool ApplyToAll);

/// <summary>A queued file operation (copy, move, Recycle Bin, delete).</summary>
public sealed class OperationJob
{
    public OpKind Kind { get; }
    public IReadOnlyList<string> Sources { get; }
    public string DestDir { get; }
    public string Title { get; set; } = "";

    public JobState State { get; internal set; } = JobState.Queued;
    public string Current { get; internal set; } = "";
    public long TotalBytes { get; internal set; }
    public long DoneBytes;
    public int TotalItems { get; internal set; }
    public int DoneItems;
    public List<string> Errors { get; } = new();
    /// <summary>Items the Recycle Bin could not take (offer permanent deletion).</summary>
    public List<string> RecycleFailures { get; } = new();
    /// <summary>Change history (for Undo): (from, to) — empty "to" = item created by copy, to be removed.</summary>
    public List<(string From, string To)> Moved { get; } = new();
    public List<string> CopiedTo { get; } = new();
    public DateTime Started { get; internal set; }
    /// <summary>Compare a SHA-256 of source and copy before the copy is accepted (and before a move deletes the original).</summary>
    public bool Verify { get; set; }
    /// <summary>Resuming after an interruption: identical files are skipped, differing ones replaced, vanished sources ignored.</summary>
    public bool ResumeMode { get; set; }
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public Func<ConflictInfo, Task<ConflictAnswer>>? ResolveConflict { get; set; }
    public event Action<OperationJob>? Finished;

    internal readonly CancellationTokenSource Cts = new();
    internal readonly ManualResetEventSlim PauseGate = new(true);
    internal ConflictAnswer? Remembered;

    public CancellationToken Token => Cts.Token;
    public bool IsFinished => State is JobState.Done or JobState.Failed or JobState.Canceled;

    public double Progress
    {
        get
        {
            if (TotalBytes > 0) return Math.Min(1, (double)Interlocked.Read(ref DoneBytes) / TotalBytes);
            if (TotalItems > 0) return Math.Min(1, (double)DoneItems / TotalItems);
            return State == JobState.Done ? 1 : 0;
        }
    }

    public double BytesPerSecond
    {
        get
        {
            double s = (DateTime.UtcNow - Started).TotalSeconds;
            return s > 0.5 ? Interlocked.Read(ref DoneBytes) / s : 0;
        }
    }

    /// <summary>Estimated seconds left, or -1 when unknown (not enough data yet, or an operation without byte counts).</summary>
    public double EtaSeconds
    {
        get
        {
            double bps = BytesPerSecond;
            if (TotalBytes <= 0 || bps <= 0) return -1;
            long left = TotalBytes - Interlocked.Read(ref DoneBytes);
            return left <= 0 ? 0 : left / bps;
        }
    }

    public OperationJob(OpKind kind, IEnumerable<string> sources, string destDir = "")
    {
        Kind = kind;
        Sources = sources.ToList();
        DestDir = destDir;
        Title = kind switch
        {
            OpKind.Copy => Tr("Copy"),
            OpKind.Move => Tr("Move"),
            OpKind.Recycle => Tr("Moving to Recycle Bin"),
            _ => Tr("Delete"),
        };
    }

    public void Pause() { if (State == JobState.Running) { PauseGate.Reset(); State = JobState.Paused; } }
    public void Resume() { if (State == JobState.Paused) { State = JobState.Running; PauseGate.Set(); } }
    public void Cancel() { Cts.Cancel(); PauseGate.Set(); }

    internal void RaiseFinished() => Finished?.Invoke(this);
}

/// <summary>Operation queue: one operation runs at a time, never on the UI thread.</summary>
public sealed class OperationQueue
{
    public ObservableCollection<OperationJob> Jobs { get; } = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    public QueueJournal Journal { get; }

    public OperationQueue(QueueJournal? journal = null) { Journal = journal ?? new QueueJournal(); }

    public void Enqueue(OperationJob job)
    {
        Journal.Add(new JournalEntry(job.Id, job.Kind.ToString(), job.Sources.ToList(), job.DestDir));
        Jobs.Add(job);
        _ = Task.Run(async () =>
        {
            await _gate.WaitAsync();
            try
            {
                if (job.Token.IsCancellationRequested) job.State = JobState.Canceled;
                else FileOperations.Run(job);
            }
            finally
            {
                // A job that ended (done, failed or canceled) is no longer "interrupted".
                Journal.Remove(job.Id);
                _gate.Release();
                Application.Current?.Dispatcher.BeginInvoke(job.RaiseFinished);
            }
        });
    }
}

/// <summary>The engine: copy with progress, move, Recycle Bin, delete. No dependency on the UI whatsoever.</summary>
public static class FileOperations
{
    public static void Run(OperationJob job)
    {
        job.State = JobState.Running;
        job.Started = DateTime.UtcNow;
        try
        {
            switch (job.Kind)
            {
                case OpKind.Recycle: Recycle(job); break;
                case OpKind.Delete: DeletePermanent(job); break;
                default: CopyOrMove(job); break;
            }
            job.State = job.Errors.Count == 0 && job.RecycleFailures.Count == 0 ? JobState.Done : JobState.Failed;
        }
        catch (OperationCanceledException) { job.State = JobState.Canceled; }
        catch (Exception ex) { job.Errors.Add(ex.Message); job.State = JobState.Failed; }
    }

    // ------------------------------------------------------------------------------------------------
    //  Copy and move
    // ------------------------------------------------------------------------------------------------

    private static void CopyOrMove(OperationJob job)
    {
        bool move = job.Kind == OpKind.Move;
        Directory.CreateDirectory(job.DestDir);

        job.Current = Tr("Analyzing…");
        long bytes = 0; int items = 0;
        foreach (var s in job.Sources)
        {
            job.Token.ThrowIfCancellationRequested();
            Scan(s, ref bytes, ref items, job.Token);
        }
        bool needBytes = !move || job.Sources.Any(s => !PathUtil.SameVolume(s, job.DestDir));
        job.TotalBytes = needBytes ? bytes : 0;
        job.TotalItems = items;

        foreach (var src in job.Sources)
        {
            job.Token.ThrowIfCancellationRequested();
            if (job.ResumeMode && !PathUtil.Exists(src)) { job.DoneItems++; continue; } // already handled before the interruption
            try { Process(job, src, job.DestDir, move); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { job.Errors.Add($"{System.IO.Path.GetFileName(src)} : {Describe(ex)}"); }
        }
    }

    private static void Scan(string path, ref long bytes, ref int items, CancellationToken ct)
    {
        try
        {
            if (Directory.Exists(path))
            {
                items++;
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0) return;
                foreach (var e in new DirectoryInfo(PathUtil.ToLong(path)).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }))
                {
                    ct.ThrowIfCancellationRequested();
                    if (e is FileInfo fi) { bytes += fi.Length; items++; }
                    else Scan(e.FullName, ref bytes, ref items, ct);
                }
            }
            else if (File.Exists(path)) { bytes += new FileInfo(PathUtil.ToLong(path)).Length; items++; }
        }
        catch (OperationCanceledException) { throw; }
        catch { /* unreadable: the error will be reported when copying */ }
    }

    private static string Describe(Exception ex) => ex switch
    {
        UnauthorizedAccessException => Tr("access denied"),
        PathTooLongException => Tr("path too long"),
        DirectoryNotFoundException or FileNotFoundException => Tr("not found"),
        IOException io when io.HResult == unchecked((int)0x80070070) => Tr("not enough disk space"),
        IOException io when io.HResult == unchecked((int)0x80070020) => Tr("file in use by another program"),
        _ => ex.Message,
    };

    private static void Process(OperationJob job, string src, string destDir, bool move)
    {
        job.Token.ThrowIfCancellationRequested();
        WaitIfPaused(job);
        string name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(src));
        string dest = System.IO.Path.Combine(destDir, name);
        bool isDir = Directory.Exists(src);
        if (!isDir && !File.Exists(src)) throw new FileNotFoundException(src);
        job.Current = name;

        bool samePlace = string.Equals(System.IO.Path.TrimEndingDirectorySeparator(src), System.IO.Path.TrimEndingDirectorySeparator(dest), StringComparison.OrdinalIgnoreCase);
        if (isDir)
        {
            if (PathUtil.IsSubPath(src, dest) || samePlace && move) { if (samePlace) return; throw new IOException(Tr("cannot copy a folder into itself")); }
            if (samePlace)
            {
                // copy into the same folder: "name - Copy"
                dest = System.IO.Path.Combine(destDir, PathUtil.UniqueName(destDir, name, true, Tr(" - Copy")));
            }
            bool sameVol = PathUtil.SameVolume(src, dest);
            if (move && sameVol && !PathUtil.Exists(dest))
            {
                Directory.Move(PathUtil.ToLong(src), PathUtil.ToLong(dest));
                job.Moved.Add((src, dest));
                job.DoneItems += 1;
                return;
            }
            if (File.Exists(dest)) throw new IOException(Tr("a file already has this name"));
            bool created = !Directory.Exists(dest);
            Directory.CreateDirectory(PathUtil.ToLong(dest));
            if (created) CopyDirAttributes(src, dest);
            if (!move && created) job.CopiedTo.Add(dest);
            job.DoneItems += 1;
            bool allOk = true;
            var reparse = (File.GetAttributes(src) & FileAttributes.ReparsePoint) != 0;
            if (!reparse)
            {
                foreach (var child in Directory.EnumerateFileSystemEntries(PathUtil.ToLong(src)).ToList())
                {
                    int before = job.Errors.Count;
                    try { Process(job, child, dest, move); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { job.Errors.Add($"{System.IO.Path.GetFileName(child)} : {Describe(ex)}"); }
                    if (job.Errors.Count != before) allOk = false;
                }
            }
            if (move && allOk && !Directory.EnumerateFileSystemEntries(PathUtil.ToLong(src)).Any())
            {
                try { Directory.Delete(PathUtil.ToLong(src)); } catch { }
            }
            return;
        }

        // ----- fichier -----
        if (samePlace)
        {
            if (move) { job.DoneItems++; return; }
            dest = System.IO.Path.Combine(destDir, PathUtil.UniqueName(destDir, name, false, Tr(" - Copy")));
        }
        bool overwrite = false;
        if (PathUtil.Exists(dest))
        {
            if (Directory.Exists(dest)) throw new IOException(Tr("a folder already has this name"));
            var answer = job.ResumeMode ? ResumeAnswer(src, dest) : Resolve(job, src, dest);
            switch (answer.Choice)
            {
                case ConflictChoice.Cancel: throw new OperationCanceledException();
                case ConflictChoice.Skip:
                    Interlocked.Add(ref job.DoneBytes, SafeLength(src));
                    job.DoneItems++;
                    return;
                case ConflictChoice.KeepBoth:
                    dest = System.IO.Path.Combine(destDir, PathUtil.UniqueName(destDir, name, false));
                    break;
                default: overwrite = true; break;
            }
        }

        if (move && PathUtil.SameVolume(src, dest))
        {
            File.Move(PathUtil.ToLong(src), PathUtil.ToLong(dest), overwrite);
            job.Moved.Add((src, dest));
            Interlocked.Add(ref job.DoneBytes, 0);
            job.DoneItems++;
            return;
        }

        CopyFile(job, src, dest, overwrite);
        job.DoneItems++;
        if (move)
        {
            try { File.SetAttributes(PathUtil.ToLong(src), FileAttributes.Normal); File.Delete(PathUtil.ToLong(src)); job.Moved.Add((src, dest)); }
            catch (Exception ex) { job.Errors.Add(Tr("{0}: copied, but the original could not be deleted ({1})", name, Describe(ex))); }
        }
        else job.CopiedTo.Add(dest);
    }

    private static long SafeLength(string p) { try { return new FileInfo(PathUtil.ToLong(p)).Length; } catch { return 0; } }

    private static void CopyDirAttributes(string src, string dest)
    {
        try
        {
            var a = File.GetAttributes(src) & ~FileAttributes.ReparsePoint;
            File.SetAttributes(PathUtil.ToLong(dest), a);
            Directory.SetCreationTime(PathUtil.ToLong(dest), Directory.GetCreationTime(src));
        }
        catch { }
    }

    /// <summary>After an interruption: a destination with the same size and date is a finished copy; anything else is a partial file to redo.</summary>
    private static ConflictAnswer ResumeAnswer(string src, string dest)
    {
        try
        {
            FileInfo s = new(PathUtil.ToLong(src)), d = new(PathUtil.ToLong(dest));
            bool same = s.Length == d.Length && Math.Abs((s.LastWriteTimeUtc - d.LastWriteTimeUtc).TotalSeconds) < 2;
            return new ConflictAnswer(same ? ConflictChoice.Skip : ConflictChoice.Replace, false);
        }
        catch { return new ConflictAnswer(ConflictChoice.Replace, false); }
    }

    /// <summary>SHA-256 of both files must match. Checked before a replaced file is swapped in and before a move deletes its source.</summary>
    internal static bool SameContent(OperationJob job, string a, string b)
    {
        using var sa = new FileStream(PathUtil.ToLong(a), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
        using var sb = new FileStream(PathUtil.ToLong(b), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
        if (sa.Length != sb.Length) return false;
        using var ha = System.Security.Cryptography.SHA256.Create();
        using var hb = System.Security.Cryptography.SHA256.Create();
        var ba = new byte[1 << 20]; var bb = new byte[1 << 20];
        long total = sa.Length, done = 0;
        while (done < total)
        {
            job.Token.ThrowIfCancellationRequested();
            WaitIfPaused(job);
            int na = sa.Read(ba, 0, ba.Length), nb = sb.Read(bb, 0, bb.Length);
            if (na != nb) return false;
            if (na == 0) break;
            ha.TransformBlock(ba, 0, na, null, 0); hb.TransformBlock(bb, 0, nb, null, 0);
            done += na;
        }
        ha.TransformFinalBlock(Array.Empty<byte>(), 0, 0); hb.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return ha.Hash!.AsSpan().SequenceEqual(hb.Hash!);
    }

    private static ConflictAnswer Resolve(OperationJob job, string src, string dest)
    {
        if (job.Remembered != null) return job.Remembered;
        if (job.ResolveConflict == null) return new ConflictAnswer(ConflictChoice.KeepBoth, false);
        FileInfo s = new(PathUtil.ToLong(src)), d = new(PathUtil.ToLong(dest));
        var info = new ConflictInfo(src, dest, false, s.Length, d.Length, s.LastWriteTime, d.LastWriteTime);
        bool wasPaused = job.State == JobState.Paused;
        var answer = job.ResolveConflict(info).GetAwaiter().GetResult();
        if (answer.ApplyToAll) job.Remembered = answer;
        return answer;
    }

    private static void WaitIfPaused(OperationJob job)
    {
        while (!job.PauseGate.Wait(100))
            if (job.Token.IsCancellationRequested) throw new OperationCanceledException();
        job.Token.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Copies a file with CopyFileEx (progress, cancellation, pause). If the destination file exists (replacement),
    /// it is first written to a temporary file and then swapped in: a failure never destroys the original.
    /// </summary>
    public static void CopyFile(OperationJob job, string src, string dest, bool overwrite)
    {
        string target = overwrite ? dest + ".quai-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp" : dest;
        long last = 0;
        int cancel = 0;
        NativeMethods.CopyProgressRoutine cb = (total, transferred, _, _, _, _, _, _, _) =>
        {
            Interlocked.Add(ref job.DoneBytes, transferred - last);
            last = transferred;
            while (!job.PauseGate.Wait(100))
                if (job.Token.IsCancellationRequested) return NativeMethods.PROGRESS_CANCEL;
            return job.Token.IsCancellationRequested ? NativeMethods.PROGRESS_CANCEL : NativeMethods.PROGRESS_CONTINUE;
        };
        bool ok = NativeMethods.CopyFileExW(PathUtil.ToLong(src), PathUtil.ToLong(target), cb, IntPtr.Zero, ref cancel,
            NativeMethods.COPY_FILE_FAIL_IF_EXISTS | NativeMethods.COPY_FILE_ALLOW_DECRYPTED_DESTINATION);
        if (!ok)
        {
            int err = Marshal.GetLastWin32Error();
            Interlocked.Add(ref job.DoneBytes, -last);
            TryDelete(target);
            if (err == 1235) throw new OperationCanceledException();
            throw new IOException(new System.ComponentModel.Win32Exception(err).Message, unchecked((int)(0x80070000u | (uint)err)));
        }
        if (job.Verify)
        {
            string prev = job.Current;
            job.Current = Tr("Verifying {0}…", System.IO.Path.GetFileName(src));
            bool same;
            try { same = SameContent(job, src, target); }
            catch (OperationCanceledException) { TryDelete(target); throw; }
            finally { job.Current = prev; }
            if (!same) { TryDelete(target); throw new IOException(Tr("the copy differs from the original (verification failed)")); }
        }
        if (overwrite)
        {
            try
            {
                try { File.SetAttributes(PathUtil.ToLong(dest), FileAttributes.Normal); } catch { }
                File.Move(PathUtil.ToLong(target), PathUtil.ToLong(dest), true);
            }
            catch { TryDelete(target); throw; }
        }
    }

    private static void TryDelete(string p) { try { File.Delete(PathUtil.ToLong(p)); } catch { } }

    // ------------------------------------------------------------------------------------------------
    //  Recycle Bin and permanent deletion
    // ------------------------------------------------------------------------------------------------

    private static void Recycle(OperationJob job)
    {
        job.TotalItems = job.Sources.Count;
        const int chunk = 100;
        for (int i = 0; i < job.Sources.Count; i += chunk)
        {
            job.Token.ThrowIfCancellationRequested();
            WaitIfPaused(job);
            var part = job.Sources.Skip(i).Take(chunk).ToList();
            job.Current = System.IO.Path.GetFileName(part[0]);
            var op = new NativeMethods.SHFILEOPSTRUCT
            {
                wFunc = NativeMethods.FO_DELETE,
                pFrom = string.Join('\0', part) + '\0',
                fFlags = (ushort)(NativeMethods.FOF_ALLOWUNDO | NativeMethods.FOF_NOCONFIRMATION | NativeMethods.FOF_NOERRORUI | NativeMethods.FOF_SILENT),
            };
            int rc = NativeMethods.SHFileOperationW(ref op);
            foreach (var p in part)
            {
                if (PathUtil.Exists(p)) job.RecycleFailures.Add(p);
            }
            job.DoneItems += part.Count;
            if (rc != 0 && !part.Any(PathUtil.Exists)) { /* error code with no visible effect: trust the existence of the files */ }
        }
    }

    private static void DeletePermanent(OperationJob job)
    {
        job.TotalItems = job.Sources.Count;
        foreach (var p in job.Sources)
        {
            job.Token.ThrowIfCancellationRequested();
            WaitIfPaused(job);
            job.Current = System.IO.Path.GetFileName(p);
            try { DeleteTree(p, job.Token); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { job.Errors.Add($"{System.IO.Path.GetFileName(p)} : {Describe(ex)}"); }
            job.DoneItems++;
        }
    }

    /// <summary>Moves items to the Recycle Bin right now (used by "undo"). Returns those that could not be moved.</summary>
    public static List<string> RecycleNow(IReadOnlyList<string> paths)
    {
        var failed = new List<string>();
        if (paths.Count == 0) return failed;
        var op = new NativeMethods.SHFILEOPSTRUCT
        {
            wFunc = NativeMethods.FO_DELETE,
            pFrom = string.Join('\0', paths) + '\0',
            fFlags = (ushort)(NativeMethods.FOF_ALLOWUNDO | NativeMethods.FOF_NOCONFIRMATION | NativeMethods.FOF_NOERRORUI | NativeMethods.FOF_SILENT),
        };
        NativeMethods.SHFileOperationW(ref op);
        foreach (var p in paths) if (PathUtil.Exists(p)) failed.Add(p);
        return failed;
    }

    public static void DeleteTree(string path, CancellationToken ct = default)
    {
        string lp = PathUtil.ToLong(path);
        if (Directory.Exists(lp))
        {
            var attrs = File.GetAttributes(lp);
            if ((attrs & FileAttributes.ReparsePoint) == 0)
            {
                foreach (var child in Directory.EnumerateFileSystemEntries(lp).ToList())
                {
                    ct.ThrowIfCancellationRequested();
                    DeleteTree(child, ct);
                }
            }
            try { File.SetAttributes(lp, FileAttributes.Normal); } catch { }
            Directory.Delete(lp, false);
        }
        else if (File.Exists(lp))
        {
            try { File.SetAttributes(lp, FileAttributes.Normal); } catch { }
            File.Delete(lp);
        }
    }

    // ------------------------------------------------------------------------------------------------
    //  Immediate operations (rename, create)
    // ------------------------------------------------------------------------------------------------

    /// <summary>Renames in place. Returns an error message, or null on success.</summary>
    public static string? Rename(string fullPath, string newName)
    {
        string? err = PathUtil.ValidateName(newName);
        if (err != null) return err;
        string dir = System.IO.Path.GetDirectoryName(fullPath) ?? "";
        string target = System.IO.Path.Combine(dir, newName);
        bool caseOnly = string.Equals(fullPath, target, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && PathUtil.Exists(target)) return Tr("An item named “{0}” already exists here.", newName);
        try
        {
            if (Directory.Exists(fullPath)) Directory.Move(PathUtil.ToLong(fullPath), PathUtil.ToLong(target));
            else File.Move(PathUtil.ToLong(fullPath), PathUtil.ToLong(target));
            return null;
        }
        catch (Exception ex) { return Describe(ex); }
    }

    public static string? CreateFolder(string dir, out string name)
    {
        name = PathUtil.UniqueName(dir, Tr("New folder"), true);
        try { Directory.CreateDirectory(PathUtil.ToLong(System.IO.Path.Combine(dir, name))); return null; }
        catch (Exception ex) { return Describe(ex); }
    }

    public static string? CreateFile(string dir, out string name, string? baseName = null)
    {
        name = PathUtil.UniqueName(dir, baseName ?? Tr("New text document.txt"), false);
        try { using (File.Create(PathUtil.ToLong(System.IO.Path.Combine(dir, name)))) { } return null; }
        catch (Exception ex) { return Describe(ex); }
    }
}
