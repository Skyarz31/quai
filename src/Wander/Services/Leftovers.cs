using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// A Wander that an update replaced can still run without a window, for days: up to 1.0.1 several could start side by side, and each stayed ready near
/// the clock. Every one of them then answered when a program asked where to save (one "Save as" window each). The current Wander stops them.
/// Only a process whose program was renamed by an update (<c>Wander.exe.old</c>), of the same session, that shows no window and has no copy or
/// deletion under way. Nothing is lost: it wrote its tabs and settings when its window was closed.
/// </summary>
internal static class Leftovers
{
    private static readonly Regex Replaced = new(@"^(Wander|Quai)[^\\]*\.exe\.old\d*$", RegexOptions.IgnoreCase);

    internal static bool IsReplaced(string exe) => Replaced.IsMatch(Path.GetFileName(exe));

    /// <summary>Looks again while one of them still shows a window or works.</summary>
    public static async Task StopAllAsync()
    {
        string data = AppSettings.Dir;
        var queues = new[] { Path.Combine(data, "queue"), Path.Combine(Path.GetDirectoryName(data)!, "Quai", "queue") };
        while (await Task.Run(() => Stop(queues)) > 0) await Task.Delay(60_000);
    }

    /// <summary>Stops the ones that can be. Returns how many are left for later.</summary>
    internal static int Stop(IReadOnlyList<string> queues, Func<string, bool>? only = null)
    {
        int later = 0, me = Environment.ProcessId, session;
        using (var self = Process.GetCurrentProcess()) session = self.SessionId;
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                try
                {
                    if (p.Id == me || !p.ProcessName.StartsWith("Wander", StringComparison.OrdinalIgnoreCase) && !p.ProcessName.StartsWith("Quai", StringComparison.OrdinalIgnoreCase)) continue;
                    if (p.SessionId != session || PathOf(p.Id) is not { } exe || !IsReplaced(exe) || only != null && !only(exe)) continue;
                    if (HasWindow((uint)p.Id) || queues.Any(q => File.Exists(Path.Combine(q, p.Id + ".json")))) { later++; continue; }
                    RemoveTrayIcon((uint)p.Id);
                    p.Kill();
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }      // gone meanwhile, or not ours to stop
            }
        return later;
    }

    private static bool HasWindow(uint pid)
    {
        bool found = false;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint owner);
            if (owner == pid && IsWindowVisible(h)) found = true;
            return !found;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>A stopped program leaves its icon near the clock until the mouse passes over it.</summary>
    private static void RemoveTrayIcon(uint pid)
    {
        for (IntPtr h = IntPtr.Zero; (h = FindWindowExW(new IntPtr(-3) /* HWND_MESSAGE */, h, null, "WanderTray")) != IntPtr.Zero;)
        {
            GetWindowThreadProcessId(h, out uint owner);
            if (owner == pid) TrayIcon.Remove(h);
        }
    }

    private static string? PathOf(int pid)
    {
        IntPtr h = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, (uint)pid);
        if (h == IntPtr.Zero) return null;
        try { var sb = new StringBuilder(32768); uint n = (uint)sb.Capacity; return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : null; }
        finally { CloseHandle(h); }
    }

    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref uint size);
}
