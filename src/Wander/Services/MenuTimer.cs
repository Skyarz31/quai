using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Wander.Services;

/// <summary>
/// Which program slows the right-click menu down. Each one that adds commands to it is asked alone, in another process without a window: one that
/// never answers, or that crashes, is found too and does no harm to Wander. Nothing is turned off: only its own program can do that properly.
/// </summary>
internal static class MenuTimer
{
    public const string Flag = "--time-menu";
    internal const int SlowMs = 100, LimitMs = 15000;

    /// <param name="Ms">The time it adds to each right-click; the first one, which loads it, is not counted. -1: it never answered.</param>
    public sealed record Result(string Name, double Ms);

    /// <summary>Slowest first. Empty when nothing could be measured.</summary>
    public static List<Result> Run()
    {
        string exe = Environment.ProcessPath ?? "", file = Path.Combine(Path.GetTempPath(), "wander-menu-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add(Flag); psi.ArgumentList.Add(file);
            using var p = Process.Start(psi)!;
            if (!p.WaitForExit(LimitMs)) { p.Kill(); p.WaitForExit(2000); }
            return File.Exists(file) ? Parse(File.ReadAllLines(file)) : new();
        }
        finally { try { File.Delete(file); } catch (IOException) { } }
    }

    /// <summary>"&gt;name" before one is asked, "=ms" when it has answered.</summary>
    internal static List<Result> Parse(IEnumerable<string> lines)
    {
        var l = new List<Result>();
        string? asked = null;
        foreach (var s in lines)
        {
            if (s.StartsWith('>')) asked = s[1..];
            else if (s.StartsWith('=') && asked != null && double.TryParse(s.AsSpan(1), CultureInfo.InvariantCulture, out double ms)) { l.Add(new(asked, ms)); asked = null; }
        }
        if (asked != null) l.Add(new(asked, -1));
        // one program can add itself several times: its times add up
        return l.GroupBy(r => r.Name).Select(g => new Result(g.Key, g.Any(r => r.Ms < 0) ? -1 : g.Sum(r => r.Ms))).OrderByDescending(r => r.Ms < 0 ? double.MaxValue : r.Ms).ToList();
    }

    /// <summary>Entry point of the other process: <c>Wander.exe --time-menu file</c>.</summary>
    internal static int Measure(string file)
    {
        var t = new Thread(() =>
        {
            using var w = new StreamWriter(file) { AutoFlush = true };
            string sample = Environment.ProcessPath!;
            foreach (var (id, name) in Handlers())
            {
                w.WriteLine(">" + name);
                double ms = 0;
                for (int i = 0; i < 2; i++) ms = Ask(id, sample);
                w.WriteLine("=" + ms.ToString("0.0", CultureInfo.InvariantCulture));
            }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        return 0;
    }

    /// <summary>The programs registered for the menu of any file or folder, with the name of their maker's product.</summary>
    internal static List<(Guid Id, string Name)> Handlers()
    {
        var l = new List<(Guid, string)>();
        foreach (var kind in new[] { "*", "AllFilesystemObjects", "Directory", "Folder", "exefile" })
        {
            using var k = Registry.ClassesRoot.OpenSubKey(kind + @"\shellex\ContextMenuHandlers");
            foreach (var n in k?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var h = k!.OpenSubKey(n);
                if (!Guid.TryParse(h?.GetValue(null) as string, out var id) && !Guid.TryParse(n, out id) || l.Any(x => x.Item1 == id)) continue;
                l.Add((id, NameOf(id, n)));
            }
        }
        return l;
    }

    private static string NameOf(Guid id, string key)
    {
        try
        {
            using var s = Registry.ClassesRoot.OpenSubKey($@"CLSID\{id:B}\InprocServer32");
            string dll = Environment.ExpandEnvironmentVariables(s?.GetValue(null) as string ?? "").Trim('"');
            if (dll.Length > 0 && !Path.IsPathRooted(dll)) dll = Path.Combine(Environment.SystemDirectory, dll);
            if (File.Exists(dll) && FileVersionInfo.GetVersionInfo(dll) is { } v)
                return dll.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(v.ProductName) ? v.FileDescription is { Length: > 0 } d ? d.Trim() : key : v.ProductName.Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { }
        return key;
    }

    private static double Ask(Guid id, string file)
    {
        IntPtr menu = CreatePopupMenu(), data = IntPtr.Zero;
        object? o = null;
        try
        {
            var iid = typeof(IShellItem).GUID;
            SHCreateItemFromParsingName(file, IntPtr.Zero, ref iid, out var item);
            Guid dataObject = new("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4"), iidData = new("0000010E-0000-0000-C000-000000000046");
            item.BindToHandler(IntPtr.Zero, ref dataObject, ref iidData, out data);
            var clock = Stopwatch.StartNew();
            o = Activator.CreateInstance(Type.GetTypeFromCLSID(id, true)!);
            (o as IShellExtInit)?.Initialize(IntPtr.Zero, data, IntPtr.Zero);
            (o as IContextMenu)?.QueryContextMenu(menu, 0, 1, 0x7fff, 0);
            return clock.Elapsed.TotalMilliseconds;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or IOException or ArgumentException or NotImplementedException or TypeLoadException) { return 0; }     // Windows skips it too
        finally
        {
            if (o != null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o);
            if (data != IntPtr.Zero) Marshal.Release(data);
            DestroyMenu(menu);
        }
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem { void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv); }
    [ComImport, Guid("000214E8-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellExtInit { [PreserveSig] int Initialize(IntPtr folder, IntPtr data, IntPtr key); }
    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu { [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] private static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, out IShellItem item);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr h);
}
