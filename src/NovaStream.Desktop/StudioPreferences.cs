using System.Windows;
using System.Windows.Media;

namespace NovaStream.Desktop;

internal enum VisualizerMode { Off, Spectrum, Waveform, Mirror, Ring, Dots, Peaks }
internal enum VisualizerPlacement { Strip, Player, Header }
internal enum BackgroundMode { Theme, Gradient, AlbumArtwork, ImportedMedia }
internal enum BackgroundFit { Fill, Fit, Stretch }
internal enum GradientMotion { Still, Drift, Pulse }
internal enum PanelSide { Left, Right }
internal enum PlayerDock { Bottom, Top }
internal enum TrackLayout { List, ArtworkGrid }
internal enum IconSet { Outline, Symbols, Text }
internal enum ButtonLook { Filled, Outline, Quiet }
internal enum PageMotion { None, Fade, Slide, Zoom }
internal enum AppFont { Segoe, Aptos, Arial, Verdana, Consolas, Georgia }

internal sealed record BackgroundSkin
{
    public BackgroundMode Mode { get; init; }
    public string? Asset { get; init; }
    public string? Name { get; init; }
    public BackgroundFit Fit { get; init; }
    public GradientMotion Motion { get; init; }
    public int CycleSeconds { get; init; } = 9;
    public int Opacity { get; init; } = 88;
    public int Shade { get; init; } = 22;
}

internal sealed record IconOverride(string? Glyph, string? Asset);

internal sealed record StudioPreferences
{
    public Dictionary<string, string> Colors { get; init; } = [];
    public Dictionary<string, IconOverride> Icons { get; init; } = [];
    public BackgroundSkin WindowBackground { get; init; } = new();
    public BackgroundSkin HeaderBackground { get; init; } = new();
    public BackgroundSkin PlayerBackground { get; init; } = new();
    public VisualizerMode Visualizer { get; init; }
    public VisualizerPlacement VisualizerPlacement { get; init; }
    public int VisualizerBars { get; init; } = 32;
    public int VisualizerSensitivity { get; init; } = 115;
    public int VisualizerSmoothing { get; init; } = 50;
    public int VisualizerOpacity { get; init; } = 78;
    public int VisualizerGap { get; init; } = 30;
    public int VisualizerHeight { get; init; } = 62;
    public int FrameRate { get; init; } = 30;
    public bool UseGradient { get; init; } = true;
    public PanelSide LibrarySide { get; init; }
    public PanelSide QueueSide { get; init; } = PanelSide.Right;
    public PlayerDock PlayerDock { get; init; }
    public TrackLayout TrackLayout { get; init; }
    public bool QueueOpen { get; init; }
    public bool ExpandedSidebar { get; init; }
    public bool SidebarVisualizer { get; init; } = true;
    public bool SidebarLyrics { get; init; } = true;
    public bool SidebarQueue { get; init; } = true;
    public bool ShowHeader { get; init; } = true;
    public bool ShowAlbumColumn { get; init; } = true;
    public bool ShowDurationColumn { get; init; } = true;
    public bool ShowTrackArt { get; init; } = true;
    public int QueueWidth { get; init; } = 247;
    public int PanelOpacity { get; init; } = 100;
    public int Spacing { get; init; } = 8;
    public int CornerRadius { get; init; } = 12;
    public int CoverSize { get; init; } = 146;
    public int TextSize { get; init; } = 14;
    public AppFont Font { get; init; }
    public IconSet IconSet { get; init; }
    public ButtonLook ButtonLook { get; init; }
    public int ButtonHeight { get; init; } = 36;
    public int ButtonRadius { get; init; } = 7;
    public int ButtonBorder { get; init; } = 1;
    public int IconSize { get; init; } = 16;
    public PageMotion Transition { get; init; } = PageMotion.Fade;
    public int TransitionDuration { get; init; } = 160;

