using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// When Wander is the default folder handler, some programs still open the Windows Explorer: they run
/// <c>explorer.exe "C:\folder"</c> or <c>explorer.exe /select,"file"</c> themselves, or call SHOpenFolderAndSelectItems,
/// which never look at the default folder handler. While Wander runs, such a new Explorer folder window is closed at once
/// and the folder opens in Wander, with the same item selected.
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

    public static bool Running => _hook != IntPtr.Zero;

    /// <summary>Starts watching (call on the UI thread: the notifications arrive through its message loop).</summary>
    public static void Start()
    {
        if (_hook != IntPtr.Zero) return;
        _proc = OnEvent;
        _hook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    public static void Stop()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
        _proc = null;
    }

    private static void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || hwnd == IntPtr.Zero) return;
        var cls = new StringBuilder(32);
        if (GetClassNameW(hwnd, cls, cls.Capacity) == 0 || cls.ToString() != "CabinetWClass") return;
        if (Seen.Count > 256) Seen.Clear();
        if (!Seen.Add(hwnd)) return;
        _ = TakeOverAsync(hwnd);
    }

    private enum Look { NotYet, Leave, Taken }

    /// <summary>The window shows its folder a moment after it appears: look a few times, then hand the folder to Wander.</summary>
    private static async Task TakeOverAsync(IntPtr hwnd)
    {
        foreach (int wait in new[] { 30, 80, 150, 300, 600, 1200 })
        {
            await Task.Delay(wait);
            if (!IsWindow(hwnd)) return;
            var (look, folder, select) = Inspect(hwnd);
            if (look == Look.Leave) return;
            if (look == Look.Taken) { Caught?.Invoke(folder!, select); return; }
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

    private const uint EVENT_OBJECT_SHOW = 0x8002, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
}
