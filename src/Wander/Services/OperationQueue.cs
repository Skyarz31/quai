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
using Wander.Core;
using Wander.Native;

namespace Wander.Services;

public enum OpKind { Copy, Move, Recycle, Delete, Zip, Extract }
public enum JobState { Queued, Running, Paused, Done, Failed, Canceled }
/// <summary>For two folders, Replace means merging them. ReplaceOlder: only when the file to copy is the newer one, otherwise it is skipped.</summary>
public enum ConflictChoice { Replace, Skip, KeepBoth, Cancel, ReplaceOlder }

/// <summary>Details of a name conflict, presented to the user.</summary>
public sealed record ConflictInfo(string Source, string Dest, bool IsDir, long SourceSize, long DestSize, DateTime SourceDate, DateTime DestDate, bool DestIsDir = false);

/// <param name="ForFiles">Two folders to merge: what to do with every file they both have, chosen at once. Null: each one is asked.</param>
public sealed record ConflictAnswer(ConflictChoice Choice, bool ApplyToAll, ConflictChoice? ForFiles = null);

public enum NoteKind { Replaced, Skipped, KeptBoth, Link }
/// <summary>Something the user may want to know once the copy is over: what was replaced, skipped or given another name.</summary>
public sealed record JobNote(NoteKind Kind, string Source, string Dest);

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
    internal void AddError(string message) { lock (Gate) Errors.Add(message); }
    /// <summary>One entry per item that failed, with the reason and what to do (shown in the problem window).</summary>
    public List<Problem> Problems { get; } = new();
    /// <summary>Records why <paramref name="path"/> failed: a one-line error and a full diagnosis.</summary>
    internal void AddProblem(string path, Exception? ex, string? messageFormat = null)
    {
        var pr = FileProblem.Diagnose(path, ex);
        lock (Gate)
        {
            Failed.Add(Plain(path));
            if (Problems.Count < 200 && !Problems.Any(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) Problems.Add(pr);
            Errors.Add(messageFormat != null ? string.Format(messageFormat, pr.Name, pr.Reason) : $"{pr.Name} : {pr.Reason}");
        }
    }
    /// <summary>Every item that failed, without the limit of <see cref="Problems"/>: what "Retry" does again, and nothing else.</summary>
    internal HashSet<string> Failed { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Only these items (with what they contain) are treated: a retry. Null: everything.</summary>
    internal HashSet<string>? Only { get; private init; }
    private HashSet<string>? _onTheWay;
    /// <summary>Whether a retry has something to do below this folder.</summary>
    internal bool LeadsToRetry(string dir)
    {
        if (_onTheWay == null)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Only!) for (string? d = System.IO.Path.GetDirectoryName(f); d != null && set.Add(d); d = System.IO.Path.GetDirectoryName(d)) { }
            _onTheWay = set;
        }
        return _onTheWay.Contains(Plain(dir));
    }
    internal static string Plain(string p)
    {
        if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) p = @"\\" + p.Substring(8);
        else if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) p = p.Substring(4);
        return System.IO.Path.TrimEndingDirectorySeparator(p);
    }

    /// <summary>
    /// Copies some files that are anywhere below <paramref name="root"/> to the same place below <paramref name="dest"/>. A file already there is
    /// replaced only by a newer one.
    /// </summary>
    internal static OperationJob CopySome(string root, IEnumerable<string> files, string dest)
    {
        var only = files.Select(Plain).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string top = Plain(root);
        var first = only.Select(f => System.IO.Path.Combine(root, System.IO.Path.GetRelativePath(top, f).Split('\\')[0])).Distinct(StringComparer.OrdinalIgnoreCase);
        return new OperationJob(OpKind.Copy, first, dest) { Only = only, Remembered = new ConflictAnswer(ConflictChoice.ReplaceOlder, true), RememberedFolder = new ConflictAnswer(ConflictChoice.Replace, true, ConflictChoice.ReplaceOlder) };
    }

    /// <summary>
    /// A new job for what failed in this one, and only that. A file the user chose to skip stays skipped, and an answer given "for all" still holds;
    /// any other conflict is asked again.
    /// </summary>
    /// <param name="done">Failed items treated in another way meanwhile.</param>
    public OperationJob Retry(IEnumerable<string>? done = null)
    {
        var left = new HashSet<string>(Failed, StringComparer.OrdinalIgnoreCase);
        if (done != null) left.ExceptWith(done.Select(Plain));
        return Kind is OpKind.Delete or OpKind.Recycle ? new OperationJob(Kind, left) : new OperationJob(Kind, Sources, DestDir) { Only = left, Remembered = Remembered, RememberedFolder = RememberedFolder, RememberedOther = RememberedOther, FolderNames = FolderNames };
    }

    /// <summary>Destinations that a copy is still writing: the name is taken even if the file does not exist yet.</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<string, byte> InFlight { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>New folders and the date of the ones they are copies of.</summary>
    internal List<(string Dir, DateTime Date)> FolderDates { get; } = new();
    /// <summary>Source folders of a move, removed once empty when the whole job is done.</summary>
    internal List<string> SourceDirs { get; } = new();
    internal CopyPool? Pool;
    /// <summary>Items the Recycle Bin could not take (offer permanent deletion).</summary>
    public List<string> RecycleFailures { get; } = new();
    /// <summary>The last files were already in memory: files from a hard disk may be copied side by side without making its heads travel.</summary>
    internal volatile bool InMemory;
    /// <summary>Change history (for Undo): (from, to) — empty "to" = item created by copy, to be removed.</summary>
    public List<(string From, string To)> Moved { get; } = new();
    public List<string> CopiedTo { get; } = new();
    /// <summary>What each item of <see cref="CopiedTo"/> is a copy of: its name may be another one ("- Copy").</summary>
    public List<(string Source, string Dest)> CopiedFrom { get; } = new();
    /// <summary>Folders made at the destination, and the ones they are copies of: "undo" brings the empty ones back too.</summary>
    public List<(string Source, string Dest)> MadeFolders { get; } = new();
    /// <summary>Folders copied under another name ("keep both", or a copy beside the original): a retry goes on in the same one.</summary>
    internal Dictionary<string, string> FolderNames { get; private init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The real folders reached through the links being followed.</summary>
    internal List<string> Links { get; } = new();
    /// <summary>What was replaced, skipped or renamed, for the summary. Limited: the counts are exact, the list is there to be read.</summary>
    public List<JobNote> Notes { get; } = new();
    private readonly int[] _noted = new int[4];
    public int Noted(NoteKind kind) => _noted[(int)kind];
    internal void Note(NoteKind kind, string source, string dest)
    {
        Interlocked.Increment(ref _noted[(int)kind]);
        lock (Gate) if (Notes.Count < 5000) Notes.Add(new JobNote(kind, PathUtil.Plain(source), PathUtil.Plain(dest)));
    }
    /// <summary>Set by the window: a replaced file goes to the Recycle Bin (when it has one with enough room) instead of being lost.</summary>
    internal ReplacedFiles? Replaced { get; set; }
    /// <summary>Told when a file is begun under a temporary name, and when that name is gone: what an interruption leaves behind can then be removed.</summary>
    internal Action<string, bool>? Writing;
    /// <summary>What a job does when it is not one of the operations of <see cref="FileOperations"/> (archives, see <see cref="ArchiveJobs"/>).</summary>
    internal Action<OperationJob>? Work { get; init; }
    /// <summary>The file or the folder such a job has made; empty while there is none.</summary>
    public string Made { get; internal set; } = "";
    /// <summary>Not begun again by itself after an interruption: nothing was changed yet.</summary>
    internal bool NotAgain { get; init; }
    /// <summary>The disks it uses (see the queue).</summary>
    internal HashSet<string>? Disks;
    private HashSet<string>? _places;
    /// <summary>What it reads, writes or removes, on the real location.</summary>
    internal HashSet<string> Places
    {
        get
        {
            if (_places != null) return _places;
            var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in Sources)
            {
                all.Add(Plain(SameItem.RealPath(s) ?? s));
                if (DestDir.Length > 0) all.Add(Plain(System.IO.Path.Combine(SameItem.RealPath(DestDir) ?? DestDir, System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(s)))));
            }
            return _places = all;
        }
    }
    /// <summary>What such a job could not put in the archive, or take out of it.</summary>
    public List<string> LeftOut { get; } = new();
    /// <summary>Between two pieces of work: waits while the job is paused, stops it when it is canceled, counts what is done.</summary>
    internal void Step(long bytes) { Interlocked.Add(ref DoneBytes, bytes); PauseGate.Wait(Token); Token.ThrowIfCancellationRequested(); }
    public DateTime Started { get; internal set; }
    /// <summary>Compare a SHA-256 of source and copy before the copy is accepted (and before a move deletes the original).</summary>
    public bool Verify { get; set; }
    /// <summary>With <see cref="Verify"/>: each copy found identical to its original, and its SHA-256.</summary>
    public List<(string Dest, string Sha256)> Verified { get; } = new();
    /// <summary>Resuming after an interruption: finished files are skipped, vanished sources ignored. A different file of the same name may be the user's: it is asked.</summary>
    public bool ResumeMode { get; set; }
    /// <summary>With administrator rights: a link is refused instead of being read, it could lead to a file the user may not see.</summary>
    internal bool NoLinks { get; init; }
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public Func<ConflictInfo, Task<ConflictAnswer>>? ResolveConflict { get; set; }
    /// <summary>Two folders of the same name, or a file and a folder. Without it, folders are merged and the other case is an error.</summary>
    public Func<ConflictInfo, Task<ConflictAnswer>>? ResolveFolder { get; set; }
    /// <summary>The drive has less room than the files need: (needed, free). Called on a worker thread; the copy goes on.</summary>
    public Action<long, long>? SpaceShort { get; set; }
    internal readonly List<(string Source, string DestDir)> Late = new();
    public event Action<OperationJob>? Finished;

    internal readonly CancellationTokenSource Cts = new();
    internal readonly ManualResetEventSlim PauseGate = new(true);
    internal ConflictAnswer? Remembered, RememberedFolder, RememberedOther;

    internal readonly object Gate = new();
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
            double s = ((State == JobState.Paused ? _pausedAt : DateTime.UtcNow) - Started).TotalSeconds;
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
            OpKind.Zip => Tr("Compression"),
            OpKind.Extract => Tr("Extraction"),
            _ => Tr("Delete"),
        };
    }

    public void Pause() { if (State == JobState.Running) { PauseGate.Reset(); State = JobState.Paused; _pausedAt = DateTime.UtcNow; } }
    private DateTime _pausedAt;
    public void Resume() { if (State == JobState.Paused) { Started += DateTime.UtcNow - _pausedAt; State = JobState.Running; PauseGate.Set(); } }      // a pause does not slow the copy down
    public void Cancel() { Cts.Cancel(); PauseGate.Set(); }

    internal void RaiseFinished() => Finished?.Invoke(this);
}

