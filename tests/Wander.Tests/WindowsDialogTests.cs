using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Wander.Core;
using Wander.Services;
using Wander.Views;
using Xunit;

namespace Wander.Tests;

/// <summary>Life with the windows of other programs: what is hidden must always come back, and stay in its place.</summary>
public class WindowsDialogTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1920, 200)]
    [InlineData(2559, -1080)]
    [InlineData(-32000, -32000)]
    public void The_place_of_a_hidden_window_is_kept_whole(int left, int top) => Assert.Equal((left, top), HiddenWindows.Unpack(HiddenWindows.Pack(left, top)));

    [Fact]
    public void No_place_is_not_the_corner_of_the_screen() => Assert.Null(HiddenWindows.Unpack(0));

    [Fact]
    public void A_window_hidden_by_a_Wander_that_is_gone_comes_back()
    {
        // two windows of this test, far outside the screens and never activated
        IntPtr orphan = Make(), mine = Make();
        try
        {
            foreach (var h in new[] { orphan, mine })
            {
                HiddenWindows.Mark(h);
                HiddenWindows.MarkPlace(h, -30500, -30400);
                SetWindowLongPtrW(h, -20, (IntPtr)(GetWindowLongPtrW(h, -20) | 0x80000));
                SetLayeredWindowAttributes(h, 0, 0, 2);
            }
            SetPropW(orphan, "Wander.HiddenBy", (IntPtr)0x7FFFFFF0);      // a process that does not exist
            Assert.Equal(1, HiddenWindows.GiveBackOrphans(front: false));
            Assert.Equal(0, GetWindowLongPtrW(orphan, -20) & 0x80000);
            GetWindowRect(orphan, out var r);
            Assert.Equal((-30500, -30400), (r.Left, r.Top));
            Assert.Equal(0x80000, GetWindowLongPtrW(mine, -20) & 0x80000);      // its Wander is still there
            Assert.Equal(0, HiddenWindows.GiveBackOrphans(front: false));
        }
        finally { DestroyWindow(orphan); DestroyWindow(mine); }
    }

    private static IntPtr Make() => CreateWindowExW(0x08000080 /* NOACTIVATE | TOOLWINDOW */, "Static", "wander test", 0x80000000 /* POPUP */, -31000, -31000, 50, 50, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

    [Theory]
    [InlineData("report.pdf", ".docx", "report.docx")]
    [InlineData("report", ".docx", "report.docx")]
    [InlineData("notes v1.2", ".docx", "notes v1.2.docx")]
    [InlineData("REPORT.PDF", ".docx", "REPORT.docx")]
    public void Another_type_changes_the_extension_only(string name, string ext, string expected) =>
        Assert.Equal(expected, FileDialogWindow.WithExtension(name, ext, new[] { "*.pdf", "*.docx" }));

    [Fact]
    public void The_window_stays_on_the_screen()
    {
        var screen = (0, 0, 1920, 1040, 1.0);
        Assert.Equal((100, 100, 960, 560), FileDialogWindow.Place(100, 100, 960, 540, screen));
        Assert.Equal((1020, 480, 900, 560), FileDialogWindow.Place(1500, 700, 400, 300, screen));       // a small dialog near the corner
        Assert.Equal((-1920, 0, 1350, 700), FileDialogWindow.Place(-1950, -10, 900, 560, (-1920, 0, -554, 700, 1.5)));      // 150 %: bigger, but no more than the screen
    }

    [Theory]
    [InlineData(0x50030003, DialogOptionKind.Check)]
    [InlineData(0x50030009, DialogOptionKind.Radio)]
    [InlineData(0x50030000, null)]
    [InlineData(0x50030001, null)]
    public void Boxes_and_buttons_are_told_apart(long style, DialogOptionKind? kind) => Assert.Equal(kind, DialogOption.KindOf(style));

    [Theory]
    [InlineData("&Keep a copy", "Keep a copy")]
    [InlineData("Black && white", "Black & white")]
    public void The_underlined_letter_is_not_shown(string text, string shown) => Assert.Equal(shown, DialogOption.Label(text));

    [Fact]
    public void Recent_folders_are_listed_once_the_latest_first()
    {
        var l = new List<string>();
        foreach (var f in new[] { @"C:\a", @"C:\b\", @"C:\A\", FolderReader.ThisPc, @"D:\" }) QuickFolders.AddFirst(l, f);
        Assert.Equal(new[] { @"D:\", @"C:\A", @"C:\b" }, l);
        for (int i = 0; i < 20; i++) QuickFolders.AddFirst(l, @"C:\n" + i);
        Assert.Equal(12, l.Count);
        Assert.Equal(@"C:\n19", l[0]);
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowExW(uint ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetPropW(IntPtr h, string name, IntPtr value);
    [DllImport("user32.dll")] private static extern long GetWindowLongPtrW(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtrW(IntPtr h, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
}
