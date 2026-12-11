using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace NovaStream.Desktop;

internal static class StudioAssets
{
    internal const string WinterAnimeAsset = "winter-anime.png";
    internal const string WinterTownAsset = "winter-town.png";
    internal const string WinterBridgeAsset = "winter-bridge.png";
    internal const string WinterLakeAsset = "winter-lake.png";
    internal const string WinterMarketAsset = "winter-market.png";
    internal const string WinterLibraryAsset = "winter-library.png";
    internal const string WinterObservatoryAsset = "winter-observatory.png";
    internal const string WinterInnAsset = "winter-inn.png";
    internal const string WinterTeahouseAsset = "winter-teahouse.png";
    internal const string WinterLodgeAsset = "winter-lodge.png";
    internal static readonly string[] WinterWindowSet = [WinterTownAsset, WinterBridgeAsset, WinterLakeAsset];
    internal static readonly string[] WinterHeaderSet = [WinterMarketAsset, WinterLibraryAsset, WinterObservatoryAsset];
    internal static readonly string[] WinterPlayerSet = [WinterInnAsset, WinterTeahouseAsset, WinterLodgeAsset];
    internal static string[]? WinterSet(string? id) => id switch
    {
        WinterTownAsset or WinterBridgeAsset or WinterLakeAsset => WinterWindowSet,
        WinterMarketAsset or WinterLibraryAsset or WinterObservatoryAsset => WinterHeaderSet,
        WinterInnAsset or WinterTeahouseAsset or WinterLodgeAsset => WinterPlayerSet,
        _ => null
    };
    internal static bool IsBundledWinterAsset(string? id) => id == WinterAnimeAsset || WinterSet(id) is not null;
    internal const string ImageFilter = "Images|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico;*.webp";
    internal const string MediaFilter = "Images, GIFs, and videos|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp;*.mp4;*.m4v;*.mov;*.wmv;*.webm";
    private static readonly string[] Images = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".webp"];
    private static readonly string[] Videos = [".mp4", ".m4v", ".mov", ".wmv", ".webm"];
    private static string DirectoryPath => Path.Combine(DesktopSettings.DataFolder, "appearance-media");

    internal static bool IsVideo(string path) => Videos.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    internal static bool IsGif(string path) => Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase);

    internal static bool IsValidId(string? id) => IsBundledWinterAsset(id) || id is not null &&
        Regex.IsMatch(id, @"\A[0-9A-F]{64}\.[a-z0-9]{2,5}\z") && (Images.Contains(Path.GetExtension(id)) || IsVideo(id));

    internal static string? Resolve(string? id)
    {
        if (!IsValidId(id))
            return null;
        var path = IsBundledWinterAsset(id)
            ? Path.Combine(AppContext.BaseDirectory, "Assets", id!)
            : Path.Combine(DirectoryPath, id!);
        return File.Exists(path) ? path : null;
    }

    internal static async Task<string> ImportAsync(string path, bool iconsOnly)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (!Images.Contains(extension) && (iconsOnly || !IsVideo(path)))
            throw new InvalidOperationException("Choose a supported image or video file.");
        await using var source = File.OpenRead(path);
        var limit = iconsOnly ? 8 : 250;
        if (source.Length <= 0 || source.Length > limit * 1024L * 1024)
            throw new InvalidOperationException($"Choose a file between 1 byte and {limit} MB.");

        Directory.CreateDirectory(DirectoryPath);
        var id = Convert.ToHexString(await SHA256.HashDataAsync(source)) + extension;
        var destination = Path.Combine(DirectoryPath, id);
        if (File.Exists(destination))
            return id;

        var temporary = Path.Combine(DirectoryPath, $"{Guid.NewGuid():N}.tmp");
        try
        {
            source.Position = 0;
            await using (var output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write))
                await source.CopyToAsync(output);
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
        return id;
    }

    internal static BitmapSource ReadBitmap(string path, int size)
    {
        using var stream = File.OpenRead(path);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = size;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