/// <summary>
/// Operation queue, never on the UI thread. One operation at a time on each disk: those that have no disk in common run side by side, the others
/// would only slow each other down. One that waits can be started at once by the user, or moved before another.
/// </summary>
public sealed class OperationQueue
{
    public ObservableCollection<OperationJob> Jobs { get; } = new();
    private readonly object _gate = new();
    private readonly List<OperationJob> _waiting = new();
    private readonly HashSet<OperationJob> _running = new();
    /// <summary>Tests: which disk a path is on.</summary>
    internal Func<string, string> DiskOf = FastCopy.DiskOf;
    public QueueJournal Journal { get; }

    public OperationQueue(QueueJournal? journal = null) { Journal = journal ?? new QueueJournal(); }

    public void Enqueue(OperationJob job)
    {
        Journal.Add(new JournalEntry(job.Id, job.NotAgain ? "None" : job.Kind.ToString(), job.Sources.ToList(), job.DestDir));
        job.Writing = (temp, begun) => Journal.Writing(job.Id, temp, begun);
        Jobs.Add(job);
        lock (_gate)
        {
            if (_running.Count == 0 && _waiting.Count == 0) Start(job);
            else _waiting.Add(job);
        }
        _ = Task.Run(Next);      // may start beside the others: on another thread, a network folder can be slow to say where it is
        // canceled while it waits: gone at once, not when its turn comes
        job.Token.Register(() =>
        {
            lock (_gate) if (!_waiting.Remove(job)) return;
            job.State = JobState.Canceled;
            End(job);
        });
    }

    private void Start(OperationJob job)
    {
        _running.Add(job);
        _ = Task.Run(() =>
        {
            try
            {
                if (job.Token.IsCancellationRequested) job.State = JobState.Canceled;
                else FileOperations.Run(job);
            }
            finally
            {
                End(job);
                lock (_gate)
                {
                    _running.Remove(job);
                }
                Next();
            }
        });
    }

    /// <summary>Starts, in their order, the waiting jobs that have no disk and no file in common with one that runs or that waits before them.</summary>
    private void Next()
    {
        while (true)
        {
            List<OperationJob> all;
            lock (_gate) { if (_waiting.Count == 0) return; all = _running.Concat(_waiting).ToList(); }
            FastCopy.ForgetDisks();
            foreach (var j in all) { j.Disks ??= Used(j); _ = j.Places; }        // the slow part, without holding the queue
            lock (_gate)
            {
                if (_waiting.Any(j => j.Disks == null)) continue;                 // one more arrived meanwhile
                for (int i = 0; i < _waiting.Count; i++)
                {
                    var job = _waiting[i];
                    if (_running.Concat(_waiting.Take(i)).Any(o => (o.Disks ??= Used(o)).Overlaps(job.Disks!) || Touch(o, job))) continue;
                    _waiting.RemoveAt(i--);
                    Start(job);
                }
                return;
            }
        }
    }

    private HashSet<string> Used(OperationJob j) => j.Sources.Select(System.IO.Path.GetPathRoot).Append(j.DestDir).Where(p => !string.IsNullOrEmpty(p)).Distinct().Select(p => DiskOf(p!)).ToHashSet();

    /// <summary>The jobs that wait, in the order they will start.</summary>
    public IReadOnlyList<OperationJob> Waiting { get { lock (_gate) return _waiting.ToList(); } }

    /// <summary>Moves a waiting job up (-1) or down (+1) by one. False: at the end of the list, or the two use the same files and must keep their order.</summary>
    public bool Move(OperationJob job, int by)
    {
        lock (_gate)
        {
            int at = _waiting.IndexOf(job), to = at + Math.Sign(by);
            if (at < 0 || to < 0 || to >= _waiting.Count || Touch(job, _waiting[to])) return false;
            (_waiting[at], _waiting[to]) = (_waiting[to], _waiting[at]);
            return true;
        }
    }

