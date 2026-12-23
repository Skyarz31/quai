using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Wander.Services;

public enum FileDialogMode { Open, Save, Folder }

/// <summary>
/// The Open, Save as and Select folder windows of Windows (the common file dialog that programs like Chrome show inside
/// their own process) are replaced by Wander's own window while Wander runs. Nothing is injected into the program and nothing
/// is written to the system: the Windows window is made transparent while its program still builds it, so it never flashes, then moved out of sight. Wander shows its own in the same place, and when the
/// user confirms, Wander types the chosen path into the hidden window and presses its button, as a person would.
/// Cancel presses its Cancel button. "Use the Windows window" puts it back where it was.
/// Programs running as administrator are out of reach of the normal Wander: its administrator companion runs this same class for them,
/// when the user turned it on (see AdminCompanion). Left alone in any case: the old
/// style dialogs and any window that does not look exactly like the common file dialog.
/// </summary>
public static class DialogCatcher
{
    /// <summary>A Windows file dialog that was just hidden; Wander must show its own window for it. Comes from the thread that watches.</summary>
    public static event Action<NativeFileDialog>? Caught;

    private static IntPtr _hook;
    private static WinEventProc? _proc;
    private static Dispatcher? _thread;
    private static readonly object Gate = new();      // the two lists below are also used by the window that gives a dialog back
    private static readonly HashSet<IntPtr> Seen = new();
    /// <summary>Windows made transparent.</summary>
    private static readonly HashSet<IntPtr> Concealed = new();

    public static bool Running => _thread != null;

    /// <summary>Bench: only the dialogs of this process (the test program), never the user's.</summary>
    internal static uint OnlyProcess;
    /// <summary>The administrator companion: only the programs that run as administrator (the others are for the normal Wander).</summary>
    internal static Func<uint, bool>? Filter;

    /// <summary>Starts watching, on a thread of its own: a busy Wander window never delays the hiding.</summary>
    public static void Start()
    {
        if (_thread != null) return;
        var ready = new System.Threading.ManualResetEventSlim();
        var t = new System.Threading.Thread(() =>
        {
            _thread = Dispatcher.CurrentDispatcher;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(_thread));
            _proc = OnEvent;
            _hook = SetWinEventHook(EVENT_OBJECT_CREATE, EVENT_OBJECT_SHOW, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            ready.Set();
            Dispatcher.Run();
            UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
            List<IntPtr> undecided;
            lock (Gate) undecided = Concealed.Where(h => !Seen.Contains(h)).ToList();
            foreach (var h in undecided) Reveal(h);
        }) { IsBackground = true, Name = "dialog-catcher", Priority = System.Threading.ThreadPriority.AboveNormal };
        t.SetApartmentState(System.Threading.ApartmentState.STA);
        t.Start();
        ready.Wait(2000);
    }

    /// <summary>Stops watching. The windows Wander already took over stay its own until the user answers.</summary>
    public static void Stop()
    {
        var d = _thread;
        if (d == null) return;
        _thread = null;
        var t = d.Thread;
        d.InvokeShutdown();
        t.Join(1000);
    }

    /// <summary>Gives a window back to Windows: visible again, and never taken again.</summary>
    internal static void Ignore(IntPtr hwnd)
    {
        lock (Gate) Seen.Add(hwnd);
        Reveal(hwnd);
    }

    private static bool WasSeen(IntPtr hwnd) { lock (Gate) return Seen.Contains(hwnd); }

    private static bool Ours(IntPtr hwnd)
    {
        if (OnlyProcess == 0 && Filter == null) return true;
        GetWindowThreadProcessId(hwnd, out uint pid);
        return (OnlyProcess == 0 || pid == OnlyProcess) && (Filter == null || Filter(pid));
    }

