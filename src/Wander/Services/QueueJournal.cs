using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wander.Services;

public sealed record JournalEntry(string Id, string Kind, List<string> Sources, string DestDir)
{
    /// <summary>Files being written under a temporary name (see <see cref="QueueJournal.TempFor"/>).</summary>
    public List<string>? Temps { get; set; }
}

[JsonSerializable(typeof(List<JournalEntry>))]
internal sealed partial class JournalJson : JsonSerializerContext { }

/// <summary>
/// Write-ahead journal of the file operation queue, one file per running Wander process (<c>%APPDATA%\Wander\queue\&lt;pid&gt;.json</c>).
/// A job is recorded when it is queued and removed when it ends. If Wander is killed or the PC loses power in between,
/// the next start finds the stale file of the dead process and offers to resume its jobs. Only paths and the operation kind are stored.
/// </summary>
public sealed class QueueJournal
{
    private readonly string _dir, _file;
    private readonly object _gate = new();
    private readonly List<JournalEntry> _entries = new();
    private readonly List<string> _staleFiles = new();

    /// <summary>Jobs found on disk at construction that belonged to a process that no longer runs.</summary>
    public IReadOnlyList<JournalEntry> Previous { get; }

    /// <summary>When false (test and --secondary modes) nothing is written to the user's data folder.</summary>
    public bool Enabled { get; set; } = true;

    public QueueJournal(string? dir = null, Func<int, bool>? isAlive = null)
    {
        _dir = dir ?? Path.Combine(Wander.Core.AppSettings.Dir, "queue");
        _file = Path.Combine(_dir, Environment.ProcessId + ".json");
        isAlive ??= PidAlive;
        var previous = new List<JournalEntry>();
        try
        {
            if (Directory.Exists(_dir))
                foreach (var f in Directory.GetFiles(_dir, "*.json"))
                {
                    if (f == _file) continue;
                    if (int.TryParse(Path.GetFileNameWithoutExtension(f), out int pid) && isAlive(pid)) continue; // another live Wander window
                    try { previous.AddRange(JsonSerializer.Deserialize(File.ReadAllText(f), JournalJson.Default.ListJournalEntry) ?? new()); } catch { }
                    _staleFiles.Add(f);
                }
        }
        catch { }
        Previous = previous;
    }

    private static bool PidAlive(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return !p.HasExited && (p.ProcessName.StartsWith("Wander", StringComparison.OrdinalIgnoreCase) || p.ProcessName.StartsWith("Quai", StringComparison.OrdinalIgnoreCase)); }
        catch { return false; }
    }

    public void Add(JournalEntry e) { lock (_gate) { _entries.Add(e); Save(); } }
    public void Remove(string id) { lock (_gate) { _entries.RemoveAll(x => x.Id == id); Save(); } }

    /// <summary>A big file, or one that replaces another, is written under this name until it is complete.</summary>
    internal static string TempFor(string dest)
    {
        string end = ".wander-" + Guid.NewGuid().ToString("N")[..8] + ".tmp", name = Path.GetFileName(dest);
        return Path.Combine(Path.GetDirectoryName(dest)!, (name.Length + end.Length > 255 ? name[..(255 - end.Length)] : name) + end);
    }

    internal void Writing(string id, string temp, bool begun)
    {
        lock (_gate)
        {
            if (_entries.Find(x => x.Id == id) is not { } e) return;
            if (begun) (e.Temps ??= new()).Add(temp); else e.Temps?.Remove(temp);
            Save();
        }
    }

    /// <summary>Deletes the unfinished files of interrupted jobs. Only names Wander itself makes: their originals are where they were.</summary>
    internal static void RemoveUnfinished(IEnumerable<JournalEntry> jobs)
    {
        foreach (var temp in jobs.SelectMany(j => j.Temps ?? new()))
            if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(temp), @"\.wander-[0-9a-f]{8}\.tmp$"))
                try { File.Delete(Wander.Core.PathUtil.ToLong(temp)); } catch { }
    }

    /// <summary>Forgets the previous runs' jobs once they have been resumed or discarded.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            if (!Enabled) return;
            foreach (var f in _staleFiles) { try { File.Delete(f); } catch { } }
            _staleFiles.Clear();
        }
    }

    private void Save()
    {
        if (!Enabled) return;
        try
        {
            if (_entries.Count == 0) { if (File.Exists(_file)) File.Delete(_file); return; }
            Directory.CreateDirectory(_dir);
            string tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_entries, JournalJson.Default.ListJournalEntry));
            File.Move(tmp, _file, true);
        }
        catch { /* a journal that cannot be written must never block a copy */ }
    }
}