    /// <summary>A job that ended (done, failed or canceled) is no longer "interrupted".</summary>
    private void End(OperationJob job)
    {
        Journal.Remove(job.Id);
        Application.Current?.Dispatcher.BeginInvoke(job.RaiseFinished);
    }

    /// <summary>
    /// Starts a waiting job beside the one that runs. False: it has files in common with an operation asked for before it, and must stay after it
    /// (deleting a folder that is still being copied…), or it does not wait any more.
    /// </summary>
    public bool StartNow(OperationJob job)
    {
        lock (_gate)
        {
            int at = _waiting.IndexOf(job);
            if (at < 0 || _running.Concat(_waiting.Take(at)).Any(o => Touch(o, job))) return false;
            _waiting.RemoveAt(at);
            Start(job);
            return true;
        }
    }

    /// <summary>Whether two jobs have a file or a folder in common, among what they read, write or remove.</summary>
    internal static bool Touch(OperationJob a, OperationJob b)
    {
        static bool Under(HashSet<string> some, HashSet<string> tops)
        {
            foreach (var p in some) for (string? d = p; !string.IsNullOrEmpty(d); d = System.IO.Path.GetDirectoryName(d)) if (tops.Contains(d)) return true;
            return false;
        }
        return Under(a.Places, b.Places) || Under(b.Places, a.Places);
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
                case OpKind.Zip or OpKind.Extract: job.Work!(job); break;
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

        // Count the work in the background and start at once: big trees no longer wait for a full scan.
        job.Current = Tr("Analyzing…");
        bool needBytes = !move || job.Sources.Any(s => !PathUtil.SameVolume(s, job.DestDir));
        // A move on the same drive is a rename per item: nothing to measure first, and no copies to share out.
        job.TotalItems = job.Sources.Count;
        var scan = !needBytes ? Task.CompletedTask : Task.Run(() =>
        {
            long bytes = 0; int items = 0, reported = 0;
            object gate = new();
            foreach (var s in job.Only ?? (IEnumerable<string>)job.Sources)
            {
                job.Token.ThrowIfCancellationRequested();
                Scan(s, job.Token, (n, size) =>
                {
                    lock (gate)
                    {
                        items += n; bytes += size;
                        if (items - reported < 256) return;
                        reported = items; job.TotalBytes = needBytes ? bytes : 0; job.TotalItems = items;
                    }
                });
            }
            job.TotalBytes = needBytes ? bytes : 0; job.TotalItems = items;
            if (needBytes && !job.ResumeMode && job.Only == null && FreeSpace(job.DestDir) is { } free && free + job.DoneBytes < bytes) job.SpaceShort?.Invoke(bytes, free);
        }, job.Token);
        try { scan.Wait(250); } catch (AggregateException) { }     // small jobs: exact totals from the first frame

        using var pool = needBytes ? new CopyPool(job) : null;
        job.Pool = pool;
        try
        {
            foreach (var src in job.Sources)
            {
                job.Token.ThrowIfCancellationRequested();
                if ((job.ResumeMode || job.Only != null) && !PathUtil.Exists(src)) { Interlocked.Increment(ref job.DoneItems); continue; } // already handled before the interruption
                try { Process(job, src, job.DestDir, move, null); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { job.AddProblem(src, ex); }
            }
            pool?.WaitIdle(job.Token);
            while (job.Late.Count > 0)      // names taken by another operation in the meantime: asked about now
            {
                var late = job.Late.ToArray(); job.Late.Clear();
                foreach (var (src, dir) in late)
                {
                    try { Process(job, src, dir, move, null); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { job.AddProblem(src, ex); }
                }
                pool?.WaitIdle(job.Token);
            }
            pool?.Drain();
            if (move) foreach (var dir in job.SourceDirs.OrderByDescending(d => d.Length)) { try { Directory.Delete(PathUtil.ToLong(dir)); } catch { /* not empty (errors or skipped files): left in place */ } }
            foreach (var (dir, date) in job.FolderDates) { try { Directory.SetLastWriteTimeUtc(PathUtil.ToLong(dir), date); } catch { } }     // last: each file put in a folder changes its date
        }
        finally { job.Pool = null; }
        try { scan.Wait(job.Token); } catch (Exception) { }
        job.TotalItems = Math.Max(job.TotalItems, job.DoneItems);
    }

    /// <param name="add">Receives the items and bytes of each folder, from several threads.</param>
    private static long? FreeSpace(string dir) { try { return new DriveInfo(System.IO.Path.GetPathRoot(PathUtil.Plain(dir))!).AvailableFreeSpace; } catch { return null; } }      // a network folder does not say

    internal static void Scan(string path, CancellationToken ct, Action<int, long> add)
    {
        try
        {
            string lp = PathUtil.ToLong(path);
            var attrs = File.GetAttributes(lp);
            if ((attrs & FileAttributes.Directory) == 0) { add(1, new FileInfo(lp).Length); return; }
            add(1, 0);
            if ((attrs & FileAttributes.ReparsePoint) != 0) return;
            var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, BufferSize = 64 * 1024 };
            TreeWalk.Run<string>(path, (dir, below) =>
            {
                int items = 0; long bytes = 0;
                var dirs = new List<string>();
                foreach (var (sub, length) in new System.IO.Enumeration.FileSystemEnumerable<(string? Dir, long Len)>(PathUtil.ToLong(dir), (ref System.IO.Enumeration.FileSystemEntry e) =>
                    !e.IsDirectory ? (null, e.Length) : ((e.Attributes & FileAttributes.ReparsePoint) == 0 ? e.ToFullPath() : null, 0), opt))
                {
                    items++; bytes += length;
                    if (sub != null) dirs.Add(sub);
                }
                add(items, bytes);
                if (dirs.Count > 0) below(dirs);
            }, TreeWalk.WorkersFor(path), ct);
        }
        catch (OperationCanceledException) { throw; }
        catch { /* unreadable: the error will be reported when copying */ }
    }

    /// <summary>The last <see cref="Rename"/>, <see cref="CreateFolder"/> or <see cref="CreateFile"/> of this thread failed for lack of rights.</summary>
    [ThreadStatic] internal static bool LackedRights;
    private static string Refused() { LackedRights = true; return Tr("access denied"); }

    private static string Describe(Exception ex) => ex switch
    {
        UnauthorizedAccessException => Refused(),
        IOException io when io.HResult == unchecked((int)0x80070005) => Tr("access denied"),
        PathTooLongException => Tr("path too long"),
        DirectoryNotFoundException or FileNotFoundException => Tr("not found"),
        IOException io when io.HResult == unchecked((int)0x80070070) => Tr("not enough disk space"),
        IOException io when io.HResult == unchecked((int)0x80070020) => Tr("file in use by another program"),
        _ => ex.Message,
    };

    /// <param name="known">The item as its folder listed it; null for an item the user chose.</param>
    /// <param name="all">Retry: everything below this folder is to be done again.</param>
    private static void Process(OperationJob job, string src, string destDir, bool move, FileSystemInfo? known, bool all = false)
    {
        job.Token.ThrowIfCancellationRequested();
        WaitIfPaused(job);
        if (job.Only != null && !all && !(all = job.Only.Contains(OperationJob.Plain(src))) && !job.LeadsToRetry(src)) return;
        string name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(src));
        if (name.Length == 0)
        {
            // a whole drive: its content goes to a folder of its own, never loose into the destination
            if (move) throw new IOException(Tr("a whole drive cannot be moved"));
            name = PathUtil.Plain(src)[..1];
        }
        string dest = System.IO.Path.Combine(destDir, name);
        bool isDir;
        if (known != null) isDir = (known.Attributes & FileAttributes.Directory) != 0;
        else
        {
            FileAttributes attrs;
            try { attrs = File.GetAttributes(PathUtil.ToLong(src)); } catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { throw new FileNotFoundException(src); }
            isDir = (attrs & FileAttributes.Directory) != 0;
        }
        job.Current = name;
        if (job.NoLinks && new FileInfo(PathUtil.ToLong(src)).LinkTarget != null) throw new IOException(Tr("this is a link: administrator rights do not follow it"));

        bool samePlace = string.Equals(System.IO.Path.TrimEndingDirectorySeparator(src), System.IO.Path.TrimEndingDirectorySeparator(dest), StringComparison.OrdinalIgnoreCase);
        if (isDir)
        {
            if (!samePlace && known == null && !(move && PathUtil.SameVolume(src, dest) && !PathUtil.Exists(dest)))
            {
                // the same place written in another way (share of this PC, junction…)
                if (Directory.Exists(PathUtil.ToLong(dest)) && SameItem.Is(src, dest)) samePlace = true;
                else if (SameItem.IsInside(src, destDir)) throw new IOException(Tr("cannot copy a folder into itself"));
            }
            if (samePlace && move) return;
            string itself = OperationJob.Plain(src);
            bool link = FolderLink.Is(src, known);
            if (job.FolderNames.TryGetValue(itself, out var given)) { dest = given; samePlace = false; }
            else if (!samePlace && PathUtil.Exists(dest))
            {
                bool merge = Directory.Exists(PathUtil.ToLong(dest));
                if (merge && link && FolderLink.SameTarget(src, dest)) { Interlocked.Increment(ref job.DoneItems); return; }     // done before an interruption
                // folders chosen by the user are asked about once; those inside a folder being merged are merged too
                if (job.ResolveFolder != null && (!merge || link || known == null && !job.ResumeMode && job.Only == null))
                {
                    var answer = ResolveFolder(job, src, dest, merge && !link);
                    if (answer.Choice == ConflictChoice.Skip) { job.Note(NoteKind.Skipped, src, dest); Interlocked.Increment(ref job.DoneItems); return; }
                    if (answer.Choice == ConflictChoice.KeepBoth || !merge || link)
                    {
                        dest = job.FolderNames[itself] = System.IO.Path.Combine(destDir, PathUtil.UniqueName(destDir, name, true));
                        job.Note(NoteKind.KeptBoth, src, dest);
                    }
                }
            }
            if (!samePlace && PathUtil.IsSubPath(src, dest)) throw new IOException(Tr("cannot copy a folder into itself"));
            if (samePlace)
            {
                // copy into the same folder: "name - Copy"
                dest = job.FolderNames[itself] = System.IO.Path.Combine(destDir, PathUtil.UniqueName(destDir, name, true, Tr(" - Copy")));
            }
            bool sameVol = PathUtil.SameVolume(src, dest);
            if (move && sameVol && !PathUtil.Exists(dest))
            {
                PathUtil.MoveDir(PathUtil.ToLong(src), PathUtil.ToLong(dest));
                lock (job.Gate) job.Moved.Add((src, dest));
                Interlocked.Increment(ref job.DoneItems);
                return;
            }
            if (File.Exists(PathUtil.ToLong(dest))) throw new IOException(Tr("a file already has this name"));
            bool created = !Directory.Exists(PathUtil.ToLong(dest));
            bool followed = false;
            if (link)
            {
                // on the same drive, and always for a move, a link stays a link. A copy on another drive (a backup…) gets the files themselves: a link would save nothing.
                if (created && (move || sameVol) && FolderLink.Clone(src, dest) is var why)
                {
                    if (why == null)
                    {
                        if (move) { Directory.Delete(PathUtil.ToLong(src)); lock (job.Gate) job.Moved.Add((src, dest)); }
                        else lock (job.Gate) { job.CopiedTo.Add(dest); job.CopiedFrom.Add((src, dest)); }
                        Interlocked.Increment(ref job.DoneItems);
                        return;
                    }
                    if (move) throw new IOException(Tr("this is a link to another folder, and it could not be made at the destination: {0}", why));
                }
                else if (move) throw new IOException(Tr("a folder already has this name"));
                string? real = SameItem.RealPath(src);
                bool hiddenLink = (File.GetAttributes(PathUtil.ToLong(src)) & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System);
                // it leads back to a folder being copied (its content is there already), or it is one of those Windows keeps for old programs in the user's folder
                if (hiddenLink || real != null && (job.Links.Contains(real, StringComparer.OrdinalIgnoreCase) || SameItem.IsInside(src, System.IO.Path.GetDirectoryName(src)!)))
                {
                    job.Note(NoteKind.Link, src, dest);
                    Interlocked.Increment(ref job.DoneItems);
                    return;
                }
                if (real == null) throw new IOException(Tr("this is a link to a folder that no longer exists"));
                job.Links.Add(real); followed = true;
            }
            var date = (known ?? new DirectoryInfo(PathUtil.ToLong(src))).LastWriteTimeUtc;
            Directory.CreateDirectory(PathUtil.ToLong(dest));
            if (created) { CopyDirAttributes(src, dest); job.FolderDates.Add((dest, date)); }
            if (created && move) job.MadeFolders.Add((src, dest));
            if (!move && created) lock (job.Gate) { job.CopiedTo.Add(dest); job.CopiedFrom.Add((src, dest)); }
            Interlocked.Increment(ref job.DoneItems);
            try
            {
                if (move) lock (job.Gate) job.SourceDirs.Add(src);
                // a folder that cannot be read is an error, said to the user: never a silent half copy
                var opt = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0, BufferSize = 64 * 1024 };
                foreach (var child in new DirectoryInfo(PathUtil.ToLong(src)).EnumerateFileSystemInfos("*", opt))
                {
                    try { Process(job, child.FullName, dest, move, child, all); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { job.AddProblem(child.FullName, ex); }
                }
            }
            finally { if (followed) job.Links.RemoveAt(job.Links.Count - 1); }
            return;
        }

        // ----- file -----
        if (samePlace)
        {
            if (move) { Interlocked.Increment(ref job.DoneItems); return; }
            dest = System.IO.Path.Combine(destDir, PathUtil.UniqueName(destDir, name, false, Tr(" - Copy"), job.InFlight.ContainsKey));
        }
        bool overwrite = false;
        // a copy of this job may be about to create this name: it counts as taken, and is finished before anything is asked about it
        bool busy = job.InFlight.ContainsKey(dest);
        if (busy && job.Remembered?.Choice != ConflictChoice.KeepBoth) { job.Pool?.WaitIdle(job.Token); busy = false; }
        if (busy || PathUtil.Exists(dest))
        {
            if (Directory.Exists(PathUtil.ToLong(dest)))
            {
                if (job.ResolveFolder == null) throw new IOException(Tr("a folder already has this name"));
                if (ResolveFolder(job, src, dest, false).Choice == ConflictChoice.Skip) { Skipped(); return; }
                dest = System.IO.Path.Combine(destDir, PathUtil.UniqueName(destDir, name, false, "", job.InFlight.ContainsKey));
                job.Note(NoteKind.KeptBoth, src, dest);
                goto free;
            }
            if (!busy && SameItem.Is(src, dest))
            {
                // the same file, by another path: replacing it would destroy it
                if (move || known != null) { Interlocked.Increment(ref job.DoneItems); return; }
                dest = System.IO.Path.Combine(destDir, PathUtil.UniqueName(destDir, name, false, Tr(" - Copy"), job.InFlight.ContainsKey));
                goto free;
            }
            if (!busy && (job.ResumeMode || job.Only != null) && LooksFinished(src, dest) && (!move && !job.ResumeMode || SameContent(job, src, dest)))      // after a power cut a file can have its size and date but only zeros inside
            {
                // already copied: a move still has to remove the original
                if (move)
                {
                    FastCopy.WriteNow(dest);
                    File.SetAttributes(PathUtil.ToLong(src), FileAttributes.Normal); File.Delete(PathUtil.ToLong(src));
                    lock (job.Gate) job.Moved.Add((src, dest));
                }
                Interlocked.Add(ref job.DoneBytes, known is FileInfo kd ? kd.Length : SafeLength(dest));
                Interlocked.Increment(ref job.DoneItems);
                return;
            }
            // a small file cut short by the interruption: finished without a question, it holds nothing that the source has not
            if (!busy && job.ResumeMode && HalfWritten(src, dest))
            {
                File.SetAttributes(PathUtil.ToLong(dest), FileAttributes.Normal); File.Delete(PathUtil.ToLong(dest));
                goto free;
            }
            // merging two folders that hold the very same file: nothing to ask
            if (!busy && !move && known != null && job.ResolveFolder != null && job.Remembered == null && LooksFinished(src, dest) && SameContent(job, src, dest)) { Skipped(); return; }
            var answer = busy ? job.Remembered! : Resolve(job, src, dest);
            var choice = answer.Choice;
            if (choice == ConflictChoice.ReplaceOlder) choice = IsNewer(src, dest) ? ConflictChoice.Replace : ConflictChoice.Skip;
            switch (choice)
            {
                case ConflictChoice.Cancel: throw new OperationCanceledException();
                case ConflictChoice.Skip: Skipped(); return;
                case ConflictChoice.KeepBoth:
                    dest = System.IO.Path.Combine(destDir, PathUtil.UniqueName(destDir, name, false, "", job.InFlight.ContainsKey));
                    job.Note(NoteKind.KeptBoth, src, dest);
                    break;
                default: overwrite = true; job.Note(NoteKind.Replaced, src, dest); break;
            }
        }
        void Skipped()
        {
            job.Note(NoteKind.Skipped, src, dest);
            Interlocked.Add(ref job.DoneBytes, known is FileInfo ki ? ki.Length : SafeLength(src));
            Interlocked.Increment(ref job.DoneItems);
        }
    free:

        if (move && PathUtil.SameVolume(src, dest))
        {
            try { TakePlace(job, src, dest, overwrite); }
            catch (IOException ex) when (!overwrite && TakenMeanwhile(ex, dest)) { lock (job.Gate) job.Late.Add((src, destDir)); return; }
            lock (job.Gate) job.Moved.Add((src, dest));
            Interlocked.Increment(ref job.DoneItems);
            return;
        }

        long length = known is FileInfo kf ? kf.Length : SafeLength(src);
        if (job.Pool != null && (length <= CopyPool.SmallFile || length <= CopyPool.MediumFile && (job.InMemory || FastCopy.IsSolidState(src) && FastCopy.IsSolidState(dest))))
        {
            // Small files are copied by several workers at once: the cost of a small file is latency, not bandwidth.
            string fsrc = src, fdest = dest, fname = name; bool fover = overwrite;
            job.InFlight[fdest] = 0;
            job.Pool.Submit(() =>
            {
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                try { CopyOne(job, fsrc, fdest, fover, move, fname, length); }
                finally { job.InFlight.TryRemove(fdest, out _); }
                if (length > CopyPool.SmallFile && length / Math.Max(0.001, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds) < 400e6) job.InMemory = false;   // the disk is at work: back to one at a time
            });
        }
        else CopyOne(job, src, dest, overwrite, move, name, length);
    }

