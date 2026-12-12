using System.Windows;
using System.Windows.Media;

namespace NovaStream.Desktop;

public sealed class EqualizerCurve : FrameworkElement
{
    private double[] gains = new double[EqualizerSettings.Frequencies.Length];

    public EqualizerCurve()
    {
        IsHitTestVisible = false;
        SetResourceReference(AccentBrushProperty, "AccentBrush");
        SetResourceReference(GuideBrushProperty, "BorderBrush");
    }

    private static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        "AccentBrush", typeof(Brush), typeof(EqualizerCurve), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty GuideBrushProperty = DependencyProperty.Register(
        "GuideBrush", typeof(Brush), typeof(EqualizerCurve), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    internal void Update(double[] values)
    {
        gains = EqualizerSettings.NormalizeGains(values);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0) return;
        var guide = (Brush?)GetValue(GuideBrushProperty) ?? Brushes.Gray;
        var accent = (Brush?)GetValue(AccentBrushProperty) ?? Brushes.Coral;
        var guidePen = new Pen(guide, 1);
        foreach (var level in new[] { .25, .5, .75 })
            context.DrawLine(guidePen, new Point(0, height * level), new Point(width, height * level));

        var step = width / gains.Length;
        var points = gains.Select((gain, index) => new Point(step * (index + .5),
            height * (.5 - gain / 27))).ToArray();
        var geometry = new StreamGeometry();
        using (var figure = geometry.Open())
        {
            figure.BeginFigure(points[0], false, false);
            figure.PolyLineTo(points.Skip(1).ToArray(), true, true);
        }
        geometry.Freeze();
        context.DrawGeometry(null, new Pen(accent, 2.5), geometry);
        foreach (var point in points)
        {
            context.DrawEllipse(accent, null, point, 3.5, 3.5);
            context.DrawEllipse(null, new Pen(accent, 1), point, 6, 6);
        }
    }
}
