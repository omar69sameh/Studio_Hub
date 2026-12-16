using System.Windows.Controls;
using System.Windows.Input;

namespace StudioHub;

public sealed class PageScrollViewer : ScrollViewer
{
    private const double PixelsPerNotch = 24;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (e.Handled || e.Delta == 0 || ScrollableHeight <= 0)
            return;

        double offset = VerticalOffset - e.Delta * PixelsPerNotch / Mouse.MouseWheelDeltaForOneLine;
        ScrollToVerticalOffset(Math.Clamp(offset, 0, ScrollableHeight));
        e.Handled = true;
    }
}