    /// <summary>Transparent at once. Only a window that already has the file view of the common file dialog inside: message boxes are never touched.</summary>
    private static void Conceal(IntPtr hwnd, bool question = false)
    {
        lock (Gate) if (Concealed.Contains(hwnd)) return;
        long style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE);
        if ((style & WS_EX_LAYERED) != 0) return;                                              // the program uses this itself
        SetWindowLongPtrW(hwnd, GWL_EXSTYLE, (IntPtr)(style | WS_EX_LAYERED));
        if ((GetWindowLongPtrW(hwnd, GWL_EXSTYLE) & WS_EX_LAYERED) == 0) return;               // refused: a program running as administrator
        HiddenWindows.Mark(hwnd);
        SetLayeredWindowAttributes(hwnd, 0, 0, LWA_ALPHA);
        lock (Gate) Concealed.Add(hwnd);
        if (!question) _ = RevealIfUnusedAsync(hwnd);
    }

    /// <summary>The dialogs that are being given an answer: a question Windows asks about it stays out of sight until Wander has dealt with it.</summary>
    private static readonly HashSet<IntPtr> Answering = new();
    internal static void BeginAnswer(IntPtr dialog) { lock (Gate) Answering.Add(dialog); }
    internal static void EndAnswer(IntPtr dialog) { lock (Gate) Answering.Remove(dialog); }

    private static void Reveal(IntPtr hwnd)
    {
        lock (Gate) if (!Concealed.Remove(hwnd)) return;
        HiddenWindows.Unmark(hwnd);
        HiddenWindows.ShowAgain(hwnd);
    }

    /// <summary>A dialog Wander did not take must never stay invisible.</summary>
    private static async Task RevealIfUnusedAsync(IntPtr hwnd)
    {
        await Task.Delay(3000);
        if (!WasSeen(hwnd)) Reveal(hwnd);
    }

    private static void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || hwnd == IntPtr.Zero || ev is not (EVENT_OBJECT_CREATE or EVENT_OBJECT_SHOW)) return;
        string cls = OtherWindow.ClassOf(hwnd);
        if (ev == EVENT_OBJECT_CREATE)
        {
            // Windows gives the numbers of closed windows to new ones
            if (cls == "#32770")
            {
                bool question;
                lock (Gate) { Seen.Remove(hwnd); Concealed.Remove(hwnd); question = Answering.Contains(OtherWindow.GetWindow(hwnd, 4 /* GW_OWNER */)); }
                if (question) Conceal(hwnd, question: true);
                return;
            }
            if (cls != "DUIViewWndClassName") return;
            // the file view has just been put in a dialog that is not shown yet: the moment to make it transparent
            IntPtr dialog = GetAncestor(hwnd, 2 /* GA_ROOT */);
            if (dialog != IntPtr.Zero && OtherWindow.ClassOf(dialog) == "#32770" && !WasSeen(dialog) && Ours(dialog)) Conceal(dialog);
            return;
        }
        if (cls != "#32770" || GetAncestor(hwnd, 2) != hwnd || WasSeen(hwnd) || !Ours(hwnd)) return;
        lock (Gate) if (Seen.Count > 512) Seen.IntersectWith(Concealed);
        if (OtherWindow.Descendants(hwnd).Any(h => OtherWindow.ClassOf(h) == "DUIViewWndClassName")) Conceal(hwnd);
        _ = TakeOverAsync(hwnd);
    }

    private static async Task TakeOverAsync(IntPtr hwnd)
    {
        // the dialog builds its parts as it appears: look at once, then a few more times
        bool taken = false;
        try
        {
            foreach (int wait in new[] { 0, 10, 15, 25, 50, 100, 200 })
            {
                if (wait > 0) await Task.Delay(wait);
                if (!IsWindow(hwnd) || WasSeen(hwnd)) { taken = true; return; }
                var d = NativeFileDialog.TryRead(hwnd);
                if (d == null) continue;
                lock (Gate) Seen.Add(hwnd);
                if (!d.Hide()) return;                       // a program running as administrator: Windows keeps it
                await d.ReadFolderAsync();
                taken = true;
                Caught?.Invoke(d);
                _ = Task.Run(HiddenWindows.StartGuard);      // after: the user waits for the window, not for the guard
                return;
            }
        }
        finally { if (!taken) Reveal(hwnd); }
    }

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_LAYERED = 0x80000;
    private const uint LWA_ALPHA = 2;
    [DllImport("user32.dll")] private static extern long GetWindowLongPtrW(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtrW(IntPtr h, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    private const uint EVENT_OBJECT_CREATE = 0x8000, EVENT_OBJECT_SHOW = 0x8002, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
}

/// <summary>One Windows file dialog, read and driven from outside through its standard controls.</summary>
public sealed class NativeFileDialog
{
    /// <summary>Bench: when each step was reached, in ms after the Windows window was found.</summary>
    internal readonly System.Text.StringBuilder Steps = new();
    private readonly long _from = System.Diagnostics.Stopwatch.GetTimestamp();
    internal void Step(string name) { lock (Steps) Steps.Append(' ').Append(name).Append('=').Append((int)System.Diagnostics.Stopwatch.GetElapsedTime(_from).TotalMilliseconds); }

    public IntPtr Hwnd { get; }
    public FileDialogMode Mode { get; }
    public string Title { get; }
    public string OkText { get; }
    public string FileName { get; }
    public string Folder { get; private set; } = "";
    /// <summary>The file types the program offers ("PDF (*.pdf)"), with their patterns, and the one chosen.</summary>
    public List<(string Label, string[] Patterns)> Types { get; } = new();
    public int TypeIndex { get; }
    public uint ProcessId { get; }
    /// <summary>Where the Windows window was, in screen pixels: Wander's window takes its place.</summary>
    public OtherWindow.RECT Bounds { get; }

    private readonly IntPtr _nameEdit, _ok, _address, _types;

    private NativeFileDialog(IntPtr hwnd, FileDialogMode mode, IntPtr nameEdit, IntPtr ok, IntPtr address, IntPtr types)
    {
        Hwnd = hwnd; Mode = mode; _nameEdit = nameEdit; _ok = ok; _address = address;
        Title = OtherWindow.Text(hwnd);
        OkText = OtherWindow.Text(ok).Replace("&", "");
        FileName = OtherWindow.Text(nameEdit);
        OtherWindow.GetWindowRect(hwnd, out var r); Bounds = r;
        OtherWindow.GetWindowThreadProcessId(hwnd, out uint pid); ProcessId = pid;
        _types = types;
        if (types != IntPtr.Zero)
        {
            foreach (string label in OtherWindow.ListOf(types)) Types.Add((label, Patterns(label)));
            TypeIndex = OtherWindow.ChosenIn(types);
        }
        Options = DialogOption.Read(OtherWindow.Descendants(hwnd), h => h == types || h == nameEdit || h == OtherWindow.GetParent(nameEdit), out bool more);
        HasMoreOptions = more;
    }

    /// <summary>What the program itself added to its window (a box to tick, a list such as the encoding of Notepad): shown in Wander's window too.</summary>
    public List<DialogOption> Options { get; }
    /// <summary>It also added something Wander cannot show (a button, a field).</summary>
    public bool HasMoreOptions { get; }

    /// <summary>The patterns in the last parentheses of "PDF (*.pdf;*.PDF)"; none means every file.</summary>
    internal static string[] Patterns(string label)
    {
        int a = label.LastIndexOf('('), b = label.LastIndexOf(')');
        if (a < 0 || b < a) return Array.Empty<string>();
        var p = label[(a + 1)..b].Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Contains('*') || x.Contains('.')).ToArray();
        return p.Any(x => x == "*" || x == "*.*") ? Array.Empty<string>() : p;
    }

    /// <summary>
    /// A common file dialog, or null. Recognised by the parts every one has: the shell view, OK and Cancel, and the name
    /// field of its kind (folder: Edit 1152; open: ComboBoxEx32 1148; save as: the combo box in the view's lower part).
    /// </summary>
    internal static NativeFileDialog? TryRead(IntPtr hwnd)
    {
        var all = OtherWindow.Descendants(hwnd);
        if (!all.Any(h => OtherWindow.ClassOf(h) == "DUIViewWndClassName") || !all.Any(h => OtherWindow.ClassOf(h) == "SHELLDLL_DefView")) return null;
        IntPtr ok = OtherWindow.GetDlgItem(hwnd, 1), cancel = OtherWindow.GetDlgItem(hwnd, 2);
        if (ok == IntPtr.Zero || cancel == IntPtr.Zero) return null;
        IntPtr address = all.FirstOrDefault(h => OtherWindow.ClassOf(h) == "ToolbarWindow32" && OtherWindow.ClassOf(OtherWindow.GetParent(h)) == "Breadcrumb Parent");
        IntPtr folderEdit = OtherWindow.GetDlgItem(hwnd, 1152);
        if (folderEdit != IntPtr.Zero && OtherWindow.ClassOf(folderEdit) == "Edit")
            return new NativeFileDialog(hwnd, FileDialogMode.Folder, folderEdit, ok, address, IntPtr.Zero);
        IntPtr openCombo = OtherWindow.GetDlgItem(hwnd, 1148);
        if (openCombo != IntPtr.Zero && OtherWindow.ClassOf(openCombo) == "ComboBoxEx32")
        {
            IntPtr edit = OtherWindow.Descendants(openCombo).FirstOrDefault(h => OtherWindow.ClassOf(h) == "Edit");
            if (edit == IntPtr.Zero) return null;
            IntPtr types = OtherWindow.GetDlgItem(hwnd, 1136);
            return new NativeFileDialog(hwnd, FileDialogMode.Open, edit, ok, address, types != IntPtr.Zero && OtherWindow.ClassOf(types) == "ComboBox" ? types : IntPtr.Zero);
        }
        // save as: the name and type boxes live inside the view (FloatNotifySink > ComboBox [> Edit])
        var combos = all.Where(h => OtherWindow.ClassOf(h) == "ComboBox" && OtherWindow.ClassOf(OtherWindow.GetParent(h)) == "FloatNotifySink").ToList();
        IntPtr nameCombo = combos.FirstOrDefault(c => OtherWindow.Descendants(c).Any(e => OtherWindow.ClassOf(e) == "Edit"));
        if (nameCombo == IntPtr.Zero) return null;
        IntPtr nameEdit = OtherWindow.Descendants(nameCombo).First(e => OtherWindow.ClassOf(e) == "Edit");
        // the types are as wide as the name; a narrower list was added by the program (an encoding...)
        int nameWidth = OtherWindow.WidthOf(nameCombo);
        IntPtr typeCombo = combos.FirstOrDefault(c => c != nameCombo && OtherWindow.WidthOf(c) * 10 >= nameWidth * 6);
        return new NativeFileDialog(hwnd, FileDialogMode.Save, nameEdit, ok, address, typeCombo);
    }

    /// <summary>Moves the Windows window out of sight. False when Windows refuses (a program running as administrator).</summary>
    internal bool Hide()
    {
        HiddenWindows.MarkPlace(Hwnd, Bounds.Left, Bounds.Top);
        return OtherWindow.SetWindowPos(Hwnd, IntPtr.Zero, -32000, -32000, 0, 0, 0x1 | 0x4 | 0x10 /* NOSIZE|NOZORDER|NOACTIVATE */);
    }

    /// <summary>Puts the Windows window back where it was, in front, and leaves it to the user (with its message, if it shows one).</summary>
    public void Restore()
    {
        DialogCatcher.Ignore(Hwnd);
        var b = Bounds;
        OtherWindow.SetWindowPos(Hwnd, IntPtr.Zero, b.Left, b.Top, 0, 0, 0x1 | 0x4);
        if (Message != IntPtr.Zero && OtherWindow.IsWindow(Message))
        {
            DialogCatcher.Ignore(Message);
            OtherWindow.GetWindowRect(Message, out var m);
            int w = m.Right - m.Left, h = m.Bottom - m.Top;
            OtherWindow.SetWindowPos(Message, IntPtr.Zero, b.Left + (b.Right - b.Left - w) / 2, b.Top + (b.Bottom - b.Top - h) / 2, 0, 0, 0x1 | 0x4);
            OtherWindow.SetForegroundWindow(Message);
        }
        else OtherWindow.SetForegroundWindow(Hwnd);
    }

    /// <summary>A message Windows showed after the choice was handed to it (an invalid name...), still open.</summary>
    private IntPtr Message;

    public bool Alive => OtherWindow.IsWindow(Hwnd);

    /// <summary>The program accepts several files. Asked to the list of the Windows window; true when it does not say.</summary>
    internal bool TakesSeveral()
    {
        if (Mode != FileDialogMode.Open) return false;
        try
        {
            IntPtr view = OtherWindow.Descendants(Hwnd).FirstOrDefault(h => OtherWindow.ClassOf(h) == "DirectUIHWND" && OtherWindow.ClassOf(OtherWindow.GetParent(h)) == "SHELLDLL_DefView");
            if (view == IntPtr.Zero) return true;
            var list = System.Windows.Automation.AutomationElement.FromHandle(view).FindFirst(System.Windows.Automation.TreeScope.Subtree,
                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.List));
            return list?.GetCurrentPropertyValue(System.Windows.Automation.SelectionPattern.CanSelectMultipleProperty) is not false;
        }
        catch { return true; }
    }

    /// <summary>The folder the window shows ("Address: C:\…", or the name of a known folder such as Downloads).</summary>
    private bool _told;
    internal async Task ReadFolderAsync()
    {
        for (int i = 0; i < 75; i++)      // a long wait between two looks would show in every dialog
        {
            string told = _address == IntPtr.Zero ? "" : OtherWindow.Text(_address);
            if (i == 0 || told.Length > 0 && !_told) { _told = told.Length > 0; Step(_told ? "address" : "no-address"); }
            string f = FolderFromAddress(told);
            if (f.Length > 0) { Folder = f; Step("folder"); return; }
            await Task.Delay(8);
        }
        Folder = KnownFolders().FirstOrDefault(k => k.Name == "Downloads").Path ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    internal static string FolderFromAddress(string address)
    {
        int c = address.IndexOf(':');
        // "Adresse : C:\x" / "Address: C:\x": the label ends at the first colon followed by a space
        while (c >= 0 && c + 1 < address.Length && !char.IsWhiteSpace(address[c + 1])) c = address.IndexOf(':', c + 1);
        string v = (c >= 0 ? address[(c + 1)..] : address).Trim().Trim('\u00a0').Trim();
        if (v.Length == 0) return "";
        if (Path.IsPathRooted(v) && Directory.Exists(v)) return v;
        foreach (var k in KnownFolders())
            if (string.Equals(k.Display, v, StringComparison.CurrentCultureIgnoreCase) && Directory.Exists(k.Path)) return k.Path;
        return "";
    }

    private static List<(string Name, string Path, string Display)>? _known;
    private static List<(string Name, string Path, string Display)> KnownFolders()
    {
        if (_known != null) return _known;
        var l = new List<(string, string, string)>();
        void Add(string name, string guid)
        {
            try
            {
                var g = new Guid(guid);
                if (OtherWindow.SHGetKnownFolderPath(ref g, 0, IntPtr.Zero, out var p) != 0) return;
                string path = Marshal.PtrToStringUni(p) ?? ""; Marshal.FreeCoTaskMem(p);
                if (path.Length > 0) l.Add((name, path, OtherWindow.DisplayName(path)));
            }
            catch { }
        }
        Add("Downloads", "374DE290-123F-4565-9164-39C4925E467B");
        Add("Desktop", "B4BFCC3A-DB2C-424C-B029-7FE99A87C641");
        Add("Documents", "FDD39AD0-238F-46AF-ADB4-6C85480369C7");
        Add("Pictures", "33E28130-4E1E-4676-835A-98395C3BC3BB");
        Add("Music", "4BD8D571-6D19-48D3-BE97-422220080E43");
        Add("Videos", "18989B1D-99B5-455B-841C-AB7C74E4DDFC");
        Add("Profile", "5E6C858F-0E22-4760-9AFE-EA3317B67173");
        foreach (var v in new[] { "OneDrive", "OneDriveCommercial", "OneDriveConsumer" })
            if (Environment.GetEnvironmentVariable(v) is { Length: > 0 } od && Directory.Exists(od)) l.Add((v, od, OtherWindow.DisplayName(od)));
        return _known = l;
    }

    /// <summary>
    /// Presses Cancel in the Windows window: the program gets "canceled", as if the user had clicked it. First back in the place of Wander's window, still
    /// transparent: Windows remembers where a dialog was closed, and would open the next one of this program in the corner of another screen.
    /// </summary>
    public void Cancel(IntPtr cover = default)
    {
        PutBehind(cover);
        IntPtr cancel = OtherWindow.GetDlgItem(Hwnd, 2);
        OtherWindow.PostMessageW(Hwnd, 0x111 /* WM_COMMAND */, (IntPtr)2, cancel);
    }

    /// <summary>
    /// Types the path into the Windows window's name box and presses its button, as a person would.
    /// True once the window has closed (the program has the path). False if Windows shows a message instead
    /// (the caller then gives the window back to the user); the "replace it?" question is answered Yes when
    /// <paramref name="overwriteConfirmed"/>, since Wander already asked.
    /// </summary>
    /// <param name="type">The file type chosen in Wander: programs such as Word or Paint go by it, not by the extension.</param>
    public Task<bool> SubmitAsync(string text, bool overwriteConfirmed, IntPtr cover = default, int type = -1) => Task.Run(async () =>
    {
        // on another thread: a program that is busy would freeze the whole of Wander
        DialogCatcher.BeginAnswer(Hwnd);
        try { return await AnswerAsync(text, overwriteConfirmed, cover, type).ConfigureAwait(false); }
        finally { DialogCatcher.EndAnswer(Hwnd); }
    });

    /// <summary>Exactly where Wander's window is: a question Windows asks then opens there, never in the middle of another screen.</summary>
    private void PutBehind(IntPtr cover)
    {
        if (cover != IntPtr.Zero && OtherWindow.GetWindowRect(cover, out var c))
            OtherWindow.SetWindowPos(Hwnd, cover, c.Left, c.Top, c.Right - c.Left, c.Bottom - c.Top, 0x10 /* NOACTIVATE */);
    }

    private async Task<bool> AnswerAsync(string text, bool overwriteConfirmed, IntPtr cover, int type)
    {
        PutBehind(cover);
        if (type >= 0 && type != TypeIndex && _types != IntPtr.Zero)
        {
            OtherWindow.Choose(_types, type);
            // the dialog has just changed the name itself: typed over it as a person would, or it keeps its own
            OtherWindow.Send(_nameEdit, 0xC5 /* EM_SETLIMITTEXT */, (IntPtr)32000, IntPtr.Zero);
            OtherWindow.Send(_nameEdit, 0xB1 /* EM_SETSEL */, IntPtr.Zero, (IntPtr)(-1));
            if (!OtherWindow.Send(_nameEdit, 0xC2 /* EM_REPLACESEL */, (IntPtr)1, text)) return false;
        }
        else if (!OtherWindow.Send(_nameEdit, 0x000C /* WM_SETTEXT */, IntPtr.Zero, text)) return false;
        OtherWindow.PostMessageW(Hwnd, 0x111, (IntPtr)1 /* IDOK, BN_CLICKED */, _ok);
        var answered = new HashSet<IntPtr>();
        int since = 0;
        for (int i = 0; i < 200; i++)
        {
            await Task.Delay(15).ConfigureAwait(false);
            if (!OtherWindow.IsWindow(Hwnd)) return true;
            IntPtr box = OtherWindow.OwnedPopup(Hwnd);
            if (box == IntPtr.Zero) continue;
            if (answered.Contains(box))
            {
                if (++since < 40) continue;
                Message = box;       // not the question it was taken for, and it is still there: for the user
                return false;
            }
            // Windows' own question: out of sight at once (its owner is out of sight, so it would appear in the middle of the main screen)
            OtherWindow.SetWindowPos(box, IntPtr.Zero, -32000, -32000, 0, 0, 0x1 | 0x4 | 0x10);
            if (overwriteConfirmed)
            {
                // "Confirm Save As ... Do you want to replace it?": a task dialog (TDM_CLICK_BUTTON), or an old message box (WM_COMMAND)
                answered.Add(box);
                OtherWindow.PostMessageW(box, 0x400 + 102 /* TDM_CLICK_BUTTON */, (IntPtr)6 /* IDYES */, IntPtr.Zero);
                IntPtr yes = OtherWindow.GetDlgItem(box, 6);
                if (yes != IntPtr.Zero) OtherWindow.PostMessageW(box, 0x111, (IntPtr)6, yes);
                overwriteConfirmed = false; since = 0;
                continue;
            }
            Message = box;
            return false;
        }
        return !OtherWindow.IsWindow(Hwnd);
    }

    /// <summary>Opening several files: the window is first taken to their folder, then given their names in quotes.</summary>
    public Task<bool> SubmitManyAsync(string folder, IReadOnlyList<string> names, IntPtr cover = default, int type = -1) => Task.Run(async () =>
    {
        PutBehind(cover);
        if (!OtherWindow.Send(_nameEdit, 0x000C, IntPtr.Zero, folder)) return false;
        OtherWindow.PostMessageW(Hwnd, 0x111, (IntPtr)1, _ok);
        for (int i = 0; i < 30; i++)
        {
            await Task.Delay(60).ConfigureAwait(false);
            if (!OtherWindow.IsWindow(Hwnd)) return false;
            if (string.Equals(FolderFromAddress(OtherWindow.Text(_address)), folder, StringComparison.OrdinalIgnoreCase)) break;
        }
        return await SubmitAsync(string.Join(" ", names.Select(n => "\"" + n + "\"")), false, cover, type).ConfigureAwait(false);
    });
}

