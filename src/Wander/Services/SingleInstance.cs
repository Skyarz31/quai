using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Wander.Services;

/// <summary>
/// One Wander window per session: a second launch (e.g. double-clicking a folder) hands its path to the open window, then exits.
/// The message is only a folder path: it is checked (the folder must exist) and never executed. Channel restricted to the current user.
/// </summary>
public static class SingleInstance
{
    internal static string Id = "Wander." + Environment.UserName.GetHashCode().ToString("X8");
    private static Mutex? _mutex;

    /// <summary>Returns true if this instance is the first. Otherwise sends <paramref name="path"/> to the first one and returns false.</summary>
    public static bool TryBecomeFirst(string? path)
    {
        _mutex = new Mutex(true, @"Local\" + Id, out bool created);
        if (created) return true;
        try
        {
            using var c = new NamedPipeClientStream(".", Id, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            c.Connect(800);
            var bytes = Encoding.UTF8.GetBytes(path ?? "");
            c.Write(bytes, 0, bytes.Length);
            c.Flush();
            return false;
        }
        catch
        {
            // the first instance does not answer (crashed?): start anyway
            return true;
        }
    }

    public static void Listen(Action<string> onPath)
    {
        var t = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var s = new NamedPipeServerStream(Id, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    s.WaitForConnection();
                    var buf = new byte[8192];
                    int n = s.Read(buf, 0, buf.Length);
                    string text = Encoding.UTF8.GetString(buf, 0, n).Trim();
                    onPath(text);
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { return; }
                catch { Thread.Sleep(200); }
            }
        }) { IsBackground = true, Name = "single-instance" };
        t.Start();
    }
}