    private static void CopyOne(OperationJob job, string src, string dest, bool overwrite, bool move, string name, long length)
    {
        try
        {
            bool waiting = CopyFile(job, src, dest, overwrite, length, move);
            Interlocked.Increment(ref job.DoneItems);
            if (move && waiting && KeptOriginals.Keep(src, dest, PlaceFor(job, src))) lock (job.Gate) job.Moved.Add((src, dest));
            else if (move)
            {
                if (waiting) FastCopy.WriteNow(dest);      // never delete the original of a copy that only exists in memory
                try { File.SetAttributes(PathUtil.ToLong(src), FileAttributes.Normal); File.Delete(PathUtil.ToLong(src)); lock (job.Gate) job.Moved.Add((src, dest)); }
                catch (Exception ex) { job.AddProblem(src, ex, Tr("{0}: copied, but the original could not be deleted ({1})", "{0}", "{1}")); }
            }
            else lock (job.Gate) { job.CopiedTo.Add(dest); job.CopiedFrom.Add((src, dest)); }
        }
        catch (OperationCanceledException) { throw; }
        catch (IOException ex) when (!overwrite && TakenMeanwhile(ex, dest)) { lock (job.Gate) job.Late.Add((src, System.IO.Path.GetDirectoryName(dest)!)); }
        catch (Exception ex) { job.AddProblem(src, ex); }
    }

