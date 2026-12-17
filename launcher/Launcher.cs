// Quai.exe (launcher): a tiny program that starts Quai, and downloads it first (with a progress bar) the first time.
//
//  - Quai itself lives in %LOCALAPPDATA%\Quai\app\Quai.exe. If it is there, this program just starts it and exits.
//  - Otherwise it downloads the latest release from https://github.com/Skyarz31/quai, checks the SHA-256, and starts it.
//    If the .NET 8 desktop runtime is installed, the small edition (about 26 MB) is downloaded; if not, the edition that
//    carries its own .NET (large, but nothing else to install).
//  - Nothing is installed in Windows: no registry, no shortcut, no administrator rights. Delete the folder to remove it.
//  - It is built for the .NET Framework 4.x that ships with Windows 10/11, so it needs nothing to run.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Quai")]
[assembly: AssemblyProduct("Quai")]
[assembly: AssemblyDescription("Quai launcher")]
[assembly: AssemblyVersion("1.0.0.0")]

static class Program
{
    const string Repo = "Skyarz31/quai";

    internal static bool TestMode;   // --secondary: test windows stay on the second monitor and use QUAI_LAUNCHER_DIR instead of the real folder

    static string AppDir
    {
        get
        {
            string over = TestMode ? Environment.GetEnvironmentVariable("QUAI_LAUNCHER_DIR") : null;
            if (!string.IsNullOrEmpty(over)) return over;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Quai\app");
        }
    }
    static string AppExe { get { return Path.Combine(AppDir, "Quai.exe"); } }

    [STAThread]
    static int Main(string[] args)
    {
        TestMode = Array.IndexOf(args, "--secondary") >= 0;
        if (File.Exists(AppExe)) return Start(args);
        return Downloader.Run(args);
    }

    internal static int Start(string[] args)
    {
        var sb = new StringBuilder();
        foreach (var a in args) { if (sb.Length > 0) sb.Append(' '); sb.Append(Quote(a)); }
        try { Process.Start(new ProcessStartInfo(AppExe, sb.ToString()) { UseShellExecute = false, WorkingDirectory = AppDir }); return 0; }
        catch (Exception ex) { Fail(ex.Message); return 1; }
    }

