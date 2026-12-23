using System;
using System.ComponentModel;
using System.IO;
using System.Windows.Media;

namespace Wander.Core;

/// <summary>An item shown in the list (file, folder or drive). Lightweight: the full path is computed on demand.</summary>
public sealed class FileItem : INotifyPropertyChanged
{
    public string Dir { get; }
    public string Name { get; private set; }
    public bool IsDir { get; }
    public long Size { get; set; }
    /// <summary>Free space (drives only), -1 if unknown.</summary>
    public long Free { get; set; } = -1;
    /// <summary>Computed size of a folder (-1: unknown).</summary>
    public long FolderSize { get; set; } = -1;
    public DateTime Modified { get; set; }
    public DateTime Created { get; set; }
    /// <summary>"1920 × 1080" for images once read (null: not read yet).</summary>
    public string? Dimensions { get; set; }
    public FileAttributes Attributes { get; set; }
    public bool IsDrive { get; init; }
    /// <summary>Forced type text (drives).</summary>
    public string? TypeOverride { get; init; }
    public string? Path2 { get; init; }
    /// <summary>OneDrive status (None outside a OneDrive folder). Filled in after the list is shown.</summary>
    public CloudState Cloud { get; private set; }

    public void SetCloud(CloudState state)
    {
        if (Cloud == state) return;
        Cloud = state;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Cloud)));
    }

    /// <summary>Set for items shown inside the Recycle Bin: where they came from and when they were deleted.</summary>
    public BinInfo? Bin { get; init; }

    private string? _full;
    public string FullPath => Path2 ?? (_full ??= System.IO.Path.Combine(Dir, Name));

    private string? _ext;
    public string Ext => IsDir ? "" : (_ext ??= System.IO.Path.GetExtension(Name));

    private byte[]? _nameKey;
    /// <summary>Place of the name in the alphabet (see <see cref="NameOrder"/>), worked out once.</summary>
    internal byte[] NameKey => _nameKey ??= NameOrder.Key(Name);

    /// <summary>Group label for the current "Group by" mode; read by the list's group headers.</summary>
    public string Group => Grouping.Of(this, AppSettings.Current.GroupBy, DateTime.Now).Label;

    public bool IsHidden => (Attributes & FileAttributes.Hidden) != 0;

    /// <summary>Tells the row showing this item to redraw (its type name or generic icon has just been loaded).</summary>
    public void NotifyRefresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Refresh"));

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

    /// <summary>The visual that shows this item (for in-place renaming). Never held strongly elsewhere.</summary>
    internal IRenameTarget? Visual { get; set; }

    public FileItem(string dir, string name, bool isDir)
    {
        Dir = dir; Name = name; IsDir = isDir;
    }

    /// <summary>The name, so that screen readers announce files by name.</summary>
    public override string ToString() => Name;

    public void Rename(string newName)
    {
        Name = newName; _full = null; _ext = null; _nameKey = null;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
    }

    public void Touch() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Data"));

    /// <summary>Displayed name, according to the "show extensions" option.</summary>
    public string DisplayName(bool showExtensions)
    {
        if (IsDir || IsDrive || showExtensions) return Name;
        string ext = Ext;
        return ext.Length > 0 && ext.Length < Name.Length ? Name.Substring(0, Name.Length - ext.Length) : Name;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>A visual that can switch to rename mode.</summary>
internal interface IRenameTarget
{
    void BeginRename(Action<string> commit, Action cancel);
}
