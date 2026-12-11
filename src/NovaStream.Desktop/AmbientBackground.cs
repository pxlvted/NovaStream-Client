using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing = System.Drawing;
using DrawingPixelFormat = System.Drawing.Imaging.PixelFormat;

namespace NovaStream.Desktop;

public sealed class AmbientBackground : Grid
{
    private readonly Border themedImage = new();
    private readonly Border themedNext = new() { Opacity = 0 };
    private readonly Image image = new();
    private readonly AlbumArt artwork = new() { CornerRadius = new CornerRadius(0) };
    private readonly MediaElement video = new() { IsMuted = true, Volume = 0, LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual };
    private readonly Border shade = new();
    private readonly Image snow = new() { Stretch = Stretch.Fill, Opacity = .65 };
    private readonly DispatcherTimer gifTimer = new(DispatcherPriority.Background);
    private readonly DispatcherTimer slideTimer = new(DispatcherPriority.Background);
    private readonly DispatcherTimer parallaxTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly TranslateTransform currentPan = new();
    private readonly TranslateTransform nextPan = new();
    private GifFrames? gif;
    private GifFrames? snowGif;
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
    private static readonly Dictionary<string, BitmapSource> WinterBitmaps = [];
    private string[]? cycleAssets;
    private int sceneIndex = -1;
    private bool transitioning;
    private double panX;
    private double panY;
    private double targetPanX;
    private double targetPanY;
    private Window? mouseWindow;

    internal event Action<string>? MediaFailed;

    public AmbientBackground()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        ConfigureParallax(themedImage, currentPan);
        ConfigureParallax(themedNext, nextPan);
        Children.Add(themedImage);
        Children.Add(themedNext);
        Children.Add(image);
        Children.Add(artwork);
        Children.Add(video);
        Children.Add(shade);
        Children.Add(snow);
        gifTimer.Tick += (_, _) =>
        {
            if (gif is not null)
                image.Source = gif.Advance();
            if (snowGif is not null)
                snow.Source = snowGif.Advance();
        };
        slideTimer.Tick += (_, _) => AdvanceWinterScene();
        parallaxTimer.Tick += (_, _) => StepParallax();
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
        Unloaded += (_, _) => { DetachMouse(); ReleaseMedia(); };
        Loaded += (_, _) => { AttachMouse(); RefreshAsset(); };
        SizeChanged += (_, _) => { UpdateClip(); UpdateWinterCrops(); };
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

    private static void ConfigureParallax(Border layer, TranslateTransform pan)
    {
        layer.RenderTransformOrigin = new Point(.5, .5);
        var transform = new TransformGroup();
        transform.Children.Add(new ScaleTransform(1.08, 1.16));
        transform.Children.Add(pan);
        layer.RenderTransform = transform;
    }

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
        UpdateWinterCrops();
        artwork.SourcePath = artworkPath;
        if (modeChanged && IsLoaded)
            RefreshAsset();
        if (reduceMotion && gif is not null)
            image.Source = gif.First();
        if (reduceMotion && snowGif is not null)
            snow.Source = snowGif.First();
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
                if (StudioAssets.IsBundledWinterAsset(skin.Asset))
                {
                    cycleAssets = StudioAssets.WinterSet(skin.Asset);
                    sceneIndex = cycleAssets is null ? -1 : Array.IndexOf(cycleAssets, skin.Asset);
                    themedImage.Background = WinterBrush(skin.Asset!, path);
                    themedImage.Visibility = Visibility.Visible;
                    var snowPath = Path.Combine(AppContext.BaseDirectory, "Assets", "winter-snow.gif");
                    snowGif = new GifFrames(snowPath);
                    snow.Source = snowGif.First();
                    snow.Visibility = Visibility.Visible;
                }
                else
                {
                    if (StudioAssets.IsGif(path))
                        gif = new GifFrames(path);
                    image.Source = gif?.First() ?? StudioAssets.ReadBitmap(path, 1600);
                    image.Visibility = Visibility.Visible;
                }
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
        slideTimer.Interval = TimeSpan.FromSeconds(skin.CycleSeconds);
        if (sceneIndex >= 0 && active && SystemParameters.ClientAreaAnimation)
            slideTimer.Start();
        else
        {
            slideTimer.Stop();
            CancelWinterTransition();
        }
        if (!active || sceneIndex < 0 || !SystemParameters.ClientAreaAnimation)
            ResetParallax();
        if ((gif is not null || snowGif is not null) && active)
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

