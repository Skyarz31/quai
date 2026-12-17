using System;
using System.ComponentModel;
using System.IO;
using System.Windows.Media;

namespace Quai.Core;

/// <summary>Un élément affiché dans la liste (fichier, dossier ou lecteur). Léger : le chemin complet est calculé à la demande.</summary>
public sealed class FileItem : INotifyPropertyChanged
{
    public string Dir { get; }
    public string Name { get; private set; }
    public bool IsDir { get; }
    public long Size { get; set; }
    /// <summary>Espace libre (lecteurs seulement), -1 si inconnu.</summary>
    public long Free { get; set; } = -1;
    /// <summary>Taille calculée d'un dossier (-1 : inconnue).</summary>
    public long FolderSize { get; set; } = -1;
    public DateTime Modified { get; set; }
    public FileAttributes Attributes { get; set; }
    public bool IsDrive { get; init; }
    /// <summary>Texte de type imposé (lecteurs).</summary>
    public string? TypeOverride { get; init; }
    public string? Path2 { get; init; }

    private string? _full;
    public string FullPath => Path2 ?? (_full ??= System.IO.Path.Combine(Dir, Name));

    private string? _ext;
    public string Ext => IsDir ? "" : (_ext ??= System.IO.Path.GetExtension(Name));

    public bool IsHidden => (Attributes & FileAttributes.Hidden) != 0;

    private ImageSource? _icon;
    public ImageSource? Icon
    {
        get => _icon;
        set { if (!ReferenceEquals(_icon, value)) { _icon = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon))); } }
    }

    private ImageSource? _thumb;
    public ImageSource? Thumb
    {
        get => _thumb;
        set { if (!ReferenceEquals(_thumb, value)) { _thumb = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumb))); } }
    }

    /// <summary>L'élément visuel qui affiche cet élément (pour le renommage en place). Jamais conservé fortement ailleurs.</summary>
    internal IRenameTarget? Visual { get; set; }

    public FileItem(string dir, string name, bool isDir)
    {
        Dir = dir; Name = name; IsDir = isDir;
    }

    public void Rename(string newName)
    {
        Name = newName; _full = null; _ext = null;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
    }

    public void Touch() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Data"));

    /// <summary>Nom affiché, selon l'option « extensions visibles ».</summary>
    public string DisplayName(bool showExtensions)
    {
        if (IsDir || IsDrive || showExtensions) return Name;
        string ext = Ext;
        return ext.Length > 0 && ext.Length < Name.Length ? Name.Substring(0, Name.Length - ext.Length) : Name;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Un visuel qui sait passer en mode renommage.</summary>
internal interface IRenameTarget
{
    void BeginRename(Action<string> commit, Action cancel);
}
