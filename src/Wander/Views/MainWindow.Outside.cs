using System;
using System.Collections.Generic;
using System.Linq;
using Wander.Core;

namespace Wander.Views;

/// <summary>What the main window tells the rest of Wander (the Open and Save window, the icon near the clock).</summary>
public sealed partial class MainWindow
{
    /// <summary>The folders on screen now: the current one first, then the other tabs and the second pane.</summary>
    internal IReadOnlyList<string> OpenFolders()
    {
        var l = new List<string> { _view.Path };
        l.AddRange(_tabs.Tabs.Select(t => t.Path));
        if (_dual) l.Add(_viewL.Path == _view.Path ? _viewR.Path : _viewL.Path);
        return l.Where(p => p.Length > 0 && !FolderReader.IsVirtual(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
