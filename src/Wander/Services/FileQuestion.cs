using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Wander.Services;

/// <summary>
/// What Wander's Open, Save as and Select folder window is asked: by another program, through the Windows window it opened
/// (<see cref="NativeFileDialog"/>), or by Wander itself (<see cref="OwnQuestion"/>), without any window of Windows.
/// </summary>
public abstract class FileQuestion
{
    /// <summary>Bench: when each step was reached, in ms after the question was found.</summary>
    internal readonly System.Text.StringBuilder Steps = new();
    private readonly long _from = System.Diagnostics.Stopwatch.GetTimestamp();
    internal void Step(string name) { lock (Steps) Steps.Append(' ').Append(name).Append('=').Append((int)System.Diagnostics.Stopwatch.GetElapsedTime(_from).TotalMilliseconds); }

    /// <summary>The window Wander's must stay in front of.</summary>
    public IntPtr Hwnd { get; protected init; }
    public FileDialogMode Mode { get; protected init; }
    public string Title { get; protected init; } = "";
    public string OkText { get; protected init; } = "";
    public string FileName { get; protected init; } = "";
    public string Folder { get; protected set; } = "";
    /// <summary>The file types offered ("PDF (*.pdf)"), with their patterns, and the one chosen.</summary>
    public List<(string Label, string[] Patterns)> Types { get; } = new();
    public int TypeIndex { get; protected init; }
    public uint ProcessId { get; protected init; }
    /// <summary>Where the window should be, in screen pixels.</summary>
    public OtherWindow.RECT Bounds { get; protected init; }
    /// <summary>What the program itself added to its window (a box to tick, a list such as the encoding of Notepad): shown in Wander's window too.</summary>
    public List<DialogOption> Options { get; protected init; } = new();
    /// <summary>It also added something Wander cannot show (a button, a field).</summary>
    public bool HasMoreOptions { get; protected init; }

    /// <summary>Somebody still waits for the answer.</summary>
    public abstract bool Alive { get; }
    internal abstract bool TakesSeveral();
    public abstract void Cancel(IntPtr cover = default);
    /// <summary>Wander cannot answer: the Windows window comes back, when there is one.</summary>
    public abstract void Restore();
    public abstract Task<bool> SubmitAsync(string text, bool overwriteConfirmed, IntPtr cover = default, int type = -1);
    public abstract Task<bool> SubmitManyAsync(string folder, IReadOnlyList<string> names, IntPtr cover = default, int type = -1);
}

/// <summary>A file or a folder Wander itself needs (an app, a settings file, a folder to compare…).</summary>
internal sealed class OwnQuestion : FileQuestion
{
    /// <summary>What was chosen, or null.</summary>
    public string? Choice { get; private set; }

    public OwnQuestion(FileDialogMode mode, IntPtr over, OtherWindow.RECT bounds, string title, string ok, string fileName, string folder, IEnumerable<(string, string[])> types)
    {
        Mode = mode; Hwnd = over; Bounds = bounds; Title = title; OkText = ok; FileName = fileName; Folder = folder;
        ProcessId = (uint)Environment.ProcessId;
        Types.AddRange(types);
    }

    public override bool Alive => true;
    internal override bool TakesSeveral() => false;
    public override void Cancel(IntPtr cover = default) { }
    public override void Restore() { }
    public override Task<bool> SubmitAsync(string text, bool overwriteConfirmed, IntPtr cover = default, int type = -1) { Choice = text; return Task.FromResult(true); }
    public override Task<bool> SubmitManyAsync(string folder, IReadOnlyList<string> names, IntPtr cover = default, int type = -1) => Task.FromResult(false);
}