    internal StudioPreferences Normalize()
    {
        var colors = new Dictionary<string, string>();
        foreach (var (key, value) in Colors ?? [])
            if (value is not null && DesktopSettings.IsAccent(value) && StudioPalette.GetLabel(key) is not null)
                colors[key] = value;

        var icons = new Dictionary<string, IconOverride>();
        foreach (var (key, value) in Icons ?? [])
            if (value is not null && StudioIcons.Options.ContainsKey(key))
                icons[key] = new IconOverride(value.Glyph is { Length: <= 12 } ? value.Glyph : null,
                    StudioAssets.IsValidId(value.Asset) ? value.Asset : null);

        return this with
        {
            Colors = colors, Icons = icons,
            WindowBackground = NormalizeSkin(WindowBackground),
            HeaderBackground = NormalizeSkin(HeaderBackground),
            PlayerBackground = NormalizeSkin(PlayerBackground),
            Visualizer = Valid(Visualizer), VisualizerPlacement = Valid(VisualizerPlacement),
            VisualizerBars = Math.Clamp(VisualizerBars, 8, 64), VisualizerSensitivity = Math.Clamp(VisualizerSensitivity, 25, 300),
            VisualizerSmoothing = Math.Clamp(VisualizerSmoothing, 0, 95), VisualizerOpacity = Math.Clamp(VisualizerOpacity, 0, 100),
            VisualizerGap = Math.Clamp(VisualizerGap, 0, 75), VisualizerHeight = Math.Clamp(VisualizerHeight, 30, 130),
            FrameRate = Math.Clamp(FrameRate, 15, 60), LibrarySide = Valid(LibrarySide), QueueSide = Valid(QueueSide, PanelSide.Right),
            PlayerDock = Valid(PlayerDock), TrackLayout = Valid(TrackLayout), QueueWidth = Math.Clamp(QueueWidth, 160, 420),
            PanelOpacity = Math.Clamp(PanelOpacity, 15, 100), Spacing = Math.Clamp(Spacing, 0, 20), CornerRadius = Math.Clamp(CornerRadius, 0, 28),
            CoverSize = Math.Clamp(CoverSize, 105, 210), TextSize = Math.Clamp(TextSize, 12, 19), Font = Valid(Font),
            IconSet = Valid(IconSet), ButtonLook = Valid(ButtonLook), ButtonHeight = Math.Clamp(ButtonHeight, 26, 49),
            ButtonRadius = Math.Clamp(ButtonRadius, 0, 26), ButtonBorder = Math.Clamp(ButtonBorder, 0, 3),
            IconSize = Math.Clamp(IconSize, 12, 24), Transition = Valid(Transition), TransitionDuration = Math.Clamp(TransitionDuration, 60, 500)
        };
    }

    private static T Valid<T>(T value, T fallback = default) where T : struct, Enum => Enum.IsDefined(value) ? value : fallback;

    private static BackgroundSkin NormalizeSkin(BackgroundSkin? skin)
    {
        skin ??= new();
        return skin with
        {
            Mode = Valid(skin.Mode), Fit = Valid(skin.Fit), Motion = Valid(skin.Motion), CycleSeconds = Math.Clamp(skin.CycleSeconds, 3, 30),
            Asset = StudioAssets.IsValidId(skin.Asset) ? skin.Asset : null,
            Name = skin.Name is { Length: <= 150 } ? skin.Name : null,
            Opacity = Math.Clamp(skin.Opacity, 0, 100), Shade = Math.Clamp(skin.Shade, 0, 85)
        };
    }
}

internal sealed record StudioPreset(string Name, ColorTheme Theme, StudioPreferences Studio,
    Density Density = Density.Comfortable, int Zoom = 100, int SidebarWidth = 240, bool ReduceMotion = false);

