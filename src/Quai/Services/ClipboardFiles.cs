using System;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;

namespace Quai.Services;

/// <summary>Presse-papiers de fichiers, compatible avec l'Explorateur Windows (liste de fichiers + effet « couper »).</summary>
public static class ClipboardFiles
{
    private const string DropEffect = "Preferred DropEffect";

    public static bool Set(string[] paths, bool cut)
    {
        var data = new DataObject();
        var list = new StringCollection();
        list.AddRange(paths);
        data.SetFileDropList(list);
        var ms = new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)); // 2 = déplacer, 5 = copier ou lier
        data.SetData(DropEffect, ms);
        return Retry(() => Clipboard.SetDataObject(data, true));
    }

    /// <summary>Retourne les fichiers du presse-papiers, et vrai si l'opération est « couper ».</summary>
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

    /// <summary>Le presse-papiers peut être verrouillé un instant par un autre programme : quelques essais courts.</summary>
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
