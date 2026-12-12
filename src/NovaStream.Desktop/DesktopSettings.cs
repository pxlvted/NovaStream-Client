using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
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
    public StudioPreferences Studio { get; init; } = new();
    public StudioPreset[] Presets { get; init; } = [];
    public EqualizerSettings Equalizer { get; init; } = new();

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
                ServerVolumes = settings.ServerVolumes ?? [],
                Studio = (settings.Studio ?? new()).Normalize(),
                Equalizer = (settings.Equalizer ?? new()).Normalize(),
                Presets = (settings.Presets ?? []).Where(preset => preset is { Name.Length: > 0 and <= 50, Studio: not null })
                    .Take(50).Select(preset => preset with
                    {
                        Studio = preset.Studio.Normalize(), Theme = Enum.IsDefined(preset.Theme) ? preset.Theme : ColorTheme.Dark,
                        Density = Enum.IsDefined(preset.Density) ? preset.Density : Density.Comfortable,
                        Zoom = Math.Clamp(preset.Zoom, 85, 125), SidebarWidth = Math.Clamp(preset.SidebarWidth, 180, 320)
                    }).ToArray()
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

}
