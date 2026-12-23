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
    internal static string Id = NameFor(Environment.UserName);

    /// <summary>The same name at every launch. (string.GetHashCode, used up to 1.0.1, is different in every process: each launch believed it was the first.)</summary>
    internal static string NameFor(string user) =>
        "Wander." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(user.ToUpperInvariant())), 0, 8);
    private static Mutex? _mutex;

    /// <summary>Returns true if this instance is the first. Otherwise sends <paramref name="path"/> to the first one and returns false.</summary>
    public static bool TryBecomeFirst(string? path)
    {
        _mutex = new Mutex(true, @"Local\" + Id, out bool created);
        if (created) return true;
        try
        {
            using var c = new NamedPipeClientStream(".", Id, PipeDirection.Out, PipeOptions.None, System.Security.Principal.TokenImpersonationLevel.Anonymous);
            c.Connect(3000);     // the first one may still be starting
            if (GetNamedPipeServerProcessId(c.SafePipeHandle, out uint first)) AllowSetForegroundWindow(first);   // this launch comes from the user: the open window may come to the front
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

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint pid);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint pid);

    public static void Listen(Action<string> onPath)
    {
        var t = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var s = new NamedPipeServerStream(Id, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                    s.WaitForConnection();
                    // two seconds to speak: a program that connects and says nothing would keep every later launch waiting, then open a second Wander
                    using var limit = new CancellationTokenSource(2000);
                    var buf = new byte[128 * 1024];      // a path has at most 32,767 characters
                    int n = 0;
                    for (int r; n < buf.Length && (r = s.ReadAsync(buf.AsMemory(n), limit.Token).AsTask().GetAwaiter().GetResult()) > 0;) n += r;
                    onPath(Encoding.UTF8.GetString(buf, 0, n).Trim());
                }
                catch (OperationCanceledException) { }
                catch (IOException) { Thread.Sleep(500); }      // the channel belongs to another Wander: without this pause a whole processor was busy trying again
                catch (ObjectDisposedException) { return; }
                catch { Thread.Sleep(200); }
            }
        }) { IsBackground = true, Name = "single-instance" };
        t.Start();
    }
}
