using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Wander.Core;

namespace Wander.Views;

/// <summary>Collection that can replace itself in one go with a single notification (Reset): essential for 100,000 items.</summary>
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
