using Avalonia.Controls;
using Avalonia.Threading;

namespace Modelr.App.Views;

public sealed partial class QueueView : UserControl
{
    public QueueView()
    {
        InitializeComponent();
        // The newest output stays in view, unless it has been scrolled up to read. Only while it is showing.
        Lines.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty && IsAttachedToVisualTree()
                && LineScroll.Offset.Y >= LineScroll.Extent.Height - LineScroll.Viewport.Height - 30)
                Dispatcher.UIThread.Post(LineScroll.ScrollToEnd, DispatcherPriority.Background);
        };
    }

    private bool IsAttachedToVisualTree() => TopLevel.GetTopLevel(this) is not null;
}
