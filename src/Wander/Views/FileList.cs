using System.Collections;
using System.Windows.Controls;

namespace Wander.Views;

/// <summary>A ListBox whose selection can be set at once: item by item, WPF announces each one, and thousands of files take minutes.</summary>
internal sealed class FileList : ListBox
{
    /// <summary>Where Shift + arrow starts from. The item must be on screen.</summary>
    public void StartFrom(object item) { if (ItemContainerGenerator.ContainerFromItem(item) != null) AnchorItem = item; }

    /// <summary>Selects these items and no other.</summary>
    public void Select(IList items)
    {
        if (items.Count == 0) UnselectAll();
        else if (items.Count == Items.Count) SelectAll();
        else if (items.Count == 1 && Items.IndexOf(items[0]) is >= 0 and var at) { UnselectAll(); SelectedIndex = at; }     // the only quick way when the list has groups
        else SetSelectedItems(items);
    }
}
