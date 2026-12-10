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
                SidebarWidth = Math.Clamp(settings.SidebarWidth, 180, 320)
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

    internal string? PageTheme => Theme switch
    {
        ColorTheme.Windows => WindowsUsesLightTheme ? "light" : "dark",
        ColorTheme.Light => "light",
        ColorTheme.Dark => "dark",
        _ => null
    };

    private static bool WindowsUsesLightTheme =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme", 0) is 1;

    internal void ApplyShellTheme()
    {
        var light = PageTheme == "light";
        var accent = Accent.Length > 0 ? Accent : light ? "#B91F32" : "#FF3D45";
        var accentColor = (Color)ColorConverter.ConvertFromString(accent);
        SetBrush("Background", light ? "#F6F5F3" : "#101010");
        SetBrush("Panel", light ? "#FFFFFF" : "#181818");
        SetBrush("Input", light ? "#F1EEEB" : "#222222");
        SetBrush("Border", light ? "#D0C8C4" : "#383838");
        SetBrush("Text", light ? "#211E1C" : "#F7F7F7");
        SetBrush("Muted", light ? "#605B57" : "#B6B0B0");
        SetBrush("Error", light ? "#A81929" : "#FF9D9D");
        SetBrush("Accent", accent);
        SetBrush("AccentText", ContrastText(accentColor));
        Application.Current.Resources["ConnectionGlow"] =
            Color.FromRgb(Mix(accentColor.R, light), Mix(accentColor.G, light), Mix(accentColor.B, light));
        Application.Current.Resources["ConnectionBackground"] = (Color)ColorConverter.ConvertFromString(light ? "#F6F5F3" : "#101010");
    }

    private static byte Mix(byte channel, bool light) => (byte)(channel * .15 + (light ? 0.85 * 246 : 0.85 * 16));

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
