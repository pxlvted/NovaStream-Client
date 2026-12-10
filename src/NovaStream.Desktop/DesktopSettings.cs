using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace NovaStream.Desktop;

internal enum ColorTheme { Website, Windows, Dark, Light }
internal enum Density { Comfortable, Compact }

internal sealed record DesktopSettings
{
    internal static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NovaStream Desktop");

    private static string SettingsPath => Path.Combine(DataFolder, "settings.json");

    public string? ServerUrl { get; init; }
    public ColorTheme Theme { get; init; }
    public Density Density { get; init; }
    public string Accent { get; init; } = "";
    public int Zoom { get; init; } = 100;
    public int SidebarWidth { get; init; } = 240;
    public bool ReduceMotion { get; init; }
    public Dictionary<string, double> ServerVolumes { get; init; } = [];

    internal static bool IsAccent(string value) => Regex.IsMatch(value, @"\A#[0-9a-fA-F]{6}\z");

    internal static DesktopSettings Load()
    {
        try
        {
            var settings = JsonSerializer.Deserialize<DesktopSettings>(File.ReadAllText(SettingsPath));
            if (settings is null)
                return new DesktopSettings();

            return settings with
            {
                Theme = Enum.IsDefined(settings.Theme) ? settings.Theme : ColorTheme.Website,
                Density = Enum.IsDefined(settings.Density) ? settings.Density : Density.Comfortable,
                Accent = settings.Accent is { } accent && IsAccent(accent) ? accent : "",
                Zoom = Math.Clamp(settings.Zoom, 85, 125),
                SidebarWidth = Math.Clamp(settings.SidebarWidth, 180, 320),
                ServerVolumes = settings.ServerVolumes ?? []
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new DesktopSettings();
        }
    }

    internal void Save()
    {
        Directory.CreateDirectory(DataFolder);
        var temporaryPath = Path.Combine(DataFolder, $"settings-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporaryPath, SettingsPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    internal bool IsLight => Theme switch
    {
        ColorTheme.Windows => WindowsUsesLightTheme,
        ColorTheme.Light => true,
        _ => false
    };

    private static bool WindowsUsesLightTheme =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme", 0) is 1;

    internal void ApplyShellTheme()
    {
        var light = IsLight;
        var accent = Accent.Length > 0 ? Accent : light ? "#BC1838" : "#FF536D";
        var accentColor = (Color)ColorConverter.ConvertFromString(accent);
        SetBrush("Background", light ? "#F0EDF2" : "#101015");
        SetBrush("Panel", light ? "#FCFAFD" : "#1A191F");
        SetBrush("Input", light ? "#F0EBF1" : "#24232C");
        SetBrush("Hover", light ? "#E9E2EB" : "#2B2934");
        SetBrush("Border", light ? "#DDD4E0" : "#34313E");
        SetBrush("Text", light ? "#251E2A" : "#F7F3FA");
        SetBrush("Muted", light ? "#62596A" : "#AAA2B3");
        SetBrush("Error", light ? "#A81929" : "#FF9D9D");
        SetBrush("Accent", accent);
        SetBrush("AccentText", ContrastText(accentColor));
        var gradient = new LinearGradientBrush(
            Color.FromRgb(Mix(accentColor.R, light), Mix(accentColor.G, light), Mix(accentColor.B, light)),
            (Color)ColorConverter.ConvertFromString(light ? "#F9F3FB" : "#1C1926"), 20);
        gradient.Freeze();
        Application.Current.Resources["HeroBrush"] = gradient;
    }

    private static byte Mix(byte channel, bool light) => (byte)(channel * .25 + (light ? .75 * 246 : .75 * 24));

    private static void SetBrush(string name, string hex) =>
        Application.Current.Resources[name + "Brush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

    private static string ContrastText(Color color)
    {
        static double Linear(byte byteValue)
        {
            var value = byteValue / 255d;
            return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
        }

        var luminance = .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        return luminance > .179 ? "#000000" : "#FFFFFF";
    }
}
