using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NovaStream.Desktop;

internal static class StudioMotion
{
    internal static void Animate(FrameworkElement element, DesktopSettings view)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.RenderTransform = Transform.Identity;
        if (view.ReduceMotion || view.Studio.Transition == PageMotion.None || !SystemParameters.ClientAreaAnimation)
            return;
        var duration = TimeSpan.FromMilliseconds(view.Studio.TransitionDuration);
        var easing = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.58, 1, duration) { EasingFunction = easing });
        if (view.Studio.Transition == PageMotion.Slide)
        {
            var shift = new TranslateTransform();
            element.RenderTransform = shift;
            shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(19, 0, duration) { EasingFunction = easing });
        }
        else if (view.Studio.Transition == PageMotion.Zoom)
        {
            var scale = new ScaleTransform();
            element.RenderTransform = scale;
            var zoom = new DoubleAnimation(.92, 1, duration) { EasingFunction = easing };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
        }
    }
}
