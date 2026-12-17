using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

/// <summary>Volet d'aperçu et de détails (Alt+P) : image, texte, dossier, ou propriétés du fichier. Tout est lu en arrière-plan et limité en taille.</summary>
public sealed class PreviewPane : Grid
{
    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".tif", ".tiff", ".webp", ".jfif" };
    private static readonly HashSet<string> TextExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".log", ".json", ".xml", ".csv", ".ini", ".cfg", ".yml", ".yaml", ".toml", ".cs", ".xaml", ".js", ".ts", ".css", ".html", ".htm",
        ".py", ".ps1", ".bat", ".cmd", ".sh", ".c", ".h", ".cpp", ".hpp", ".java", ".kt", ".rs", ".go", ".sql", ".csproj", ".sln", ".gitignore", ".editorconfig", ".tsv", ".srt", ".url",
    };
    private const int MaxText = 24 * 1024;

    private readonly TextBlock _title = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 14, 16, 8) };
    private readonly Grid _body = new() { Margin = new Thickness(12, 0, 12, 0) };
    private readonly StackPanel _details = new() { Margin = new Thickness(16, 8, 16, 14) };
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private CancellationTokenSource? _cts;
    private List<FileItem> _pending = new();
    private string _folder = "";

    public PreviewPane()
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Children.Add(_title);
        SetRow(_body, 1); Children.Add(_body);
        var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 280, Content = _details };
        SetRow(sv, 2); Children.Add(sv);
        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = Render(); };
    }

    public void Show(List<FileItem> selection, string folder)
    {
        _pending = selection; _folder = folder;
        _debounce.Stop(); _debounce.Start();
    }

    private static TextBlock Muted(string text, double size = 13)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        return t;
    }

    private void Detail(string label, string value)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var l = new TextBlock { Text = label, FontSize = 12 };
        l.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
        var v = new TextBlock { Text = value, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        SetColumn(v, 1);
        g.Children.Add(l); g.Children.Add(v);
        _details.Children.Add(g);
    }

    private async Task Render()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var ct = cts.Token;
        var sel = _pending;
        _body.Children.Clear(); _details.Children.Clear();

        if (sel.Count == 0)
        {
            _title.Text = PathUtil.DisplayTitle(_folder);
            _body.Children.Add(Muted("Sélectionnez un fichier pour l'aperçu."));
            return;
        }
        if (sel.Count > 1)
        {
            _title.Text = Format.Count(sel.Count, "élément sélectionné", "éléments sélectionnés");
            long total = sel.Where(s => !s.IsDir && !s.IsDrive).Sum(s => s.Size);
            _body.Children.Add(Muted(total > 0 ? Format.Size(total) : ""));
            return;
        }
        var it = sel[0];
        _title.Text = it.Name;
        try
        {
            if (it.IsDrive)
            {
                _body.Children.Add(Muted(it.TypeOverride ?? "Lecteur"));
                if (it.Size > 0) { Detail("Capacité", Format.Size(it.Size)); if (it.Free >= 0) Detail("Libre", Format.Size(it.Free)); }
                return;
            }
            FileSystemInfo info = it.IsDir ? new DirectoryInfo(PathUtil.ToLong(it.FullPath)) : new FileInfo(PathUtil.ToLong(it.FullPath));
            Detail("Type", IconCache.TypeName(it));
            if (!it.IsDir) Detail("Taille", Format.Size(((FileInfo)info).Length) + $" ({((FileInfo)info).Length:N0} octets)");
            Detail("Modifié", Format.Date(info.LastWriteTime));
            Detail("Créé", Format.Date(info.CreationTime));
            Detail("Emplacement", it.Dir);
            Detail("Attributs", Attrs(info.Attributes));

            if (it.IsDir)
            {
                var icon = new Image { Source = IconCache.GetFast(it), Width = 64, Height = 64, VerticalAlignment = VerticalAlignment.Center };
                _body.Children.Add(icon);
                var counts = await Task.Run(() => CountChildren(it.FullPath, ct), ct);
                if (ct.IsCancellationRequested) return;
                Detail("Contenu", counts);
            }
            else if (ImageExts.Contains(it.Ext))
            {
                var img = await Task.Run(() => LoadImage(it.FullPath), ct);
                if (ct.IsCancellationRequested) return;
                if (img != null)
                {
                    _body.Children.Add(new Image { Source = img, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(0, 4, 0, 4) });
                    Detail("Dimensions", $"{img.PixelWidth} × {img.PixelHeight}");
                }
                else _body.Children.Add(Muted("Aperçu indisponible."));
            }
            else if (TextExts.Contains(it.Ext) || (it.Size > 0 && it.Size < 2_000_000 && it.Ext.Length == 0))
            {
                string? text = await Task.Run(() => ReadText(it.FullPath), ct);
                if (ct.IsCancellationRequested) return;
                if (text != null)
                {
                    var tb = new TextBox
                    {
                        Text = text, IsReadOnly = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, TextWrapping = TextWrapping.NoWrap,
                        BorderThickness = new Thickness(0), Background = Brushes.Transparent, AcceptsReturn = true,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    };
                    _body.Children.Add(tb);
                }
                else _body.Children.Add(Muted("Aperçu indisponible."));
            }
            else
            {
                _body.Children.Add(new Image { Source = it.Icon ?? IconCache.GetFast(it), Width = 64, Height = 64, VerticalAlignment = VerticalAlignment.Center });
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested) { _body.Children.Clear(); _body.Children.Add(Muted("Impossible de lire cet élément : " + ex.Message)); }
        }
    }

    private static string Attrs(FileAttributes a)
    {
        var l = new List<string>();
        if ((a & FileAttributes.ReadOnly) != 0) l.Add("lecture seule");
        if ((a & FileAttributes.Hidden) != 0) l.Add("caché");
        if ((a & FileAttributes.System) != 0) l.Add("système");
        if ((a & FileAttributes.Archive) != 0) l.Add("archive");
        return l.Count == 0 ? "—" : string.Join(", ", l);
    }

    private static string CountChildren(string dir, CancellationToken ct)
    {
        int files = 0, dirs = 0;
        var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 };
        foreach (var e in new DirectoryInfo(PathUtil.ToLong(dir)).EnumerateFileSystemInfos("*", opt))
        {
            ct.ThrowIfCancellationRequested();
            if (e is DirectoryInfo) dirs++; else files++;
            if (files + dirs >= 100_000) return "plus de 100 000 éléments";
        }
        return $"{Format.Count(dirs, "dossier", "dossiers")}, {Format.Count(files, "fichier", "fichiers")}";
    }

    private static BitmapImage? LoadImage(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(PathUtil.ToLong(path));
            bmp.DecodePixelWidth = 900; // jamais l'image pleine taille en mémoire
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>Lit au plus 24 Ko ; refuse le binaire (octet nul dans les premiers Ko).</summary>
    public static string? ReadText(string path)
    {
        try
        {
            using var fs = new FileStream(PathUtil.ToLong(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buf = new byte[MaxText];
            int n = fs.Read(buf, 0, buf.Length);
            if (Array.IndexOf(buf, (byte)0, 0, Math.Min(n, 4096)) >= 0) return null;
            string s = new UTF8Encoding(false).GetString(buf, 0, n);
            if (fs.Length > n) s += "\n…";
            return s;
        }
        catch { return null; }
    }
}
