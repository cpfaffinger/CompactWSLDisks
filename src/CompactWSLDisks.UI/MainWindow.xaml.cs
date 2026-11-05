using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using CompactWSLDisks.UI.ViewModels;

namespace CompactWSLDisks.UI;

public partial class MainWindow : Window
{
    private bool _scrollPending;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is MainViewModel oldVm)
        {
            oldVm.Log.CollectionChanged -= OnLogChanged;
        }

        if (e.NewValue is MainViewModel vm)
        {
            vm.Log.CollectionChanged += OnLogChanged;
        }
    }

    /// <summary>
    /// Keeps the newest log line visible. The scroll must not happen inside the
    /// CollectionChanged handler: this handler runs before the ListBox's own one,
    /// and measuring the list at that point makes the item container generator
    /// inconsistent with the collection. So it is deferred to the dispatcher and
    /// coalesced when many lines arrive at once.
    /// </summary>
    private void OnLogChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Add || _scrollPending)
        {
            return;
        }

        _scrollPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _scrollPending = false;
            int count = LogList.Items.Count;
            if (count == 0)
            {
                return;
            }

            LogList.ScrollIntoView(LogList.Items[count - 1]);
            FindScrollViewer(LogList)?.ScrollToBottom();
        }));
    }

    private static System.Windows.Controls.ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        int children = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < children; i++)
        {
            DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is System.Windows.Controls.ScrollViewer viewer)
            {
                return viewer;
            }

            System.Windows.Controls.ScrollViewer? nested = FindScrollViewer(child);
            if (nested != null)
            {
                return nested;
            }
        }

        return null;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.IsRunning)
        {
            MessageBoxResult answer = MessageBox.Show(
                "Ein Lauf ist noch aktiv. Wird das Fenster geschlossen, bleibt WSL möglicherweise gestoppt.\n\nTrotzdem beenden?",
                "CompactWSLDisks", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }

        base.OnClosing(e);
    }
}
