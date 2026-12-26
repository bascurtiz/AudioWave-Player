using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace AudioWavePlayer.Models;

/// <summary>
/// ObservableCollection with a single-notification ReplaceAll operation so loading
/// thousands of tracks never freezes the WPF UI thread with thousands of CollectionChanged events.
/// </summary>
public sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    public void ReplaceAll(IEnumerable<T> items)
    {
        CheckReentrancy();
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
