using System;
using System.IO;
using System.Linq;
using System.Windows.Input;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

public sealed partial class MainWindow
{
    /// <summary>Total Commander style selection keys on the numeric keypad: + select by pattern, - deselect by pattern, * invert.</summary>
    private long _lastTypedKey;

    private bool HandleSelectionKeys(Key key, ModifierKeys mods)
    {
        if (key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9) _lastTypedKey = Environment.TickCount64;   // type-ahead in progress: Space belongs to the name being typed
        if (mods != ModifierKeys.None || Keyboard.FocusedElement is System.Windows.Controls.TextBox) return false;
        switch (key)
        {
            case Key.Space when Environment.TickCount64 - _lastTypedKey > 800: ShowQuickLook(); return true;
            case Key.Add: SelectByPattern(true); return true;
            case Key.Subtract: SelectByPattern(false); return true;
            case Key.Multiply: _view.InvertSelection(); return true;
        }
        return false;
    }

    /// <summary>Space on a file: Quick Look. The arrow keys inside it move the selection of the folder behind it.</summary>
    private void ShowQuickLook()
    {
        if (_view.Selected is not [{ IsDrive: false } item]) return;
        QuickLook.Toggle(this, item, delta =>
        {
            var all = _view.AllShown.ToList();
            int i = _view.Selected.Count == 1 ? all.IndexOf(_view.Selected[0]) : -1;
            int n = i + delta;
            if (i < 0 || n < 0 || n >= all.Count) return null;
            _view.SelectWhere(x => true, false);
            _view.SelectByName(all[n].Name);
            return all[n];
        });
    }

    /// <summary>Opens the disk usage analysis for the selected folder, or the current folder.</summary>
    /// <summary>The two panes when both are shown; otherwise the selected folder, or this one, and another to choose.</summary>
    private void ShowSync()
    {
        static string Real(string p) => FolderReader.IsVirtual(p) || !Directory.Exists(p) ? "" : p;
        string one = _view.Selected is [{ IsDir: true } d] ? d.FullPath : _view.Path;
        SyncWindow.Show(this, Real(_dual ? _viewL.Path : one), _dual ? Real(_viewR.Path) : "", j => Enqueue(j));
    }

    private void ShowDiskUsage() => ShowDiskUsage(false);
    private void ShowDuplicates() => ShowDiskUsage(true);
    private void ShowDiskUsage(bool duplicates)
    {
        string folder = _view.Selected is [{ IsDir: true } one] ? one.FullPath : _view.Path;
        if (FolderReader.IsVirtual(folder) || !Directory.Exists(folder)) { Toast.Show(Tr("Open a folder or drive first.")); return; }
        DiskUsageWindow.Show(this, folder, spec => Navigate(spec), files => Enqueue(new OperationJob(OpKind.Recycle, files)), duplicates);
    }

    /// <summary>Asks for a pattern such as <c>*.jpg; IMG_*</c> and (de)selects the matching items of the active pane.</summary>
    private void SelectByPattern(bool select)
    {
        string? text = Dialogs.Prompt(this, select ? Tr("Select by pattern") : Tr("Deselect by pattern"),
            Tr("Pattern (* and ? allowed, separate several with ;)"), AppSettings.Current.LastPattern);
        if (string.IsNullOrWhiteSpace(text)) return;
        AppSettings.Current.LastPattern = text;
        AppSettings.Notify(raise: false);
        var patterns = text.ToLowerInvariant().Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int n = _view.SelectWhere(i => patterns.Any(p => SearchIndex.Glob(i.Name.ToLowerInvariant(), p.Contains('*') || p.Contains('?') ? p : "*" + p + "*")), select);
        Toast.Show(select ? Plural(n, "{0} item selected", "{0} items selected") : Plural(n, "{0} item deselected", "{0} items deselected"));
        _view.FocusList();
    }
}
