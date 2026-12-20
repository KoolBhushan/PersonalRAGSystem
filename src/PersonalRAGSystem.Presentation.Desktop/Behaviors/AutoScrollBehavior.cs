using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PersonalRAGSystem.Presentation.Desktop.Behaviors;

/// <summary>
/// Attached behavior that automatically scrolls an Avalonia <see cref="ListBox"/> to the newest item when items are added.
/// </summary>
public static class AutoScrollBehavior
{
    public static readonly AttachedProperty<bool> AutoScrollToBottomProperty =
        AvaloniaProperty.RegisterAttached<ListBox, bool>(
            "AutoScrollToBottom",
            typeof(AutoScrollBehavior));

    private static readonly AttachedProperty<NotifyCollectionChangedEventHandler?> CollectionHandlerProperty =
        AvaloniaProperty.RegisterAttached<ListBox, NotifyCollectionChangedEventHandler?>(
            "CollectionHandler",
            typeof(AutoScrollBehavior));

    static AutoScrollBehavior()
    {
        AutoScrollToBottomProperty.Changed.AddClassHandler<ListBox>((listBox, e) =>
        {
            if (e.NewValue is true)
            {
                listBox.AttachedToVisualTree += OnAttached;
                listBox.DetachedFromVisualTree += OnDetached;
                AttachCollectionHandler(listBox);
            }
            else
            {
                listBox.AttachedToVisualTree -= OnAttached;
                listBox.DetachedFromVisualTree -= OnDetached;
                DetachCollectionHandler(listBox);
            }
        });
    }

    public static bool GetAutoScrollToBottom(ListBox obj) => obj.GetValue(AutoScrollToBottomProperty);
    public static void SetAutoScrollToBottom(ListBox obj, bool value) => obj.SetValue(AutoScrollToBottomProperty, value);

    private static void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is ListBox listBox)
        {
            AttachCollectionHandler(listBox);
            ScrollToBottom(listBox);
        }
    }

    private static void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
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
                Dispatcher.UIThread.Post(() => ScrollToBottom(listBox), DispatcherPriority.Background);
            }
        };

        collection.CollectionChanged += handler;
        listBox.SetValue(CollectionHandlerProperty, handler);
    }

    private static void DetachCollectionHandler(ListBox listBox)
    {
        if (listBox.ItemsSource is INotifyCollectionChanged collection &&
            listBox.GetValue(CollectionHandlerProperty) is { } handler)
        {
            collection.CollectionChanged -= handler;
            listBox.SetValue(CollectionHandlerProperty, null);
        }
    }

    private static void ScrollToBottom(ListBox listBox)
    {
        if (listBox.ItemCount == 0)
            return;

        var scrollViewer = listBox.FindDescendantOfType<ScrollViewer>();
        if (scrollViewer is not null)
            scrollViewer.ScrollToEnd();
        else
            listBox.ScrollIntoView(listBox.ItemCount - 1);
    }
}