    /// <summary>Another operation or program created this name after it was found free: a question to ask, not an error.</summary>
    private static bool TakenMeanwhile(IOException ex, string dest) => (ex.HResult & 0xFFFF) is 80 or 183 && PathUtil.Exists(dest);

    /// <summary>Where the original of a moved file may wait: beside the item that was moved, because its own folder may be about to go.</summary>
    private static string PlaceFor(OperationJob job, string src)
    {
        string item = job.Sources.FirstOrDefault(s => PathUtil.IsSubPath(s, src)) ?? src;
        return System.IO.Path.GetDirectoryName(System.IO.Path.TrimEndingDirectorySeparator(item)) ?? System.IO.Path.GetDirectoryName(src)!;
    }

    private static long SafeLength(string p) { try { return new FileInfo(PathUtil.ToLong(p)).Length; } catch { return 0; } }

    private static void CopyDirAttributes(string src, string dest)
    {
        FastCopy.CopyFolderStreams(src, dest);      // before the attributes: "read-only" may be one of them
        try
        {
            src = PathUtil.ToLong(src);
            var a = File.GetAttributes(src) & ~FileAttributes.ReparsePoint;
            File.SetAttributes(PathUtil.ToLong(dest), a);
            Directory.SetCreationTime(PathUtil.ToLong(dest), Directory.GetCreationTime(src));
        }
        catch { }
    }

    /// <summary>After an interruption or an error: a destination with the same size and date is a finished copy.</summary>
    private static bool LooksFinished(string src, string dest)
    {
        try
        {
            FileInfo s = new(PathUtil.ToLong(src)), d = new(PathUtil.ToLong(dest));
            return s.Length == d.Length && Math.Abs((s.LastWriteTimeUtc - d.LastWriteTimeUtc).TotalSeconds) < 2;
        }
        catch { return false; }
    }