    private ImageBrush WinterBrush(string id, string path)
    {
        if (!WinterBitmaps.TryGetValue(path, out var bitmap))
            WinterBitmaps[path] = bitmap = StudioAssets.ReadBitmap(path, 1600);
        var brush = new ImageBrush(bitmap) { ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
        UpdateWinterCrop(brush, id);
        return brush;
    }

    private void UpdateWinterCrops()
    {
        if (themedImage.Background is ImageBrush current &&
            StudioAssets.IsBundledWinterAsset(cycleAssets is not null && sceneIndex >= 0 ? cycleAssets[sceneIndex] : skin.Asset))
            UpdateWinterCrop(current, cycleAssets is not null && sceneIndex >= 0 ? cycleAssets[sceneIndex] : skin.Asset!);
        if (themedNext.Background is ImageBrush next && cycleAssets is not null && sceneIndex >= 0)
            UpdateWinterCrop(next, cycleAssets[(sceneIndex + 1) % cycleAssets.Length]);
    }

    private void UpdateWinterCrop(ImageBrush brush, string id)
    {
        if (skin.Fit != BackgroundFit.Fill || brush.ImageSource is not BitmapSource source || ActualWidth < 1 || ActualHeight < 1)
        {
            brush.Viewbox = new Rect(0, 0, 1, 1);
            brush.Stretch = skin.Fit == BackgroundFit.Fit ? Stretch.Uniform : Stretch.Fill;
            return;
        }

        var imageRatio = source.PixelWidth / (double)source.PixelHeight;
        var panelRatio = ActualWidth / ActualHeight;
        var (focusX, focusY) = WinterFocus(id);
        if (panelRatio >= imageRatio)
        {
            var height = imageRatio / panelRatio;
            brush.Viewbox = new Rect(0, Math.Clamp(focusY - height / 2, 0, 1 - height), 1, height);
        }
        else
        {
            var width = panelRatio / imageRatio;
            brush.Viewbox = new Rect(Math.Clamp(focusX - width / 2, 0, 1 - width), 0, width, 1);
        }
        brush.Stretch = Stretch.Fill;
    }

    private static (double X, double Y) WinterFocus(string id) => id switch
    {
        StudioAssets.WinterMarketAsset => (.85, .22),
        StudioAssets.WinterLibraryAsset => (.85, .22),
        StudioAssets.WinterObservatoryAsset => (.85, .24),
        StudioAssets.WinterInnAsset => (.85, .28),
        StudioAssets.WinterTeahouseAsset => (.85, .24),
        StudioAssets.WinterLodgeAsset => (.85, .27),
        _ => (.82, .43)
    };

    private void AdvanceWinterScene()
    {
        if (transitioning || sceneIndex < 0)
            return;
        if (cycleAssets is null)
            return;
        var nextIndex = (sceneIndex + 1) % cycleAssets.Length;
        var nextId = cycleAssets[nextIndex];
        if (StudioAssets.Resolve(nextId) is not { } path)
            return;
        try
        {
            themedNext.Background = WinterBrush(nextId, path);
        }
        catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException or OutOfMemoryException)
        {
            slideTimer.Stop();
            return;
        }
        themedNext.Visibility = Visibility.Visible;
        themedNext.Opacity = 0;
        transitioning = true;
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(1400))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        fade.Completed += (_, _) =>
        {
            if (!transitioning)
                return;
            transitioning = false;
            themedNext.BeginAnimation(OpacityProperty, null);
            themedImage.Background = themedNext.Background;
            themedNext.Background = null;
            themedNext.Opacity = 0;
            themedNext.Visibility = Visibility.Collapsed;
            sceneIndex = nextIndex;
        };
        themedNext.BeginAnimation(OpacityProperty, fade);
    }

    private void CancelWinterTransition()
    {
        if (!transitioning)
            return;
        transitioning = false;
        themedNext.BeginAnimation(OpacityProperty, null);
        themedNext.Background = null;
        themedNext.Opacity = 0;
        themedNext.Visibility = Visibility.Collapsed;
    }

    private void AttachMouse()
    {
        mouseWindow = Window.GetWindow(this);
        if (mouseWindow is null)
            return;
        mouseWindow.PreviewMouseMove += WindowMouseMove;
        mouseWindow.MouseLeave += WindowMouseLeave;
    }

    private void DetachMouse()
    {
        if (mouseWindow is null)
            return;
        mouseWindow.PreviewMouseMove -= WindowMouseMove;
        mouseWindow.MouseLeave -= WindowMouseLeave;
        mouseWindow = null;
    }

    private void WindowMouseMove(object sender, MouseEventArgs e)
    {
        if (sceneIndex < 0 || reduceMotion || suspended || !IsVisible || mouseWindow is null ||
            !SystemParameters.ClientAreaAnimation || mouseWindow.ActualWidth <= 0 || mouseWindow.ActualHeight <= 0)
            return;
        var point = e.GetPosition(mouseWindow);
        targetPanX = Math.Clamp((point.X / mouseWindow.ActualWidth - .5) * -10, -5, 5);
        targetPanY = Math.Clamp((point.Y / mouseWindow.ActualHeight - .5) * -8, -4, 4);
        parallaxTimer.Start();
    }

    private void WindowMouseLeave(object sender, MouseEventArgs e)
    {
        targetPanX = targetPanY = 0;
        if (sceneIndex >= 0 && !reduceMotion)
            parallaxTimer.Start();
    }

    private void StepParallax()
    {
        panX += (targetPanX - panX) * .2;
        panY += (targetPanY - panY) * .2;
        currentPan.X = nextPan.X = panX;
        currentPan.Y = nextPan.Y = panY;
        if (Math.Abs(targetPanX - panX) < .05 && Math.Abs(targetPanY - panY) < .05)
            parallaxTimer.Stop();
    }

    private void ResetParallax()
    {
        parallaxTimer.Stop();
        panX = panY = targetPanX = targetPanY = 0;
        currentPan.X = nextPan.X = 0;
        currentPan.Y = nextPan.Y = 0;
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
        themedImage.Visibility = themedNext.Visibility = image.Visibility = artwork.Visibility = video.Visibility = shade.Visibility = snow.Visibility = Visibility.Collapsed;
    }

    private void Fail(string message)
    {
        ReleaseMedia();
        CollapseMedia();
        MediaFailed?.Invoke(message);
    }

    private void ReleaseMedia()
    {
        gifTimer.Stop();
        slideTimer.Stop();
        CancelWinterTransition();
        ResetParallax();
        gif?.Dispose();
        gif = null;
        themedImage.Background = null;
        themedNext.Background = null;
        cycleAssets = null;
        sceneIndex = -1;
        snowGif?.Dispose();
        snowGif = null;
        snow.Source = null;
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