internal static class StudioPresets
{
    internal static readonly StudioPreset[] BuiltIn =
    [
        new("NovaStream", ColorTheme.Dark, new()),
        new("Lunar Christmas", ColorTheme.Dark, new()
        {
            Colors = new()
            {
                ["Background"] = "#080D20", ["Panel"] = "#141A32", ["Sidebar"] = "#11182D",
                ["Content"] = "#131A31", ["Queue"] = "#11182D", ["Player"] = "#171D36",
                ["Input"] = "#202945", ["Hover"] = "#2A3553", ["Selection"] = "#293857",
                ["Border"] = "#394561", ["HeroStart"] = "#172544", ["HeroEnd"] = "#4A2547",
                ["BackdropStart"] = "#152950", ["BackdropEnd"] = "#190F2F",
                ["Text"] = "#F6F8FF", ["Heading"] = "#FFFFFF", ["Muted"] = "#B8C4E0",
                ["Accent"] = "#96DFFF", ["AccentText"] = "#081526", ["Focus"] = "#96DFFF",
                ["SliderFill"] = "#96DFFF", ["VisualizerStart"] = "#9AE7FF", ["VisualizerEnd"] = "#FF738D",
                ["ArtStart"] = "#304E7E", ["ArtEnd"] = "#692B52"
            },
            WindowBackground = new() { Mode = BackgroundMode.ImportedMedia, Asset = StudioAssets.WinterTownAsset,
                Name = "Winter fantasy town", Opacity = 66, Shade = 34, CycleSeconds = 14 },
            HeaderBackground = new() { Mode = BackgroundMode.ImportedMedia, Asset = StudioAssets.WinterMarketAsset,
                Name = "Winter fantasy market", Opacity = 88, Shade = 42, CycleSeconds = 14 },
            PlayerBackground = new() { Mode = BackgroundMode.ImportedMedia, Asset = StudioAssets.WinterInnAsset,
                Name = "Winter fantasy inn", Opacity = 76, Shade = 44, CycleSeconds = 14 },
            Visualizer = VisualizerMode.Dots, VisualizerPlacement = VisualizerPlacement.Header,
            VisualizerBars = 36, VisualizerOpacity = 72, VisualizerSmoothing = 68,
            TrackLayout = TrackLayout.ArtworkGrid, CoverSize = 156, PanelOpacity = 84,
            CornerRadius = 16, ButtonRadius = 10, Transition = PageMotion.Fade,
            TransitionDuration = 220, FrameRate = 30
        }),
        new("Midnight Violet", ColorTheme.Dark, Make("#101022", "#A88BFC", "#46D0FF", VisualizerMode.Spectrum)),
        new("Aurora", ColorTheme.Dark, Make("#0A2026", "#54E7AF", "#74ADF5", VisualizerMode.Mirror)),
        new("Ember", ColorTheme.Dark, Make("#221311", "#FF8863", "#FFD075", VisualizerMode.Peaks)),
        new("Deep Ocean", ColorTheme.Dark, Make("#0D182B", "#65A7FF", "#53E1DF", VisualizerMode.Waveform)),
        new("Rose Quartz", ColorTheme.Light, Make("#F5E9F2", "#B54380", "#C273DD", VisualizerMode.Dots)),
        new("Daylight", ColorTheme.Light, Make("#EDF2F6", "#275AB5", "#66B8F3", VisualizerMode.Off)),
        new("Graphite", ColorTheme.Dark, Make("#17181B", "#DDE2E8", "#8A98AA", VisualizerMode.Off)
            with { ButtonLook = ButtonLook.Outline, CornerRadius = 4 }, Density.Compact),
        new("CRT Green", ColorTheme.Dark, Make("#0B1911", "#74FB91", "#44AA78", VisualizerMode.Waveform)
            with { Font = AppFont.Consolas, CornerRadius = 2, IconSet = IconSet.Symbols }, Density.Compact),
        new("Neon Nights", ColorTheme.Dark, Make("#170D25", "#F865CE", "#5CEBFF", VisualizerMode.Ring)
            with { VisualizerPlacement = VisualizerPlacement.Header, TrackLayout = TrackLayout.ArtworkGrid }),
        new("Sleeve Notes", ColorTheme.Light, Make("#F5EEE1", "#9A5334", "#D89C55", VisualizerMode.Off)
            with { TrackLayout = TrackLayout.ArtworkGrid, ButtonLook = ButtonLook.Quiet, Font = AppFont.Georgia }),
        new("Studio Monitor", ColorTheme.Dark, Make("#172026", "#F0CA66", "#70C7C6", VisualizerMode.Spectrum)
            with { PlayerDock = PlayerDock.Top, QueueOpen = true, VisualizerBars = 48 }, Density.Compact),
        new("Focus", ColorTheme.Dark, new() { ShowHeader = false, ShowAlbumColumn = false, ButtonLook = ButtonLook.Quiet },
            Density.Compact, SidebarWidth: 185, ReduceMotion: true),
        new("High Contrast", ColorTheme.Dark, new()
        {
            Colors = new()
            {
                ["Background"] = "#000000", ["Panel"] = "#000000", ["Sidebar"] = "#000000", ["Content"] = "#000000",
                ["Queue"] = "#000000", ["Player"] = "#000000", ["Text"] = "#FFFFFF", ["Heading"] = "#FFFFFF",
                ["Muted"] = "#F0F0F0", ["Border"] = "#CCCCCC", ["Accent"] = "#FFFF00", ["Focus"] = "#FFFF00",
                ["HeroStart"] = "#000000", ["HeroEnd"] = "#000000", ["Selection"] = "#383838"
            },
            ButtonLook = ButtonLook.Outline, IconSet = IconSet.Text
        }, ReduceMotion: true)
    ];

