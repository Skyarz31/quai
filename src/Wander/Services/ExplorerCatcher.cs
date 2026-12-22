using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// When Wander is the default folder handler, some programs still open the Windows Explorer: they run
/// <c>explorer.exe "C:\folder"</c> or <c>explorer.exe /select,"file"</c> themselves, or call SHOpenFolderAndSelectItems,
/// which never look at the default folder handler. While Wander runs, such a new Explorer folder window is made transparent as soon as
/// Windows creates it, then closed, and the folder opens in Wander with the same item selected. A window that is not for Wander reappears.
/// Only new windows showing a folder on the disk, Home, This PC, the Recycle Bin or Network: the desktop, the taskbar, the Control
/// Panel and the Explorer windows that were already open are never touched. explorer.exe itself is never changed. Nothing is written.
/// </summary>
public static class ExplorerCatcher
{
    /// <summary>A folder (and the name of the item to select, or null) that an Explorer window was about to show.</summary>
    public static event Action<string, string?>? Caught;

    private static IntPtr _hook;
    private static WinEventProc? _proc;
    private static readonly HashSet<IntPtr> Seen = new();

    private static Dispatcher? _thread;
    /// <summary>Windows made transparent, not decided yet.</summary>
    private static readonly HashSet<IntPtr> Concealed = new();

    public static bool Running => _thread != null;

    /// <summary>Starts watching, on a thread of its own: a busy Wander window never delays the hiding. <see cref="Caught"/> comes from that thread.</summary>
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
            foreach (var h in new List<IntPtr>(Concealed)) Reveal(h);
        }) { IsBackground = true, Name = "explorer-catcher", Priority = System.Threading.ThreadPriority.AboveNormal };
        t.SetApartmentState(System.Threading.ApartmentState.STA);
        t.Start();
        ready.Wait(2000);
    }

    /// <summary>Stops watching; a window still being looked at is shown again before this returns.</summary>
    public static void Stop()
    {
        var d = _thread;
        if (d == null) return;
        _thread = null;
        var t = d.Thread;
        d.InvokeShutdown();
        t.Join(1000);
    }

    private static void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || hwnd == IntPtr.Zero || ev is not (EVENT_OBJECT_CREATE or EVENT_OBJECT_SHOW)) return;
        var cls = new StringBuilder(32);
        if (GetClassNameW(hwnd, cls, cls.Capacity) == 0 || cls.ToString() != "CabinetWClass") return;
        if (ev == EVENT_OBJECT_CREATE)
        {
            Seen.Remove(hwnd); Concealed.Remove(hwnd);      // Windows gives the numbers of closed windows to new ones
            Conceal(hwnd);
            _ = RevealIfUnusedAsync(hwnd);
            return;
        }
        if (Seen.Count > 256) Seen.Clear();
        if (!Seen.Add(hwnd)) return;
        Conceal(hwnd);
        _ = TakeOverAsync(hwnd);
    }

    /// <summary>The Explorer may prepare a window it only shows much later: it must not stay transparent without Wander watching over it.</summary>
    private static async Task RevealIfUnusedAsync(IntPtr hwnd)
    {
        await Task.Delay(2000);
        if (!Seen.Contains(hwnd)) Reveal(hwnd);
    }

    private static void Conceal(IntPtr hwnd)
    {
        long style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE);
        if ((style & WS_EX_LAYERED) != 0 || !Concealed.Add(hwnd)) return;      // not one of ours to change, or done already
        SetWindowLongPtrW(hwnd, GWL_EXSTYLE, (IntPtr)(style | WS_EX_LAYERED));
        SetLayeredWindowAttributes(hwnd, 0, 0, LWA_ALPHA);
    }

    private static void Reveal(IntPtr hwnd)
    {
        if (!Concealed.Remove(hwnd) || !IsWindow(hwnd)) return;
        SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
        SetWindowLongPtrW(hwnd, GWL_EXSTYLE, (IntPtr)(GetWindowLongPtrW(hwnd, GWL_EXSTYLE) & ~WS_EX_LAYERED));
        RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero, 0x1 | 0x4 | 0x80 | 0x400 /* INVALIDATE | ERASE | ALLCHILDREN | FRAME */);
    }

    private enum Look { NotYet, Leave, Taken }

    /// <summary>The window shows its folder a moment after it appears: look a few times, then hand the folder to Wander.</summary>
    private static async Task TakeOverAsync(IntPtr hwnd)
    {
        bool taken = false;
        try
        {
            foreach (int wait in new[] { 15, 30, 60, 100, 150, 300, 600, 1200 })
            {
                await Task.Delay(wait);
                if (!IsWindow(hwnd)) return;
                var (look, folder, select) = Inspect(hwnd);
                if (look == Look.Leave) return;
                if (look == Look.Taken) { taken = true; Caught?.Invoke(folder!, select); return; }
                if (wait >= 300) Reveal(hwnd);      // slow to tell what it shows: better a visible window than a missing one
            }
        }
        finally
        {
            if (taken) { await Task.Delay(1500); }  // closing; if it refuses to, it must not stay invisible
            Reveal(hwnd);
        }
    }

    /// <summary>The Wander place for one of the Explorer's own ("" = just Wander, for Home), or null.</summary>
    internal static string? PlaceOf(string shellPath) => shellPath.ToUpperInvariant() switch
    {
        "::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}" or "::{679F85CB-0220-4080-B29B-5540CC05AAB6}" => "",   // Home, Quick access
        "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}" => FolderReader.ThisPc,
        "::{645FF040-5081-101B-9F08-00AA002F954E}" => FolderReader.RecycleBin,
        "::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}" => FolderReader.Network,
        _ => null,
    };

    private static (Look, string?, string?) Inspect(IntPtr hwnd)
    {
        try
        {
            var t = Type.GetTypeFromProgID("Shell.Application");
            if (t == null) return (Look.Leave, null, null);
            dynamic shell = Activator.CreateInstance(t)!;
            dynamic windows = shell.Windows();
            int n = windows.Count;
            for (int i = 0; i < n; i++)
            {
                dynamic? w = null;
                try { w = windows.Item(i); } catch { }
                if (w == null) continue;
                long h;
                try { h = (long)w.HWND; } catch { continue; }
                if ((IntPtr)h != hwnd) continue;
                string? folder = null;
                try { folder = (string)w.Document.Folder.Self.Path; } catch { }
                if (string.IsNullOrEmpty(folder)) return (Look.NotYet, null, null);
                // Home, This PC, Recycle Bin and Network have their place in Wander; the Control Panel, libraries…: the Explorer keeps them
                string? place = PlaceOf(folder);
                if (place == null && (folder.StartsWith("::", StringComparison.Ordinal) || !Directory.Exists(folder))) return (Look.Leave, null, null);
                if (place != null) folder = place;
                string? select = null;
                if (place == null) try
                {
                    dynamic items = w.Document.SelectedItems();
                    if (items.Count > 0) select = Path.GetFileName((string)items.Item(0).Path);
                }
                catch { }
                try { w.Quit(); } catch { PostMessageW(hwnd, 0x10 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero); }
                return (Look.Taken, folder, string.IsNullOrEmpty(select) ? null : select);
            }
            return (Look.NotYet, null, null);   // not registered yet
        }
        catch { return (Look.NotYet, null, null); }
    }

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_LAYERED = 0x80000;
    private const uint LWA_ALPHA = 2, EVENT_OBJECT_CREATE = 0x8000;
    private const uint EVENT_OBJECT_SHOW = 0x8002, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern long GetWindowLongPtrW(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtrW(IntPtr h, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr region, uint flags);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
}
