using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Shell;
using System.Windows.Threading;
using Wander.Core;

namespace Wander.Views;

/// <summary>
/// The menu of Wander's button in the taskbar (right-click): favorites and folders last opened. Windows keeps it in the user's account: it is
/// removed by <c>Wander.exe --cleanup</c>. Not written in portable mode, which leaves nothing outside its folder, nor by the test modes.
/// </summary>
internal static class TaskbarMenu
{
    private static DispatcherTimer? _later;
    private static string _shown = "";
    private static bool Allowed => !AppSettings.ReadOnly && AppSettings.Dir.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), StringComparison.OrdinalIgnoreCase);

    /// <summary>A little later and once, however many folders are opened meanwhile.</summary>
    public static void Update()
    {
        if (Application.Current == null || !Allowed) return;
        if (_later == null)
        {
            _later = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(3) };
            _later.Tick += (_, _) => { _later.Stop(); Write(); };
        }
        _later.Stop();
        _later.Start();
    }

    private static void Write()
    {
        try
        {
            var groups = QuickFolders.Outside();
            string now = string.Join('|', groups.SelectMany(g => g.Folders.Prepend(g.Title)));
            if (now == _shown) return;
            var list = Make(groups, Environment.ProcessPath ?? "");
            JumpList.SetJumpList(Application.Current, list);
            list.Apply();
            _shown = now;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { Services.ErrorLog.Add("the taskbar menu could not be written", ex); }
    }

    internal static JumpList Make(System.Collections.Generic.List<(string Title, System.Collections.Generic.List<string> Folders)> groups, string exe)
    {
        var list = new JumpList { ShowFrequentCategory = false, ShowRecentCategory = false };
        string icons = Path.Combine(Environment.SystemDirectory, "imageres.dll");
        foreach (var (title, folders) in groups)
            foreach (var f in folders)
                list.JumpItems.Add(new JumpTask
                {
                    // the "\\" of a drive must not swallow the quote after it
                    Title = PathUtil.DisplayTitle(f), Description = f.Length > 255 ? "" : f, CustomCategory = title, ApplicationPath = exe, Arguments = "\"" + (f.EndsWith('\\') ? f + "\\" : f) + "\"",
                    IconResourcePath = icons, IconResourceIndex = 3,
                });
        return list;
    }

    /// <summary>For <c>--cleanup</c> and "Uninstall Wander": Windows forgets the menu.</summary>
    public static void Remove()
    {
        try { if (Application.Current == null) new Application(); var l = new JumpList(); JumpList.SetJumpList(Application.Current, l); l.Apply(); } catch { }
    }
}
