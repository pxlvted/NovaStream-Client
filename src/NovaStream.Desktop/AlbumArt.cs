using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NovaStream.Desktop;

internal sealed class ArtworkCache(NovaApi api, CancellationToken sessionToken)
{
    private static readonly HttpClient PublicImages = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(12)
    };
    private readonly ConcurrentDictionary<Uri, Lazy<Task<ImageSource?>>> covers = new();
    private readonly SemaphoreSlim slots = new(6);

    internal Task<ImageSource?> LoadAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Uri.TryCreate(api.Server, path, out var address))
            return Task.FromResult<ImageSource?>(null);
        var local = ServerConnection.IsSameOrigin(api.Server, address.AbsoluteUri);
        if (!local && (address.Scheme != "https" || address.UserInfo.Length > 0))
            return Task.FromResult<ImageSource?>(null);

        if (covers.Count > 300)
        {
            foreach (var key in covers.Keys.Take(50))
                covers.TryRemove(key, out _);
        }
        return covers.GetOrAdd(address, uri => new Lazy<Task<ImageSource?>>(() =>
            Task.Run(() => DecodeAsync(uri, local), sessionToken))).Value;
    }

    private async Task<ImageSource?> DecodeAsync(Uri address, bool local)
    {
        await slots.WaitAsync(sessionToken);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            byte[]? bytes;
            if (local)
                bytes = await api.ReadCoverAsync(address, timeout.Token);
            else
            {
                using var response = await PublicImages.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                bytes = await NovaApi.ReadImageAsync(response, timeout.Token);
            }
            if (bytes is null)
                return null;
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.DecodePixelWidth = 480;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or
            IOException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            slots.Release();
        }
    }
}

public sealed class AlbumArt : Border
{
    private static readonly LinearGradientBrush Fallback = MakeFallback();
    private int generation;

    public static readonly DependencyProperty SourcePathProperty = DependencyProperty.Register(
        nameof(SourcePath), typeof(string), typeof(AlbumArt), new PropertyMetadata(null, ArtworkChanged));

    internal static readonly DependencyProperty CacheProperty = DependencyProperty.RegisterAttached(
        "Cache", typeof(ArtworkCache), typeof(AlbumArt),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, ArtworkChanged));

    public string? SourcePath { get => (string?)GetValue(SourcePathProperty); set => SetValue(SourcePathProperty, value); }

    public AlbumArt()
    {
        CornerRadius = new CornerRadius(8);
        Background = Fallback;
        Child = new TextBlock
        {
            Text = "♫", Foreground = Brushes.White, Opacity = .68, FontSize = 20,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
        };
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => generation++;
    }

    private static void ArtworkChanged(DependencyObject source, DependencyPropertyChangedEventArgs e)
    {
        if (source is AlbumArt { IsLoaded: true } art)
            art.Refresh();
    }

    private async void Refresh()
    {
        var request = ++generation;
        Background = Fallback;
        Child.Visibility = Visibility.Visible;
        if (GetValue(CacheProperty) is not ArtworkCache cache)
            return;
        try
        {
            var image = await cache.LoadAsync(SourcePath);
            if (request == generation && image is not null)
            {
                Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
                Child.Visibility = Visibility.Hidden;
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static LinearGradientBrush MakeFallback()
    {
        var brush = new LinearGradientBrush(Color.FromRgb(79, 41, 56), Color.FromRgb(36, 26, 41), 38);
        brush.Freeze();
        return brush;
    }
}
