using System;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;

namespace Wander.Services;

/// <summary>File clipboard, compatible with Windows Explorer (file list + "cut" effect).</summary>
public static class ClipboardFiles
{
    private const string DropEffect = "Preferred DropEffect";

    public static bool Set(string[] paths, bool cut)
    {
        var data = new DataObject();
        var list = new StringCollection();
        list.AddRange(paths);
        data.SetFileDropList(list);
        var ms = new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)); // 2 = move, 5 = copy or link
        data.SetData(DropEffect, ms);
        return Retry(() => Clipboard.SetDataObject(data, true));
    }

    /// <summary>Returns the files on the clipboard, and true if the operation is "cut".</summary>
    public static string[] Get(out bool cut)
    {
        cut = false;
        string[] files = Array.Empty<string>();
        bool c = false;
        Retry(() =>
        {
            if (!Clipboard.ContainsFileDropList()) return;
            files = Clipboard.GetFileDropList().Cast<string>().ToArray();
            if (Clipboard.GetData(DropEffect) is MemoryStream ms && ms.Length >= 4)
            {
                var b = new byte[4];
                ms.Position = 0;
                ms.Read(b, 0, 4);
                c = (BitConverter.ToInt32(b, 0) & 2) != 0;
            }
        });
        cut = c;
        return files;
    }

    public static bool HasFiles()
    {
        bool has = false;
        Retry(() => has = Clipboard.ContainsFileDropList());
        return has;
    }

    public static void SetText(string text) => Retry(() => Clipboard.SetText(text));

    /// <summary>The clipboard can be locked for a moment by another program: a few short retries.</summary>
    private static bool Retry(Action a)
    {
        for (int i = 0; i < 5; i++)
        {
            try { a(); return true; }
            catch (System.Runtime.InteropServices.COMException) { Thread.Sleep(30); }
        }
        return false;
    }
}
