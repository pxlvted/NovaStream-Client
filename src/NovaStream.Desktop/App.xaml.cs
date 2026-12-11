using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace NovaStream.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(ScrollMoreGently));
        base.OnStartup(e);
    }

    private static void ScrollMoreGently(object sender, MouseWheelEventArgs e)
    {
        const double pixelsPerWheelNotch = 32;
        var distance = -e.Delta / 120.0 * pixelsPerWheelNotch;
        var source = e.OriginalSource as DependencyObject;

        while (source is not null)
        {
            if (source is ScrollViewer viewer && viewer.ScrollableHeight > 0)
            {
                var offset = Math.Clamp(viewer.VerticalOffset + distance, 0, viewer.ScrollableHeight);
                if (offset != viewer.VerticalOffset)
                {
                    viewer.ScrollToVerticalOffset(offset);
                    e.Handled = true;
                    return;
                }
            }

            source = source is Visual or Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
    }
}
