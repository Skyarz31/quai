using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>The inside of a ZIP file in the list: the strip that says so and takes the files out, opening and dragging a file of it.</summary>
public sealed partial class FolderView
{
    private Border? _zipBar;
    private Button? _zipSome;

    /// <summary>Null: everything in the archive; else the names selected in the open folder of it.</summary>
    public event Action<IReadOnlyCollection<string>?>? ZipExtractRequested;

    public bool IsInZip { get; private set; }

    /// <summary>Called for each folder that opens.</summary>
    private void ShowZipBar(string path)
    {
        IsInZip = ZipFolder.Is(path);
        if (!IsInZip) { if (_zipBar != null) _zipBar.Visibility = Visibility.Collapsed; return; }
        if (_zipBar == null)
        {
            Button Make(string text, Action go)
            {
                var b = new Button { Style = (Style)Application.Current.Resources["WanderButton"], Content = text, Margin = new Thickness(0, 0, 8, 0) };
                b.Click += (_, _) => go();
                return b;
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Make(Tr("Extract all"), () => ZipExtractRequested?.Invoke(null)));
            row.Children.Add(_zipSome = Make(Tr("Extract selected"), () => ZipExtractRequested?.Invoke(Selected.Select(i => i.Name).ToList())));
            var note = new TextBlock { Text = Tr("Inside a ZIP file: read only. Copy (Ctrl+C) takes files out."), VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5, Margin = new Thickness(6, 0, 0, 0) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            row.Children.Add(note);
            _zipBar = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 6, 10, 6), Child = row };
            _zipBar.SetResourceReference(Border.BackgroundProperty, "TPanelBrush");
            _zipBar.SetResourceReference(Border.BorderBrushProperty, "TLineBrush");
            SetRow(_zipBar, 0);
            Children.Add(_zipBar);
            _list.SelectionChanged += (_, _) => _zipSome!.IsEnabled = _list.SelectedItems.Count > 0;
        }
        _zipSome!.IsEnabled = false;
        _zipBar.Visibility = Visibility.Visible;
    }

    /// <summary>A file of the archive opens from its copy in the temporary folder.</summary>
    private async void OpenFromZip(FileItem it)
    {
        if (it.Size > 50_000_000) Toast.Show(Tr("Extracting…"));
        string? file;
        try { file = await ZipFolder.LocalAsync(it.FullPath); }
        catch (Exception ex) { Toast.Show(Tr("Extraction failed: {0}", ex.Message), true); return; }
        if (file == null) { Toast.Show(Tr("This file is damaged or protected by a password."), true); return; }
        if (it.Ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)) { NavigateRequested?.Invoke(file); return; }        // an archive in the archive
        string? err = FileLauncher.Open(file);
        if (err != null) Toast.Show(Tr("Could not open this file: {0}", err), true);
    }

    /// <summary>Paths to hand over when items of the archive are dragged out: they are extracted when the drag starts, so only a reasonable size.</summary>
    private string[] TakeOutForDrag()
    {
        var sel = Selected;
        if (sel.Sum(i => Math.Max(0, i.IsDir ? i.FolderSize : i.Size)) > 100L * 1024 * 1024) { Toast.Show(Tr("Too large to drag out: use Extract selected.")); return Array.Empty<string>(); }
        try { return ZipFolder.TakeOut(_path, sel.Select(i => i.Name).ToList(), new List<string>()).ToArray(); }
        catch (Exception ex) { Toast.Show(Tr("Extraction failed: {0}", ex.Message), true); return Array.Empty<string>(); }
    }
}
