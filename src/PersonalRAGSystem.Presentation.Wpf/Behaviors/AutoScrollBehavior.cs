using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PersonalRAGSystem.Presentation.Wpf.Behaviors;

/// <summary>
/// Attached behavior that automatically scrolls a <see cref="ListBox"/> to the newest item when items are added.
/// </summary>
public static class AutoScrollBehavior
{
    public static readonly DependencyProperty AutoScrollToBottomProperty =
        DependencyProperty.RegisterAttached(
            "AutoScrollToBottom",
            typeof(bool),
            typeof(AutoScrollBehavior),
            new PropertyMetadata(false, OnAutoScrollToBottomChanged));

    private static readonly DependencyProperty CollectionHandlerProperty =
        DependencyProperty.RegisterAttached(
            "CollectionHandler",
            typeof(NotifyCollectionChangedEventHandler),
            typeof(AutoScrollBehavior));

    public static bool GetAutoScrollToBottom(DependencyObject obj) =>
        (bool)obj.GetValue(AutoScrollToBottomProperty);

    public static void SetAutoScrollToBottom(DependencyObject obj, bool value) =>
        obj.SetValue(AutoScrollToBottomProperty, value);

    private static void OnAutoScrollToBottomChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListBox listBox)
            return;

        if ((bool)e.NewValue)
        {
            listBox.Loaded += OnListBoxLoaded;
            listBox.Unloaded += OnListBoxUnloaded;
            AttachCollectionHandler(listBox);
        }
        else
        {
            listBox.Loaded -= OnListBoxLoaded;
            listBox.Unloaded -= OnListBoxUnloaded;
            DetachCollectionHandler(listBox);
        }
    }

    private static void OnListBoxLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is ListBox listBox)
        {
            AttachCollectionHandler(listBox);
            ScrollToBottom(listBox);
        }
    }

    private static void OnListBoxUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is ListBox listBox)
            DetachCollectionHandler(listBox);
    }

    private static void AttachCollectionHandler(ListBox listBox)
    {
        if (listBox.ItemsSource is not INotifyCollectionChanged collection)
            return;

        DetachCollectionHandler(listBox);

        NotifyCollectionChangedEventHandler handler = (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Add || args.Action == NotifyCollectionChangedAction.Reset)
            {
                listBox.Dispatcher.BeginInvoke(() => ScrollToBottom(listBox));
            }
        };

        collection.CollectionChanged += handler;
        listBox.SetValue(CollectionHandlerProperty, handler);
    }

    private static void DetachCollectionHandler(ListBox listBox)
    {
        if (listBox.ItemsSource is INotifyCollectionChanged collection &&
            listBox.GetValue(CollectionHandlerProperty) is NotifyCollectionChangedEventHandler handler)
        {
            collection.CollectionChanged -= handler;
            listBox.ClearValue(CollectionHandlerProperty);
        }
    }

    private static void ScrollToBottom(ListBox listBox)
    {
        if (listBox.Items.Count == 0)
            return;

        var scrollViewer = FindVisualChild<ScrollViewer>(listBox);
        if (scrollViewer is not null)
        {
            scrollViewer.ScrollToEnd();
        }
        else
        {
            listBox.ScrollIntoView(listBox.Items[^1]);
        }
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
                return match;

            var descendant = FindVisualChild<T>(child);
            if (descendant is not null)
                return descendant;
        }

        return null;
    }
}
