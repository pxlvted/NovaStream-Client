using System.Windows;
using System.Windows.Media;

namespace NovaStream.Desktop;

public sealed class AudioVisualizer : FrameworkElement
{
    private StudioPreferences options = new();
    private readonly double[] levels = new double[AudioFrame.Size];
    private AudioFrame? frame;
    private Brush fill = Brushes.Transparent;
    private Pen pen = new(Brushes.Transparent, 2);

    public AudioVisualizer() => IsHitTestVisible = false;

    internal void Apply(StudioPreferences preferences, IReadOnlyDictionary<string, Color> palette)
    {
        options = preferences;
        fill = preferences.UseGradient
            ? StudioPalette.Gradient(palette["VisualizerStart"], palette["VisualizerEnd"], 65)
            : StudioPalette.Brush(palette["VisualizerStart"]);
        pen = new Pen(fill, 2);
        pen.Freeze();
        Opacity = preferences.VisualizerOpacity / 100d;
        InvalidateVisual();
    }

    internal void Update(AudioFrame? value)
    {
        if (frame is null && value is null && levels.All(level => Math.Abs(level) < .003))
            return;
        frame = value;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        if (options.Visualizer == VisualizerMode.Off || ActualWidth <= 0 || ActualHeight <= 0)
            return;
        var count = options.VisualizerBars;
        var width = ActualWidth;
        var height = ActualHeight;
        var sensitivity = options.VisualizerSensitivity / 100d;
        var smoothing = options.VisualizerSmoothing / 100d;
        var useWaveform = options.Visualizer == VisualizerMode.Waveform;
        var source = useWaveform ? frame?.Waveform : frame?.Spectrum;
        for (var i = 0; i < count; i++)
        {
            var sample = source is null ? 0 : source[Math.Min(source.Length - 1, i * source.Length / count)];
            var target = Math.Clamp(sample * sensitivity * (useWaveform ? 2.8 : 1), useWaveform ? -1 : 0, 1);
            if (options.Visualizer == VisualizerMode.Peaks && frame is not null)
                target = .4 * target + .6 * Math.Clamp(frame.Peak * sensitivity * 2, 0, 1);
            levels[i] = levels[i] * smoothing + target * (1 - smoothing);
        }
        if (useWaveform)
        {
            var line = new StreamGeometry();
            using (var geometry = line.Open())
            {
                geometry.BeginFigure(new Point(0, height / 2), false, false);
                for (var i = 0; i < count; i++)
                    geometry.LineTo(new Point(width * (i + .5) / count, height * (.5 - levels[i] * .43)), true, true);
                geometry.LineTo(new Point(width, height / 2), true, true);
            }
            context.DrawGeometry(null, pen, line);
            return;
        }
        if (options.Visualizer == VisualizerMode.Ring)
        {
            var center = new Point(width / 2, height / 2);
            var radius = Math.Min(width, height) * .24;
            for (var i = 0; i < count; i++)
            {
                var angle = 2 * Math.PI * i / count;
                var x = Math.Cos(angle);
                var y = Math.Sin(angle);
                var outer = radius * (1.08 + .78 * levels[i]);
                context.DrawLine(pen, new Point(center.X + x * radius, center.Y + y * radius),
                    new Point(center.X + x * outer, center.Y + y * outer));
            }
            return;
        }
        var step = width / count;
        var barWidth = Math.Max(1, step * (1 - options.VisualizerGap / 100d));
        for (var i = 0; i < count; i++)
        {
            var x = (i + .5) * step;
            var barHeight = Math.Max(2, levels[i] * (height - 5));
            if (options.Visualizer == VisualizerMode.Dots)
            {
                var dot = Math.Max(1.5, Math.Min(5, barWidth * .47));
                context.DrawEllipse(fill, null, new Point(x, Math.Max(dot, height - barHeight - dot)), dot, dot);
            }
            else
            {
                var y = options.Visualizer switch
                {
                    VisualizerMode.Mirror => (height - barHeight) / 2,
                    VisualizerMode.Peaks => Math.Max(0, height - barHeight - 2),
                    _ => height - barHeight
                };
                context.DrawRoundedRectangle(fill, null, new Rect(x - barWidth / 2, y, barWidth,
                    options.Visualizer == VisualizerMode.Peaks ? 3 : barHeight), 2.5, 2.5);
            }
        }
    }
}