/// <summary>The few Win32 calls used on the windows of other programs (messages every standard control understands).</summary>
public static class OtherWindow
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

    public static string ClassOf(IntPtr h)
    {
        var sb = new StringBuilder(64);
        return GetClassNameW(h, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    /// <summary>The text of a control of another program (WM_GETTEXT, with a timeout: a program that hangs never blocks Wander).</summary>
    public static string Text(IntPtr h)
    {
        if (h == IntPtr.Zero) return "";
        var sb = new StringBuilder(1024);
        return SendMessageTimeoutW(h, 0x000D, (IntPtr)sb.Capacity, sb, 2 /* SMTO_ABORTIFHUNG */, 500, out _) == IntPtr.Zero ? "" : sb.ToString();
    }

    public static List<IntPtr> Descendants(IntPtr parent)
    {
        var l = new List<IntPtr>();
        EnumChildWindows(parent, (h, _) => { l.Add(h); return true; }, IntPtr.Zero);
        return l;
    }

    /// <summary>A visible message box (#32770) owned by this window, or zero.</summary>
    public static IntPtr OwnedPopup(IntPtr owner)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (GetWindow(h, 4 /* GW_OWNER */) == owner && IsWindowVisible(h) && ClassOf(h) == "#32770") { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static string DisplayName(string path)
    {
        var info = new Wander.Native.NativeMethods.SHFILEINFO();
        Wander.Native.NativeMethods.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<Wander.Native.NativeMethods.SHFILEINFO>(), 0x200 /* SHGFI_DISPLAYNAME */);
        return info.szDisplayName ?? "";
    }

    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeoutW(IntPtr h, uint msg, IntPtr w, StringBuilder l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeoutW(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeoutW(IntPtr h, uint msg, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);

    /// <summary>The answer to a message, or -1 when the program does not answer.</summary>
    public static long Ask(IntPtr h, uint msg, IntPtr w, IntPtr l) => SendMessageTimeoutW(h, msg, w, l, 2 /* SMTO_ABORTIFHUNG */, 500, out var r) == IntPtr.Zero ? -1 : (long)r;
    /// <summary>Changes something in a control of another program. A program that is busy has ten seconds. False: it did not take it.</summary>
    public static bool Send(IntPtr h, uint msg, IntPtr w, IntPtr l) => SendMessageTimeoutW(h, msg, w, l, 0, 10_000, out _) != IntPtr.Zero;
    public static bool Send(IntPtr h, uint msg, IntPtr w, string l) => SendMessageTimeoutW(h, msg, w, l, 0, 10_000, out _) != IntPtr.Zero;

    /// <summary>The lines of a drop-down list (64 at most).</summary>
    public static List<string> ListOf(IntPtr combo)
    {
        var lines = new List<string>();
        long n = Ask(combo, 0x146 /* CB_GETCOUNT */, IntPtr.Zero, IntPtr.Zero);
        for (int i = 0; i < n && i < 64; i++)
        {
            long len = Ask(combo, 0x149 /* CB_GETLBTEXTLEN */, (IntPtr)i, IntPtr.Zero);
            var sb = new StringBuilder((int)Math.Clamp(len, 0, 32000) + 2);
            if (len > 0 && len <= 32000) SendMessageTimeoutW(combo, 0x148 /* CB_GETLBTEXT */, (IntPtr)i, sb, 2, 500, out _);
            lines.Add(sb.ToString());       // an empty line keeps its place: the numbers must stay those of the program
        }
        return lines;
    }

    public static int ChosenIn(IntPtr combo) => (int)Math.Max(0, Ask(combo, 0x147 /* CB_GETCURSEL */, IntPtr.Zero, IntPtr.Zero));

    /// <summary>Chooses a line of a drop-down list and tells the program, as a click does.</summary>
    public static void Choose(IntPtr combo, int index)
    {
        Send(combo, 0x14E /* CB_SETCURSEL */, (IntPtr)index, IntPtr.Zero);
        IntPtr parent = GetParent(combo);
        int id = GetDlgCtrlID(combo);
        foreach (int what in new[] { 1 /* CBN_SELCHANGE */, 9 /* CBN_SELENDOK */ }) Send(parent, 0x111, (IntPtr)(what << 16 | id & 0xFFFF), combo);
    }

    public static int WidthOf(IntPtr h) => GetWindowRect(h, out var r) ? r.Right - r.Left : 0;
    public static long StyleOf(IntPtr h) => GetWindowLongPtrW(h, -16);
    [DllImport("user32.dll")] private static extern long GetWindowLongPtrW(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr h, int id);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("shell32.dll")] public static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}