    /// <summary>Whether a file holds only the beginning of another, or zeros where the rest was to be written. Big files are written under another name.</summary>
    internal static bool HalfWritten(string src, string dest)
    {
        try
        {
            FileInfo s = new(PathUtil.ToLong(src)), d = new(PathUtil.ToLong(dest));
            if (d.Length > s.Length || d.Length > 64 << 20 || (d.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            using var a = s.OpenRead();
            using var b = d.OpenRead();
            byte[] x = new byte[1 << 16], y = new byte[1 << 16];
            for (int n; (n = b.ReadAtLeast(y, y.Length, false)) > 0;)
            {
                a.ReadExactly(x, 0, n);
                for (int i = 0; i < n; i++) if (y[i] != 0 && y[i] != x[i]) return false;
            }
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Every byte of both files must match (as sure as two SHA-256, without computing them). Checked before a replaced file is swapped in
    /// and before a move deletes its source. Several pieces at once between SSDs; a hard disk is read in order.
    /// A file that is only online is not downloaded for that: it is not known to be the same.
    /// </summary>
    internal static bool SameContent(OperationJob job, string a, string b)
    {
        if (CloudSync.IsOnlineOnly(a) || CloudSync.IsOnlineOnly(b)) return false;
        const int piece = 1 << 20;
        const FileShare share = FileShare.ReadWrite | FileShare.Delete;
        string la = PathUtil.ToLong(a), lb = PathUtil.ToLong(b);
        int workers = FastCopy.IsSolidState(a) && FastCopy.IsSolidState(b) ? Math.Clamp(Environment.ProcessorCount, 2, 16) : 1;
        using var firstA = File.OpenHandle(la, FileMode.Open, FileAccess.Read, share, FileOptions.SequentialScan);
        using var firstB = File.OpenHandle(lb, FileMode.Open, FileAccess.Read, share, FileOptions.SequentialScan);
        long total = RandomAccess.GetLength(firstA), next = 0;
        if (total != RandomAccess.GetLength(firstB)) return false;
        workers = (int)Math.Clamp((total + piece - 1) / piece, 1, workers);
        bool same = true;

        void Compare(bool first)
        {
            // its own handles: Windows serves the requests made on one handle one after the other
            using var ownA = first ? null : File.OpenHandle(la, FileMode.Open, FileAccess.Read, share, FileOptions.SequentialScan);
            using var ownB = first ? null : File.OpenHandle(lb, FileMode.Open, FileAccess.Read, share, FileOptions.SequentialScan);
            var ha = ownA ?? firstA; var hb = ownB ?? firstB;
            byte[] ba = System.Buffers.ArrayPool<byte>.Shared.Rent(piece), bb = System.Buffers.ArrayPool<byte>.Shared.Rent(piece);
            try
            {
                while (Volatile.Read(ref same))
                {
                    WaitIfPaused(job);
                    long at = Interlocked.Add(ref next, piece) - piece;
                    if (at >= total) return;
                    int want = (int)Math.Min(piece, total - at);
                    if (!Fill(ha, ba, want, at) || !Fill(hb, bb, want, at) || !ba.AsSpan(0, want).SequenceEqual(bb.AsSpan(0, want))) Volatile.Write(ref same, false);
                }
            }
            finally { System.Buffers.ArrayPool<byte>.Shared.Return(ba); System.Buffers.ArrayPool<byte>.Shared.Return(bb); }
        }

        // false: the file became shorter meanwhile
        static bool Fill(Microsoft.Win32.SafeHandles.SafeFileHandle h, byte[] buffer, int want, long at)
        {
            for (int got = 0; got < want;)
            {
                int n = RandomAccess.Read(h, buffer.AsSpan(got, want - got), at + got);
                if (n == 0) return false;
                got += n;
            }
            return true;
        }

        if (workers == 1) { Compare(true); return same; }
        try { Parallel.For(0, workers, new ParallelOptions { MaxDegreeOfParallelism = workers }, i => Compare(i == 0)); }
        catch (AggregateException ex)
        {
            var first = ex.InnerExceptions.FirstOrDefault(e => e is OperationCanceledException) ?? ex.InnerExceptions[0];
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }
        return same;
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

    /// <param name="merge">Two folders, that can be merged. False: one of the two is a file (or a link), they can only live side by side.</param>
    private static ConflictAnswer ResolveFolder(OperationJob job, string src, string dest, bool merge)
    {
        if ((merge ? job.RememberedFolder : job.RememberedOther) is { } known) return known;
        FileSystemInfo Info(string p) => Directory.Exists(PathUtil.ToLong(p)) ? new DirectoryInfo(PathUtil.ToLong(p)) : new FileInfo(PathUtil.ToLong(p));
        FileSystemInfo s = Info(src), d = Info(dest);
        var info = new ConflictInfo(src, dest, s is DirectoryInfo, (s as FileInfo)?.Length ?? -1, (d as FileInfo)?.Length ?? -1, s.LastWriteTime, d.LastWriteTime, d is DirectoryInfo);
        var answer = job.ResolveFolder!(info).GetAwaiter().GetResult();
        if (answer.Choice == ConflictChoice.Cancel) throw new OperationCanceledException();
        if (answer.ForFiles is { } files) job.Remembered = new ConflictAnswer(files, true);
        if (answer.ApplyToAll) { if (merge) job.RememberedFolder = answer; else job.RememberedOther = answer; }
        return answer;
    }

    private static void WaitIfPaused(OperationJob job)
    {
        while (!job.PauseGate.Wait(100))
            if (job.Token.IsCancellationRequested) throw new OperationCanceledException();
        job.Token.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Copies a file with CopyFileEx (progress, cancellation, pause). If the destination file exists (replacement), or if the file is big,
    /// it is first written to a temporary file and then swapped in: a failure never destroys the original, and half a film never bears its name.
    /// </summary>
    /// <returns>True for a move whose copy is complete but not on the disk yet: the original must be kept until it is.</returns>
    public static bool CopyFile(OperationJob job, string src, string dest, bool overwrite, long length = -1, bool move = false)
    {
        if (length < 0) length = SafeLength(src);
        bool aside = overwrite || length >= LongCopy;
        string target = aside ? QueueJournal.TempFor(dest) : dest;
        if (!aside) return CopyInto(job, src, dest, target, false, length, move);
        job.Writing?.Invoke(target, true);
        try { return CopyInto(job, src, dest, target, overwrite, length, move); }
        finally { job.Writing?.Invoke(target, false); }
    }

    /// <summary>From this size on a copy lasts long enough to be interrupted: it takes its name once complete.</summary>
    internal const long LongCopy = 16L << 20;

    private static bool CopyInto(OperationJob job, string src, string dest, string target, bool overwrite, long length, bool move)
    {
        long last = 0;
        int cancel = 0;
        NativeMethods.CopyProgressRoutine? cb = length <= CopyPool.SmallFile ? null : (total, transferred, _, _, _, _, _, _, _) =>
        {
            Interlocked.Add(ref job.DoneBytes, transferred - last);
            last = transferred;
            while (!job.PauseGate.Wait(100))
                if (job.Token.IsCancellationRequested) return NativeMethods.PROGRESS_CANCEL;
            return job.Token.IsCancellationRequested ? NativeMethods.PROGRESS_CANCEL : NativeMethods.PROGRESS_CONTINUE;
        };
        uint flags = NativeMethods.COPY_FILE_FAIL_IF_EXISTS | NativeMethods.COPY_FILE_ALLOW_DECRYPTED_DESTINATION;
        long fast = 0; bool soon = false, late = move && KeptOriginals.Enabled && length > FastCopy.SoonOnDisk;
        try
        {
            if (FastCopy.TryCopy(src, target, length, job.Token, () => WaitIfPaused(job), n => { Interlocked.Add(ref fast, n); Interlocked.Add(ref job.DoneBytes, n); }, out bool inMemory, move && !late)) { job.InMemory = inMemory; soon = !move || late; goto copied; }
        }
        catch { Interlocked.Add(ref job.DoneBytes, -fast); throw; }
        bool before = target == dest && PathUtil.Exists(target);       // someone else's file: a failure must not touch it
        bool ok = NativeMethods.CopyFileExW(PathUtil.ToLong(src), PathUtil.ToLong(target), cb, IntPtr.Zero, ref cancel, flags);
        if (ok && cb == null) Interlocked.Add(ref job.DoneBytes, length);
        if (!ok)
        {
            int err = Marshal.GetLastWin32Error();
            Interlocked.Add(ref job.DoneBytes, -last);
            if (!before && err is not (80 or 183)) TryDelete(target);      // 80, 183: the file exists, so this copy did not create it
            if (err == 1235) throw new OperationCanceledException();
            throw new IOException(new System.ComponentModel.Win32Exception(err).Message, unchecked((int)(0x80070000u | (uint)err)));
        }
    copied:
        string? proof = null;
        if (job.Verify)
        {
            string prev = job.Current;
            job.Current = Tr("Verifying {0}…", System.IO.Path.GetFileName(src));
            bool same;
            try
            {
                string a = Print(job, src);
                same = a == Print(job, target);
                if (same) proof = a;
            }
            catch (OperationCanceledException) { TryDelete(target); throw; }
            finally { job.Current = prev; }
            if (!same) { TryDelete(target); throw new IOException(Tr("the copy differs from the original (verification failed)")); }
        }
        if (target != dest)
        {
            try
            {
                TakePlace(job, target, dest, overwrite);
            }
            catch { TryDelete(target); throw; }
        }
        if (proof != null) lock (job.Gate) job.Verified.Add((PathUtil.Plain(dest), proof));
        if (soon && !late) FastCopy.WriteSoon(dest, length);
        return soon && late;
    }

    private static string Print(OperationJob job, string path) { job.PauseGate.Wait(job.Token); return FileHash.Sha256(path, ct: job.Token); }

    /// <summary>Gives a file its name. The one it replaces, if any, keeps its content in the Recycle Bin when that is possible: "undo" brings it back.</summary>
    private static void TakePlace(OperationJob job, string from, string dest, bool overwrite)
    {
        var kept = overwrite ? job.Replaced?.Keep(dest) : null;
        FileAttributes? before = null;
        try
        {
            if (overwrite)
                try
                {
                    var a = File.GetAttributes(PathUtil.ToLong(dest));
                    if ((a & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System)) != 0) { File.SetAttributes(PathUtil.ToLong(dest), FileAttributes.Normal); before = a; }
                }
                catch { }
            File.Move(PathUtil.ToLong(from), PathUtil.ToLong(dest), overwrite);
        }
        catch
        {
            if (before is { } b) try { File.SetAttributes(PathUtil.ToLong(dest), b); } catch { }
            if (kept != null) job.Replaced!.Forget(kept, dest);
            throw;
        }
        if (kept != null && before is { } old) try { File.SetAttributes(kept.DataPath, old); } catch { }
    }

    private static bool IsNewer(string src, string dest)
    {
        try { return (File.GetLastWriteTimeUtc(PathUtil.ToLong(src)) - File.GetLastWriteTimeUtc(PathUtil.ToLong(dest))).TotalSeconds > 2; }      // FAT rounds to 2 s
        catch { return false; }
    }

    private static void TryDelete(string p) { try { File.Delete(PathUtil.ToLong(p)); } catch { } }

    // ------------------------------------------------------------------------------------------------
    //  Recycle Bin and permanent deletion
    // ------------------------------------------------------------------------------------------------

    private static void Recycle(OperationJob job)
    {
        job.TotalItems = job.Sources.Count;
        var rest = FastRecycle.Move(job.Sources, job.Token, () => WaitIfPaused(job), p => { job.Current = System.IO.Path.GetFileName(p); Interlocked.Increment(ref job.DoneItems); });
        const int chunk = 100;
        for (int i = 0; i < rest.Count; i += chunk)
        {
            job.Token.ThrowIfCancellationRequested();
            WaitIfPaused(job);
            var part = rest.Skip(i).Take(chunk).ToList();
            job.Current = System.IO.Path.GetFileName(part[0]);
            ShellRecycle.Move(part);
            foreach (var p in part)
            {
                if (PathUtil.Exists(p)) job.RecycleFailures.Add(p);
            }
            job.DoneItems += part.Count;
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
            try
            {
                DeleteTree(p, job.Token, found => job.TotalItems += found - 1, () => Interlocked.Increment(ref job.DoneItems), (path, ex) => job.AddProblem(path, ex));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { job.AddProblem(p, ex); }
        }
    }

    /// <summary>Moves items to the Recycle Bin right now (used by "undo"). Returns those that could not be moved.</summary>
    public static List<string> RecycleNow(IReadOnlyList<string> paths)
    {
        var failed = new List<string>();
        paths = FastRecycle.Move(paths);
        if (paths.Count == 0) return failed;
        ShellRecycle.Move(paths);
        foreach (var p in paths) if (PathUtil.Exists(p)) failed.Add(p);
        return failed;
    }

    /// <summary>
    /// Deletes a file or a whole tree: files are removed by several threads at once (deleting is latency-bound), then the folders from the
    /// deepest up. Links are removed, never followed. <paramref name="found"/> receives the number of items once counted, <paramref name="deleted"/> is called per item.
    /// </summary>
    public static void DeleteTree(string path, CancellationToken ct = default, Action<int>? found = null, Action? deleted = null, Action<string, Exception>? failed = null)
    {
        string lp = PathUtil.ToLong(path);
        FileAttributes attrs;
        try { attrs = File.GetAttributes(lp); } catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return; }
        var space = new System.Collections.Concurrent.ConcurrentBag<Microsoft.Win32.SafeHandles.SafeFileHandle>();
        if ((attrs & FileAttributes.Directory) == 0) { RemoveFile(lp, space); FreeSpace(space); found?.Invoke(1); deleted?.Invoke(); return; }
        int failures = 0;   // with a "failed" callback the deletion goes on past an item that cannot be removed, and reports each one

        var dirs = new List<string>();
        var files = new List<string>();
        if ((attrs & FileAttributes.ReparsePoint) == 0)
        {
            var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, BufferSize = 64 * 1024 };
            TreeWalk.Run<string>(lp, (dir, below) =>
            {
                List<string> subs = new(), links = new(), own = new();
                foreach (var e in new System.IO.Enumeration.FileSystemEnumerable<(string Path, bool Dir, bool Reparse)>(dir,
                    (ref System.IO.Enumeration.FileSystemEntry fe) => (fe.ToFullPath(), fe.IsDirectory, (fe.Attributes & FileAttributes.ReparsePoint) != 0), opt))
                {
                    if (!e.Dir) own.Add(e.Path);
                    else if (e.Reparse) links.Add(e.Path);     // a link to a folder: removed as an (empty) folder, its target untouched
                    else subs.Add(e.Path);
                }
                lock (files) { files.AddRange(own); dirs.AddRange(subs); dirs.AddRange(links); }
                if (subs.Count > 0) below(subs);
            }, TreeWalk.WorkersFor(lp), ct);
        }
        found?.Invoke(files.Count + dirs.Count + 1);

        try
        {
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = CopyPool.Workers, CancellationToken = ct }, f =>
            {
                try { RemoveFile(f, space); }
                catch (Exception ex) when (failed != null && ex is not OperationCanceledException) { Interlocked.Increment(ref failures); failed(f, ex); }
                deleted?.Invoke();
            });
            // Folders: deepest first, the siblings of one level in parallel.
            foreach (var level in dirs.GroupBy(d => d.Count(c => c == System.IO.Path.DirectorySeparatorChar)).OrderByDescending(g => g.Key))
            {
                ct.ThrowIfCancellationRequested();
                Parallel.ForEach(level, new ParallelOptions { MaxDegreeOfParallelism = CopyPool.Workers, CancellationToken = ct }, d =>
                {
                    try { RemoveDir(d); }
                    catch (Exception ex) when (failed != null && ex is not OperationCanceledException)
                    {
                        // A folder that stays only because something inside it failed is not a problem of its own.
                        if (Volatile.Read(ref failures) == 0) failed(d, ex);
                        Interlocked.Increment(ref failures);
                    }
                    deleted?.Invoke();
                });
            }
            try { RemoveDir(lp); }
            catch (Exception ex) when (failed != null && ex is not OperationCanceledException) { if (Volatile.Read(ref failures) == 0) failed(path, ex); }
        }
        finally { FreeSpace(space); }
        deleted?.Invoke();
    }

    private const long BigFile = 16L << 20;

    /// <summary>
    /// The name goes at once. For a big file on NTFS, giving its space back is what takes time: a second handle keeps that for a background
    /// thread, once every name is gone. Nothing can be left behind: Windows closes the handle, and frees the space, even if Wander is stopped.
    /// </summary>
    private static void RemoveFile(string longPath, System.Collections.Concurrent.ConcurrentBag<Microsoft.Win32.SafeHandles.SafeFileHandle> space)
    {
        Microsoft.Win32.SafeHandles.SafeFileHandle? last = null;
        try
        {
            if (new FileInfo(longPath) is { Exists: true, Length: >= BigFile } f && (f.Attributes & FileAttributes.ReparsePoint) == 0 && FastCopy.IsInternalNtfs(longPath))
                last = File.OpenHandle(longPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch { /* the plain way */ }
        try
        {
            try { File.Delete(longPath); }
            catch (UnauthorizedAccessException)
            {
                File.SetAttributes(longPath, FileAttributes.Normal);       // read-only: clear the flag and try once more
                File.Delete(longPath);
            }
        }
        finally { if (last != null) space.Add(last); }
    }

    private static void FreeSpace(System.Collections.Concurrent.ConcurrentBag<Microsoft.Win32.SafeHandles.SafeFileHandle> space)
    {
        if (!space.IsEmpty) ThreadPool.QueueUserWorkItem(_ => { foreach (var h in space) h.Dispose(); });
    }

    private static void RemoveDir(string longPath)
    {
        try { Directory.Delete(longPath, false); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            try { File.SetAttributes(longPath, FileAttributes.Normal); } catch { }
            Directory.Delete(longPath, false);
        }
    }

    // ------------------------------------------------------------------------------------------------
    //  Immediate operations (rename, create)
    // ------------------------------------------------------------------------------------------------

    /// <summary>Renames in place. Returns an error message, or null on success.</summary>
    public static string? Rename(string fullPath, string newName)
    {
        LackedRights = Held = false;
        string? err = PathUtil.ValidateName(newName);
        if (err != null) return err;
        string dir = System.IO.Path.GetDirectoryName(fullPath) ?? "";
        string target = System.IO.Path.Combine(dir, newName);
        bool caseOnly = string.Equals(fullPath, target, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && PathUtil.Exists(target)) return Tr("An item named “{0}” already exists here.", newName);
        try
        {
            if (Directory.Exists(PathUtil.ToLong(fullPath))) PathUtil.MoveDir(PathUtil.ToLong(fullPath), PathUtil.ToLong(target));
            else File.Move(PathUtil.ToLong(fullPath), PathUtil.ToLong(target));
            return null;
        }
        catch (Exception ex)
        {
            Held = FileProblem.Win32Code(ex) is 5 or 32 or 33;
            return Describe(ex);
        }
    }

    /// <summary>The last <see cref="Rename"/> of this thread was refused in a way that a program using the item explains.</summary>
    [ThreadStatic] internal static bool Held;

    public static string? CreateFolder(string dir, out string name)
    {
        LackedRights = false;
        name = PathUtil.UniqueName(dir, Tr("New folder"), true);
        try { Directory.CreateDirectory(PathUtil.ToLong(System.IO.Path.Combine(dir, name))); return null; }
        catch (Exception ex) { return Describe(ex); }
    }

    public static string? CreateFile(string dir, out string name, string? baseName = null)
    {
        LackedRights = false;
        name = PathUtil.UniqueName(dir, baseName ?? Tr("New text document.txt"), false);
        try { using (File.Create(PathUtil.ToLong(System.IO.Path.Combine(dir, name)))) { } return null; }
        catch (Exception ex) { return Describe(ex); }
    }
}

/// <summary>A few worker threads that copy small files in parallel. The traversal (and the conflict questions) stay on one thread.</summary>
internal sealed class CopyPool : IDisposable
{
    public const long SmallFile = 4L << 20;      // up to 4 MB: parallel, no progress callback
    public const long MediumFile = 64L << 20;    // up to 64 MB: parallel too, between SSDs only (a hard disk would lose time moving its heads)
    public static readonly int Workers = Math.Clamp(Environment.ProcessorCount * 2, 4, 16);

    private readonly OperationJob _job;
    private readonly System.Collections.Concurrent.BlockingCollection<Action> _queue = new(Workers * 64);
    private readonly Task[] _tasks;
    private Exception? _canceled;
    private int _waiting;
    private readonly object _idle = new();

    public CopyPool(OperationJob job)
    {
        _job = job;
        _tasks = Enumerable.Range(0, Workers).Select(_ => Task.Factory.StartNew(Work, TaskCreationOptions.LongRunning)).ToArray();
    }

    private void Work()
    {
        foreach (var action in _queue.GetConsumingEnumerable())
        {
            try
            {
                while (!_job.PauseGate.Wait(100)) if (_job.Token.IsCancellationRequested) break;
                if (_job.Token.IsCancellationRequested) continue;
                action();
            }
            catch (OperationCanceledException e) { _canceled = e; }
            catch (Exception ex) { _job.AddError(ex.Message); }
            finally { lock (_idle) if (--_waiting == 0) Monitor.PulseAll(_idle); }
        }
    }

    public void Submit(Action copy)
    {
        _job.Token.ThrowIfCancellationRequested();
        lock (_idle) _waiting++;
        try { _queue.Add(copy, _job.Token); }  // blocks when the workers are busy: memory stays flat on millions of files
        catch { lock (_idle) _waiting--; throw; }
    }

    /// <summary>Waits until every copy given so far is over. More can be given afterwards.</summary>
    public void WaitIdle(CancellationToken ct)
    {
        lock (_idle) while (_waiting > 0) { Monitor.Wait(_idle, 100); ct.ThrowIfCancellationRequested(); }
    }

    /// <summary>Waits for every submitted copy to finish.</summary>
    public void Drain()
    {
        _queue.CompleteAdding();
        Task.WaitAll(_tasks);
        _job.Token.ThrowIfCancellationRequested();
    }

    public void Dispose()
    {
        if (!_queue.IsAddingCompleted) { _queue.CompleteAdding(); try { Task.WaitAll(_tasks, 5000); } catch { } }
        _queue.Dispose();
    }
}
