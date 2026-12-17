using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Quai.Core;

namespace Quai.Views;

/// <summary>Collection qui sait se remplacer d'un bloc avec une seule notification (Reset) : indispensable pour 100 000 éléments.</summary>
public sealed class BulkCollection : ObservableCollection<FileItem>
{
    public void ReplaceAll(IEnumerable<FileItem> items)
    {
        Items.Clear();
        foreach (var i in items) Items.Add(i);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
