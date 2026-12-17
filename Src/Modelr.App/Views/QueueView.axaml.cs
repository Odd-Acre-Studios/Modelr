using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Modelr.App.Views;

public sealed partial class QueueView : UserControl
{
    public QueueView()
    {
        InitializeComponent();
        // The newest output stays in view, unless it has been scrolled up to read.
        Lines.Items.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add && LineScroll.Offset.Y >= LineScroll.Extent.Height - LineScroll.Viewport.Height - 30)
                Dispatcher.UIThread.Post(LineScroll.ScrollToEnd, DispatcherPriority.Background);
        };
    }
}
