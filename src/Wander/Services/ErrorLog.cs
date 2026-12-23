using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// What went wrong, in a small text file on this PC (<c>errors.log</c> next to the settings): the user opens it from Settings › Check-up. It is never
/// sent anywhere. The names of the user's own folder are shortened, so that the text can be shown to somebody. It never grows past <see cref="MaxBytes"/>.
/// </summary>
internal static class ErrorLog
{
    internal const int MaxBytes = 256 * 1024;
    private static readonly object Gate = new();
    private static string _last = "";
    private static int _repeats;

    internal static string? PathForTests;
    public static string FilePath => PathForTests ?? Path.Combine(AppSettings.Dir, "errors.log");
    /// <summary>Errors noted since Wander started.</summary>
    public static int Count { get; private set; }

    public static void Add(string what, Exception? ex = null)
    {
        try
        {
            lock (Gate)
            {
                Count++;
                string text = what + (ex == null ? "" : Environment.NewLine + Short(ex.ToString()));
                if (text == _last && ++_repeats % 100 != 0) return;      // the same one again and again: noted once, then every hundred times
                string more = text == _last ? $" (x{_repeats})" : "";
                if (text != _last) { _last = text; _repeats = 1; }
                if (AppSettings.ReadOnly && PathForTests == null) return;
                string line = $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}  Wander {Updater.Current}  {text}{more}{Environment.NewLine}{Environment.NewLine}";
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var f = new FileInfo(FilePath);
                if (f.Exists && f.Length + line.Length > MaxBytes)
                {
                    string all = File.ReadAllText(FilePath);
                    int cut = all.IndexOf(Environment.NewLine + Environment.NewLine, all.Length / 2, StringComparison.Ordinal);
                    File.WriteAllText(FilePath, cut < 0 ? "" : all[(cut + 2 * Environment.NewLine.Length)..], Encoding.UTF8);      // the older half goes
                }
                File.AppendAllText(FilePath, line, Encoding.UTF8);
            }
        }
        catch { /* a full disk must not turn a small error into a big one */ }
    }

    internal static string Short(string text)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length > 3 ? text.Replace(home, "~", StringComparison.OrdinalIgnoreCase) : text;
    }
}
