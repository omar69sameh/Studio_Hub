using System.Windows.Controls;
using System.Windows.Input;

namespace StudioHub;

public sealed class PageScrollViewer : ScrollViewer
{
    private const double PixelsPerNotch = 24;

    protected override void OnMouseWheel(MouseWheelEventArgs e) => ScrollPage(this, e);

    internal static void ScrollPage(ScrollViewer viewer, MouseWheelEventArgs e)
    {
        if (e.Handled || e.Delta == 0 || viewer.ScrollableHeight <= 0)
            return;

        double offset = viewer.VerticalOffset - e.Delta * PixelsPerNotch / Mouse.MouseWheelDeltaForOneLine;
        viewer.ScrollToVerticalOffset(Math.Clamp(offset, 0, viewer.ScrollableHeight));
        e.Handled = true;
    }
}