    private static StudioPreferences Make(string background, string accent, string secondary, VisualizerMode visualizer) => new()
    {
        Colors = new()
        {
            ["Background"] = background, ["Accent"] = accent, ["Focus"] = accent,
            ["VisualizerStart"] = accent, ["VisualizerEnd"] = secondary, ["SliderFill"] = accent
        },
        Visualizer = visualizer
    };
}

internal static class StudioPalette
{
    internal static readonly (string Key, string Label, string Group)[] Options =
    [
        ("Background", "Window", "Surfaces"), ("Panel", "Dialogs and menus", "Surfaces"),
        ("Sidebar", "Library panel", "Surfaces"), ("Content", "Main panel", "Surfaces"),
        ("Queue", "Queue panel", "Surfaces"), ("Player", "Player panel", "Surfaces"),
        ("Input", "Fields and tabs", "Surfaces"), ("Hover", "Hover", "Surfaces"), ("Selection", "Selection", "Surfaces"),
        ("Border", "Panel borders", "Surfaces"), ("HeroStart", "Header gradient start", "Surfaces"),
        ("HeroEnd", "Header gradient end", "Surfaces"), ("BackdropStart", "Background gradient start", "Surfaces"),
        ("BackdropEnd", "Background gradient end", "Surfaces"), ("Shade", "Media overlay", "Surfaces"),
        ("Text", "Body text", "Text & icons"), ("Heading", "Headings", "Text & icons"),
        ("Muted", "Secondary text", "Text & icons"), ("Error", "Errors", "Text & icons"),
        ("Icon", "Icons", "Text & icons"), ("ArtIcon", "Artwork placeholder icon", "Text & icons"),
        ("ArtStart", "Artwork placeholder start", "Text & icons"), ("ArtEnd", "Artwork placeholder end", "Text & icons"),
        ("Accent", "Primary buttons", "Controls"), ("AccentText", "Primary button text", "Controls"),
        ("Button", "Button fill", "Controls"), ("ButtonText", "Button text", "Controls"),
        ("ButtonBorder", "Button outline", "Controls"), ("Pressed", "Pressed controls", "Controls"),
        ("Focus", "Keyboard focus", "Controls"), ("SliderFill", "Slider progress", "Controls"),
        ("SliderTrack", "Slider track", "Controls"), ("SliderThumb", "Slider thumb", "Controls"),
        ("VisualizerStart", "Visualizer start", "Audio"), ("VisualizerEnd", "Visualizer end", "Audio")
    ];

    internal static string? GetLabel(string key) => Options.FirstOrDefault(option => option.Key == key).Label;

    internal static Dictionary<string, Color> Resolve(DesktopSettings settings)
    {
        Color Pick(string dark, string light) => Parse(settings.IsLight ? light : dark);
        var custom = settings.Studio.Colors;
        Color Read(string role, Color fallback) => custom.TryGetValue(role, out var hex) ? Parse(hex) : fallback;
        var bg = Read("Background", Pick("#101015", "#F0EDF2"));
        var panel = Read("Panel", Mix(bg, Pick("#2B2937", "#FFFFFF"), .42));
        var text = Read("Text", Pick("#F7F3FA", "#251E2A"));
        var muted = Read("Muted", Pick("#AAA2B3", "#62596A"));
        var accent = Read("Accent", settings.Accent.Length > 0 ? Parse(settings.Accent) : Pick("#FF536D", "#BC1838"));
        var border = Read("Border", Mix(panel, text, .13));
        var input = Read("Input", Mix(panel, text, .06));
        var hover = Read("Hover", Mix(panel, text, .10));
        return new()
        {
            ["Background"] = bg, ["Panel"] = panel, ["Sidebar"] = Read("Sidebar", panel),
            ["Content"] = Read("Content", panel), ["Queue"] = Read("Queue", panel), ["Player"] = Read("Player", panel),
            ["Input"] = input, ["Hover"] = hover, ["Selection"] = Read("Selection", input), ["Border"] = border,
            ["HeroStart"] = Read("HeroStart", Mix(bg, accent, .25)), ["HeroEnd"] = Read("HeroEnd", Mix(panel, accent, .04)),
            ["BackdropStart"] = Read("BackdropStart", Mix(bg, accent, .32)), ["BackdropEnd"] = Read("BackdropEnd", bg),
            ["Shade"] = Read("Shade", Pick("#000000", "#F7F2FA")), ["Text"] = text, ["Heading"] = Read("Heading", text),
            ["Muted"] = muted, ["Error"] = Read("Error", Pick("#FF9D9D", "#A81929")), ["Icon"] = Read("Icon", text),
            ["ArtIcon"] = Read("ArtIcon", Colors.White), ["ArtStart"] = Read("ArtStart", Mix(panel, accent, .38)),
            ["ArtEnd"] = Read("ArtEnd", Mix(bg, accent, .09)), ["Accent"] = accent, ["AccentText"] = Read("AccentText", Contrast(accent)),
            ["Button"] = Read("Button", input), ["ButtonText"] = Read("ButtonText", text),
            ["ButtonBorder"] = Read("ButtonBorder", border), ["Pressed"] = Read("Pressed", Mix(panel, accent, .20)),
            ["Focus"] = Read("Focus", accent), ["SliderFill"] = Read("SliderFill", accent),
            ["SliderTrack"] = Read("SliderTrack", border), ["SliderThumb"] = Read("SliderThumb", text),
            ["VisualizerStart"] = Read("VisualizerStart", accent), ["VisualizerEnd"] = Read("VisualizerEnd", Pick("#A38AFF", "#6946B0"))
        };
    }

