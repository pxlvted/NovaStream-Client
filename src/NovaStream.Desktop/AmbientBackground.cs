using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing = System.Drawing;
using DrawingPixelFormat = System.Drawing.Imaging.PixelFormat;

namespace NovaStream.Desktop;

public sealed class AmbientBackground : Grid
{
    private readonly Image image = new();
    private readonly AlbumArt artwork = new() { CornerRadius = new CornerRadius(0) };
    private readonly MediaElement video = new() { IsMuted = true, Volume = 0, LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual };
    private readonly Border shade = new();
    private readonly DispatcherTimer gifTimer = new(DispatcherPriority.Background);
    private GifFrames? gif;
    private BackgroundSkin skin = new();
    private bool reduceMotion;
    private bool suspended;
    private string? assetPath;
    private bool hasVideo;
    private int maxFps = 30;
    private double corner;
    private LinearGradientBrush? gradientSource;
    private GradientMotion gradientMotion;
    private int gradientCycle;

    internal event Action<string>? MediaFailed;

    public AmbientBackground()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Children.Add(image);
        Children.Add(artwork);
        Children.Add(video);
        Children.Add(shade);
        gifTimer.Tick += (_, _) =>
        {
            if (gif is not null)
                image.Source = gif.Advance();
        };
        video.MediaEnded += (_, _) =>
        {
            if (hasVideo && !reduceMotion && !suspended)
            {
                video.Position = TimeSpan.Zero;
                video.Play();
            }
        };
        video.MediaOpened += (_, _) =>
        {
            if (hasVideo && reduceMotion)
            {
                video.Position = TimeSpan.FromMilliseconds(1);
                video.Pause();
            }
            else
                UpdateMotion();
        };
        video.MediaFailed += (_, _) => Fail("Windows could not play that video. Try an MP4 encoded with H.264.");
        shade.SetResourceReference(Border.BackgroundProperty, "ShadeBrush");
        IsVisibleChanged += (_, _) => UpdateMotion();
        Unloaded += (_, _) => ReleaseMedia();
        Loaded += (_, _) => RefreshAsset();
        SizeChanged += (_, _) => UpdateClip();
        CollapseMedia();
    }

    internal void SetCorner(double radius)
    {
        corner = radius;
        UpdateClip();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // A backdrop fills its host without giving an auto-sized row the
        // intrinsic dimensions of an image or video.
        _ = base.MeasureOverride(availableSize);
        return new Size(0, 0);
    }

    private void UpdateClip() => Clip = corner > 0 && ActualWidth > 0 && ActualHeight > 0
        ? new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), corner, corner) : null;

    internal void Apply(BackgroundSkin next, string? artworkPath, bool staticMotion, int fps)
    {
        var modeChanged = skin.Mode != next.Mode || skin.Asset != next.Asset;
        skin = next;
        reduceMotion = staticMotion;
        maxFps = fps;
        Opacity = skin.Opacity / 100d;
        shade.Opacity = skin.Shade / 100d;
        image.Stretch = video.Stretch = skin.Fit switch
        {
            BackgroundFit.Fit => Stretch.Uniform, BackgroundFit.Stretch => Stretch.Fill, _ => Stretch.UniformToFill
        };
        artwork.SourcePath = artworkPath;
        if (modeChanged && IsLoaded)
            RefreshAsset();
        if (reduceMotion && gif is not null)
            image.Source = gif.First();
        UpdateMotion();
    }

    internal void SetSuspended(bool value)
    {
        if (suspended == value)
            return;
        suspended = value;
        UpdateMotion();
    }

    private void RefreshAsset()
    {
        ReleaseMedia();
        CollapseMedia();
        Background = null;
        gradientSource = null;
        if (skin.Mode == BackgroundMode.Theme)
            return;
        SetResourceReference(BackgroundProperty, "BackdropBrush");
        shade.Visibility = Visibility.Visible;
        if (skin.Mode == BackgroundMode.AlbumArtwork)
        {
            artwork.Visibility = Visibility.Visible;
            return;
        }
        if (skin.Mode != BackgroundMode.ImportedMedia || StudioAssets.Resolve(skin.Asset) is not { } path)
        {
            UpdateMotion();
            return;
        }

        assetPath = path;
        try
        {
            if (StudioAssets.IsVideo(path))
            {
                hasVideo = true;
                video.Visibility = Visibility.Visible;
                video.Source = new Uri(path);
                if (reduceMotion)
                {
                    video.Play();
                    video.Pause();
                }
            }
            else
            {
                if (StudioAssets.IsGif(path))
                    gif = new GifFrames(path);
                image.Source = gif?.First() ?? StudioAssets.ReadBitmap(path, 1600);
                image.Visibility = Visibility.Visible;
            }
            UpdateMotion();
        }
        catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException or OutOfMemoryException or
                                           InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            Fail("That image could not be opened.");
        }
    }

    private void UpdateMotion()
    {
        var active = !reduceMotion && !suspended && IsVisible && IsLoaded;
        UpdateGradient(active);
        if (gif is not null && active)
        {
            gifTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1000d / maxFps, 16));
            gifTimer.Start();
        }
        else
            gifTimer.Stop();
        if (hasVideo)
        {
            if (active)
                video.Play();
            else
                video.Pause();
        }
    }

    private void UpdateGradient(bool active)
    {
        if (skin.Mode != BackgroundMode.Gradient)
            return;
        if (!active || skin.Motion == GradientMotion.Still)
        {
            if (gradientSource is not null)
                SetResourceReference(BackgroundProperty, "BackdropBrush");
            gradientSource = null;
            return;
        }

        if (TryFindResource("BackdropBrush") is not LinearGradientBrush original ||
            ReferenceEquals(gradientSource, original) && gradientMotion == skin.Motion && gradientCycle == skin.CycleSeconds)
            return;
        gradientSource = original;
        gradientMotion = skin.Motion;
        gradientCycle = skin.CycleSeconds;
        var duration = TimeSpan.FromSeconds(skin.CycleSeconds);
        var brush = original.Clone();
        if (skin.Motion == GradientMotion.Drift)
        {
            var rotate = new RotateTransform(0, .5, .5);
            brush.RelativeTransform = rotate;
            rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, duration) { RepeatBehavior = RepeatBehavior.Forever });
        }
        else
        {
            brush.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(1, .46, duration)
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
        }
        Background = brush;
    }

    private void CollapseMedia()
    {
        image.Visibility = artwork.Visibility = video.Visibility = shade.Visibility = Visibility.Collapsed;
    }

    private void Fail(string message)
    {
        ReleaseMedia();
        video.Visibility = image.Visibility = Visibility.Collapsed;
        MediaFailed?.Invoke(message);
    }

    private void ReleaseMedia()
    {
        gifTimer.Stop();
        gif?.Dispose();
        gif = null;
        image.Source = null;
        if (hasVideo || assetPath is not null && video.Source is not null)
        {
            hasVideo = false;
            video.Close();
            video.Source = null;
        }
        assetPath = null;
    }

    private sealed class GifFrames : IDisposable
    {
        private readonly Drawing.Image source;
        private readonly Drawing.Bitmap buffer;
        private readonly Drawing.Graphics graphics;
        private readonly WriteableBitmap bitmap;
        private readonly long[] ends;
        private readonly System.Diagnostics.Stopwatch clock = new();
        private int frame = -1;

        internal GifFrames(string path)
        {
            source = Drawing.Image.FromFile(path);
            var ratio = Math.Min(1d, 960d / Math.Max(source.Width, source.Height));
            var width = Math.Max(1, (int)(source.Width * ratio));
            var height = Math.Max(1, (int)(source.Height * ratio));
            buffer = new Drawing.Bitmap(width, height, DrawingPixelFormat.Format32bppPArgb);
            graphics = Drawing.Graphics.FromImage(buffer);
            graphics.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
            var count = source.GetFrameCount(FrameDimension.Time);
            var data = source.PropertyIdList.Contains(0x5100) ? source.GetPropertyItem(0x5100)?.Value : null;
            ends = new long[Math.Max(count, 1)];
            long elapsed = 0;
            for (var index = 0; index < ends.Length; index++)
            {
                elapsed += data is not null && data.Length >= 4 * (index + 1)
                    ? Math.Clamp(10L * BitConverter.ToInt32(data, index * 4), 20, 60_000) : 100;
                ends[index] = elapsed;
            }
        }

        internal BitmapSource First()
        {
            clock.Restart();
            return Draw(0);
        }

        internal BitmapSource Advance()
        {
            if (ends.Length < 2)
                return bitmap;
            var elapsed = clock.ElapsedMilliseconds % ends[^1];
            var result = Array.BinarySearch(ends, elapsed + 1);
            return Draw(result >= 0 ? result : ~result);
        }

        private BitmapSource Draw(int index)
        {
            if (frame == index)
                return bitmap;
            frame = index;
            source.SelectActiveFrame(FrameDimension.Time, index);
            graphics.Clear(Drawing.Color.Transparent);
            graphics.DrawImage(source, 0, 0, buffer.Width, buffer.Height);
            var rectangle = new Drawing.Rectangle(0, 0, buffer.Width, buffer.Height);
            var bits = buffer.LockBits(rectangle, ImageLockMode.ReadOnly, DrawingPixelFormat.Format32bppPArgb);
            try
            {
                bitmap.WritePixels(new Int32Rect(0, 0, buffer.Width, buffer.Height), bits.Scan0,
                    bits.Stride * buffer.Height, bits.Stride);
            }
            finally
            {
                buffer.UnlockBits(bits);
            }
            return bitmap;
        }

        public void Dispose()
        {
            graphics.Dispose();
            buffer.Dispose();
            source.Dispose();
        }
    }
}
