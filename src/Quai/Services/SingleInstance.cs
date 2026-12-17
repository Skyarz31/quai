using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Quai.Services;

/// <summary>
/// Une seule fenêtre Quai par session : un second lancement (ex. double-clic sur un dossier) transmet son chemin à la fenêtre ouverte, puis se ferme.
/// Le message n'est qu'un chemin de dossier : il est vérifié (le dossier doit exister) et jamais exécuté. Canal réservé à l'utilisateur courant.
/// </summary>
public static class SingleInstance
{
    internal static string Id = "Quai." + Environment.UserName.GetHashCode().ToString("X8");
    private static Mutex? _mutex;

    /// <summary>Retourne vrai si cette instance est la première. Sinon, envoie <paramref name="path"/> à la première et retourne faux.</summary>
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
            // la première instance ne répond pas (plantée ?) : on démarre quand même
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
