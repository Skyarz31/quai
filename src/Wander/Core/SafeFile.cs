using System;
using System.IO;
using System.Text;
using System.Threading;

namespace Wander.Core;

/// <summary>
/// A small file that must survive anything: written beside, sent to the disk, then swapped in. The previous version stays as <c>.bak</c>
/// and is used when the file is damaged.
/// </summary>
internal static class SafeFile
{
    public enum Result { Ok, None, FromBackup, Damaged, Locked }

    public static void Write(string path, string text)
    {
        string temp = path + ".tmp";
        try
        {
            using (var f = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                f.Write(new UTF8Encoding(false).GetBytes(text));
                f.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak", true);
            else File.Move(temp, path);
        }
        catch { try { File.Delete(temp); } catch { } throw; }
    }

    /// <summary>Reads the file with <paramref name="parse"/> (null or an exception: damaged). A damaged file is kept under the name <c>.damaged</c>.</summary>
    public static T? Read<T>(string path, Func<string, T?> parse, out Result result) where T : class
    {
        T? value = null;
        for (int i = 0; ; i++)
        {
            try
            {
                if (!File.Exists(path)) { value = Backup(path, parse); result = value != null ? Result.FromBackup : Result.None; return value; }
                string text = File.ReadAllText(path);
                try { value = parse(text); } catch { }
                if (value != null) { result = Result.Ok; return value; }
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (i == 20) { result = Result.Locked; return null; }      // one second: an antivirus or a backup program lets go by then
                Thread.Sleep(50);
            }
        }
        try { File.Move(path, path + ".damaged", true); } catch { }
        value = Backup(path, parse);
        result = value != null ? Result.FromBackup : Result.Damaged;
        return value;
    }

    private static T? Backup<T>(string path, Func<string, T?> parse) where T : class
    {
        try { return File.Exists(path + ".bak") ? parse(File.ReadAllText(path + ".bak")) : null; }
        catch { return null; }
    }
}
