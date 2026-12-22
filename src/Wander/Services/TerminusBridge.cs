using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// Talks to Terminus (the process manager) over its private channel, to be sure it is the real Terminus before handing it a program
/// to close. A program merely named "Terminus.exe" is not enough: Terminus must prove it holds the random key it created on this PC
/// (%LocalAppData%\Terminus\bridge.key, readable by this Windows account only), by answering a fresh question with an HMAC of it.
/// The key never travels; the channel is a named pipe open to this account only; nothing goes over the network.
/// Protocol: see QuaiBridge in Terminus (Wander was called Quai; the words of the protocol are unchanged).
/// </summary>
public static class TerminusBridge
{
    private const int Protocol = 1;

    /// <summary>Test builds of Terminus run beside the user's one with their own data folder and pipe (bench only).</summary>
    internal static string TestSuffix = "";

    private static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Terminus")
                                        + (TestSuffix.Length > 0 ? Path.DirectorySeparatorChar + "test-" + TestSuffix : "");
    private static string PipeName => "Terminus.Bridge." + WindowsIdentity.GetCurrent().User!.Value + TestSuffix;

    public sealed record Proof(string Version, int Pid);

    /// <summary>The real Terminus answered (its version and process), or null. Takes a few milliseconds; nothing is shown.</summary>
    public static Proof? Detect()
    {
        try
        {
            using var s = Session.Open(400);
            return s?.Proof;
        }
        catch { return null; }
    }

    public enum CloseAnswer { Closed, StillRunning, NotFound, NoTerminus }

    /// <summary>Asks the verified Terminus to close the program: it does so like its own "Close process" (it may ask the user to confirm).</summary>
    public static async Task<CloseAnswer> CloseAsync(RunningProgram p)
    {
        return await Task.Run(() =>
        {
            try
            {
                using var s = Session.Open(800);
                if (s == null) return CloseAnswer.NoTerminus;
                string? r = s.Ask($"CLOSE {p.Pid} {p.StartTime} {Mac(s.Key, $"quai-close|{s.ServerNonce}|{p.Pid}|{p.StartTime}")}", TimeSpan.FromMinutes(5));
                return r switch
                {
                    "RESULT closed" => CloseAnswer.Closed,
                    "RESULT running" => CloseAnswer.StillRunning,
                    "RESULT notfound" => CloseAnswer.NotFound,
                    _ => CloseAnswer.NoTerminus,
                };
            }
            catch { return CloseAnswer.NoTerminus; }
        });
    }

    /// <summary>One verified conversation: the handshake is done when Open returns it.</summary>
    private sealed class Session : IDisposable
    {
        private readonly NamedPipeClientStream _pipe;
        public byte[] Key { get; }
        public string ServerNonce { get; private set; } = "";
        public Proof? Proof { get; private set; }

        private Session(NamedPipeClientStream pipe, byte[] key) { _pipe = pipe; Key = key; }

        public static Session? Open(int timeoutMs)
        {
            byte[]? key = ReadKey();
            if (key == null) return null;                     // Terminus never ran on this account: there is nothing to talk to
            var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Identification);
            try { pipe.Connect(timeoutMs); }
            catch { pipe.Dispose(); return null; }
            var s = new Session(pipe, key);
            try
            {
                // the process behind the pipe must be a program named Terminus.exe…
                if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint serverPid)) { s.Dispose(); return null; }
                string? image = ImageOf((int)serverPid);
                if (image == null || !string.Equals(Path.GetFileName(image), "Terminus.exe", StringComparison.OrdinalIgnoreCase)) { s.Dispose(); return null; }
                // …and prove that it holds the key, on a question it has never seen
                string q = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
                var a = s.Ask($"HELLO {Protocol} {q}", TimeSpan.FromMilliseconds(Math.Max(timeoutMs, 1500)))?.Split(' ');
                if (a is not { Length: 5 } || a[0] != "TERMINUS" || a[1] != Protocol.ToString()) { s.Dispose(); return null; }
                string version = a[2], t = a[3];
                if (!Equal(a[4], Mac(key, $"terminus-hello|{q}|{t}|{version}"))) { s.Dispose(); return null; }
                s.ServerNonce = t;
                s.Proof = new Proof(version, (int)serverPid);
                return s;
            }
            catch { s.Dispose(); return null; }
        }

        public string? Ask(string line, TimeSpan timeout)
        {
            var b = Encoding.UTF8.GetBytes(line + "\n");
            _pipe.Write(b, 0, b.Length);
            _pipe.Flush();
            var task = Task.Run(() =>
            {
                var sb = new StringBuilder();
                var one = new byte[1];
                while (sb.Length < 512)
                {
                    int n = _pipe.Read(one, 0, 1);
                    if (n == 0) return null;
                    if (one[0] == (byte)'\n') return sb.ToString();
                    sb.Append((char)one[0]);
                }
                return null;
            });
            return task.Wait(timeout) ? task.Result : null;
        }

        public void Dispose() => _pipe.Dispose();
    }

    private static byte[]? ReadKey()
    {
        try
        {
            string p = Path.Combine(DataFolder, "bridge.key");
            if (!File.Exists(p)) return null;
            var k = Convert.FromBase64String(File.ReadAllText(p).Trim());
            return k.Length == 32 ? k : null;
        }
        catch { return null; }
    }

    private static string Mac(byte[] key, string message) => Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(message)));

    private static bool Equal(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));

    private static string? ImageOf(int pid)
    {
        var h = OpenProcess(0x1000, false, (uint)pid);
        if (h == IntPtr.Zero) return null;
        try { var sb = new StringBuilder(1024); uint n = (uint)sb.Capacity; return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : null; }
        finally { CloseHandle(h); }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref uint size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
}
