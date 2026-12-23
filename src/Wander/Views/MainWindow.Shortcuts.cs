using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;

namespace Wander.Views;

/// <summary>The page of keyboard shortcuts (F1, "?", the palette or the settings).</summary>
public sealed partial class MainWindow
{
    private ShortcutSheet? _sheet;

    public void ShowShortcuts()
    {
        _sheet ??= new ShortcutSheet(EditShortcuts, () => _view.FocusList());
        if (!_overlayRoot!.Children.Contains(_sheet)) { Panel.SetZIndex(_sheet, 60); _overlayRoot.Children.Add(_sheet); }
        _sheet.Open(_keys.All.Select(k => (Tr(k.Command), k.Gesture)));
    }

    /// <summary>True when the page is open: the keys are for it, and none reaches the files behind.</summary>
    private bool SheetTakes(Key key)
    {
        if (_sheet is not { IsOpen: true }) return false;
        if (key is Key.Tab or Key.Enter or Key.Space) return false;      // its two buttons
        _sheet.OnKey(key);
        return true;
    }

    /// <summary>"?" cannot be in a file name, so it never belongs to a name being typed.</summary>
    private void OnQuestionMark(object sender, TextCompositionEventArgs e)
    {
        if (e.Text != "?" || Keyboard.FocusedElement is TextBox || _sheet is { IsOpen: true }) return;
        ShowShortcuts();
        e.Handled = true;
    }
}