    internal static Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);

    private static Color Mix(Color first, Color second, double fraction) => Color.FromRgb(
        (byte)(first.R + (second.R - first.R) * fraction),
        (byte)(first.G + (second.G - first.G) * fraction),
        (byte)(first.B + (second.B - first.B) * fraction));

    private static Color Contrast(Color color)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255d;
            return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
        }
        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B) > .179 ? Colors.Black : Colors.White;
    }

    internal static SolidColorBrush Brush(Color color, double opacity = 1)
    {
        var brush = new SolidColorBrush(color) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }

    internal static LinearGradientBrush Gradient(Color start, Color end, double angle = 20)
    {
        var brush = new LinearGradientBrush(start, end, angle);
        brush.Freeze();
        return brush;
    }

    internal static void Apply(DesktopSettings settings)
    {
        var colors = Resolve(settings);
        var resources = Application.Current.Resources;
        foreach (var (key, value) in colors)
            resources[key + "Brush"] = Brush(value, key is "Sidebar" or "Content" or "Queue" or "Player" ? settings.Studio.PanelOpacity / 100d : 1);
        resources["HeroBrush"] = Gradient(colors["HeroStart"], colors["HeroEnd"]);
        resources["BackdropBrush"] = Gradient(colors["BackdropStart"], colors["BackdropEnd"]);
        resources["PlaceholderBrush"] = Gradient(colors["ArtStart"], colors["ArtEnd"], 43);
        resources["DefaultButtonBrush"] = settings.Studio.ButtonLook == ButtonLook.Filled ? Brush(colors["Button"]) : Brushes.Transparent;
        resources["DefaultButtonBorderBrush"] = settings.Studio.ButtonLook == ButtonLook.Quiet ? Brushes.Transparent : Brush(colors["ButtonBorder"]);
        resources["ButtonCorner"] = new CornerRadius(settings.Studio.ButtonRadius);
        resources["SurfaceCorner"] = new CornerRadius(settings.Studio.CornerRadius);
        resources["ButtonOutline"] = new Thickness(settings.Studio.ButtonBorder);
        resources["ButtonHeight"] = (double)settings.Studio.ButtonHeight;
        resources["AppFontSize"] = (double)settings.Studio.TextSize;
        resources["AppFontFamily"] = new FontFamily(settings.Studio.Font switch
        {
            AppFont.Aptos => "Aptos, Segoe UI", AppFont.Arial => "Arial", AppFont.Verdana => "Verdana",
            AppFont.Consolas => "Consolas", AppFont.Georgia => "Georgia", _ => "Segoe UI Variable Text, Segoe UI"
        });
        resources["TrackArtVisibility"] = settings.Studio.ShowTrackArt ? Visibility.Visible : Visibility.Collapsed;
        resources["AlbumColumnWidth"] = settings.Studio.ShowAlbumColumn ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        resources["DurationColumnWidth"] = new GridLength(settings.Studio.ShowDurationColumn ? 55 : 0);
    }
}