    static string Quote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
        return "\"" + a.Replace("\\\"", "\\\\\"").Replace("\"", "\\\"") + (a.EndsWith("\\") ? "\\" : "") + "\"";
    }

    internal static void Fail(string message)
    {
        MessageBox.Show(message, "Quai", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    internal static string Url(string asset) { return "https://github.com/" + Repo + "/releases/latest/download/" + asset; }
    internal static string Dir { get { return AppDir; } }
    internal static string Exe { get { return AppExe; } }
}

static class Downloader
{
    static readonly bool Fr = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr";
    static string T(string en, string fr) { return Fr ? fr : en; }

    static bool HasDesktopRuntime8()
    {
        try
        {
            foreach (var root in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramW6432") })
            {
                if (string.IsNullOrEmpty(root)) continue;
                string d = Path.Combine(root, @"dotnet\shared\Microsoft.WindowsDesktop.App");
                if (!Directory.Exists(d)) continue;
                foreach (var v in Directory.GetDirectories(d, "8.*")) return true;
            }
        }
        catch { }
        return false;
    }

    public static int Run(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;   // TLS 1.2
        using (var f = new ProgressForm(HasDesktopRuntime8() ? "Quai-app.exe" : "Quai-app-autonome.exe"))
        {
            f.ShowDialog();
            if (!f.Done) return 1;
        }
        return Program.Start(args);
    }

    sealed class ProgressForm : Form
    {
        static readonly Color Bg = Color.FromArgb(0x23, 0x17, 0x33), Panel = Color.FromArgb(0x4A, 0x34, 0x63), Text1 = Color.FromArgb(0xFF, 0xF1, 0xE0),
            Muted = Color.FromArgb(0xD9, 0xBF, 0xD0), Pink = Color.FromArgb(0xF0, 0x78, 0x9C), Teal = Color.FromArgb(0x3F, 0xBF, 0xAE);
        readonly string _asset;
        readonly Label _status = new Label(), _detail = new Label();
        readonly Control _bar = new Control();
        readonly Button _cancel = new Button();
        volatile bool _cancelled;
        double _fraction; bool _busy = true;
        public bool Done;

        public ProgressForm(string asset)
        {
            _asset = asset;
            Text = "Quai";
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(460, 150); BackColor = Bg; ForeColor = Text1;
            if (Program.TestMode)
                foreach (var sc in Screen.AllScreens)
                    if (!sc.Primary)
                    {
                        StartPosition = FormStartPosition.Manual;
                        Location = new Point(sc.WorkingArea.Left + (sc.WorkingArea.Width - 460) / 2, sc.WorkingArea.Top + (sc.WorkingArea.Height - 190) / 2);
                        break;
                    }
            Font = new Font("Segoe UI", 9.5f);
            _status.SetBounds(24, 22, 412, 26); _status.Font = new Font("Segoe UI Semibold", 12f); _status.ForeColor = Text1;
            _status.Text = T("Getting Quai ready…", "Préparation de Quai…");
            _bar.SetBounds(24, 62, 412, 8);
            _bar.Paint += PaintBar; SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            _detail.SetBounds(24, 80, 300, 22); _detail.ForeColor = Muted;
            _cancel.SetBounds(336, 104, 100, 30); _cancel.Text = T("Cancel", "Annuler"); _cancel.FlatStyle = FlatStyle.Flat;
            _cancel.BackColor = Panel; _cancel.ForeColor = Text1; _cancel.FlatAppearance.BorderSize = 0;
            _cancel.Click += delegate { _cancelled = true; Close(); };
            Controls.AddRange(new Control[] { _status, _bar, _detail, _cancel });
            Shown += delegate { new Thread(Work) { IsBackground = true }.Start(); };
            FormClosing += delegate { if (_busy) _cancelled = true; };
        }

        void PaintBar(object s, PaintEventArgs e)
        {
            e.Graphics.Clear(Panel);
            int w = (int)(_bar.Width * Math.Max(0, Math.Min(1, _fraction)));
            using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, Math.Max(1, _bar.Width), _bar.Height), Pink, Teal, 0f))
                e.Graphics.FillRectangle(b, 0, 0, w, _bar.Height);
        }

        void UI(Action a) { try { if (IsHandleCreated) BeginInvoke(a); } catch { } }

        void Report(string detail, double fraction)
        {
            UI(delegate { _detail.Text = detail; _fraction = fraction; _bar.Invalidate(); });
        }

        static string Mb(long b) { return (b / 1048576.0).ToString("0.0", CultureInfo.CurrentCulture) + " " + T("MB", "Mo"); }

        static HttpWebRequest Req(string url)
        {
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "Quai-Launcher";   // no machine or user identifier
            r.AllowAutoRedirect = true; r.Timeout = 30000; r.ReadWriteTimeout = 30000;
            return r;
        }

        void Work()
        {
            string part = Program.Exe + ".part";
            try
            {
                Directory.CreateDirectory(Program.Dir);
                if (File.Exists(part)) File.Delete(part);

                Report(T("Looking for the latest version…", "Recherche de la dernière version…"), 0);
                string sums;
                using (var resp = (HttpWebResponse)Req(Program.Url("SHA256SUMS.txt")).GetResponse())
                using (var rd = new StreamReader(resp.GetResponseStream())) sums = rd.ReadToEnd();
                string want = null;
                foreach (var line in sums.Split('\n'))
                {
                    var p = line.Trim().Split(new[] { ' ' }, 2);
                    if (p.Length == 2 && p[1].TrimStart('*').Trim().Equals(_asset, StringComparison.OrdinalIgnoreCase)) want = p[0].ToLowerInvariant();
                }
                if (want == null) throw new InvalidDataException(T("This release has no " + _asset + ".", "Cette version ne contient pas " + _asset + "."));

                UI(delegate { _status.Text = T("Downloading Quai…", "Téléchargement de Quai…"); });
                using (var resp = (HttpWebResponse)Req(Program.Url(_asset)).GetResponse())
                {
                    long total = resp.ContentLength, got = 0;
                    var sw = Stopwatch.StartNew();
                    using (var input = resp.GetResponseStream())
                    using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        var buf = new byte[128 * 1024]; int n; long lastTick = 0;
                        while ((n = input.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (_cancelled) throw new OperationCanceledException();
                            output.Write(buf, 0, n); got += n;
                            if (sw.ElapsedMilliseconds - lastTick > 100)
                            {
                                lastTick = sw.ElapsedMilliseconds;
                                double speed = got / Math.Max(0.001, sw.Elapsed.TotalSeconds);
                                string d = total > 0 ? Mb(got) + " / " + Mb(total) : Mb(got);
                                if (speed > 0) d += "  ·  " + Mb((long)speed) + "/s";
                                Report(d, total > 0 ? (double)got / total : 0);
                            }
                        }
                    }
                }

                UI(delegate { _status.Text = T("Checking the download…", "Vérification du téléchargement…"); });
                Report("", 1);
                string have;
                using (var sha = SHA256.Create()) using (var fs = File.OpenRead(part))
                    have = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
                if (have != want) throw new InvalidDataException(T("The downloaded file is damaged (checksum mismatch). Nothing was installed.", "Le fichier téléchargé est abîmé (somme de contrôle différente). Rien n'a été installé."));

                if (File.Exists(Program.Exe)) File.Delete(Program.Exe);
                File.Move(part, Program.Exe);
                Done = true; _busy = false;
                UI(Close);
            }
            catch (OperationCanceledException) { Cleanup(part); _busy = false; UI(Close); }
            catch (Exception ex)
            {
                Cleanup(part);
                _busy = false;
                string msg = ex is WebException
                    ? T("Quai could not be downloaded. Check your internet connection and run it again.", "Quai n'a pas pu être téléchargé. Vérifiez votre connexion internet et relancez-le.") + "\n\n" + ex.Message
                    : ex.Message;
                UI(delegate { Program.Fail(msg); Close(); });
            }
        }

        static void Cleanup(string part) { try { if (File.Exists(part)) File.Delete(part); } catch { } }
    }
}
