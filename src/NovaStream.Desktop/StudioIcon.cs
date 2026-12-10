using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NovaStream.Desktop;

internal sealed record IconDesign(string Value, bool Segoe, ImageSource? Image = null, bool HideWhenLabelled = false);

internal static class StudioIcons
{
    private static readonly Dictionary<string, ImageSource> Imported = new();
    internal static readonly Dictionary<string, (string Label, string Outline, string Symbol, string Text)> Options = new()
    {
        ["Home"] = ("Home", "\uE80F", "⌂", "Home"),
        ["Search"] = ("Search", "\uE721", "⌕", "Find"),
        ["Library"] = ("Saved tracks", "\uE8F1", "▤", "Saved"),
        ["Settings"] = ("Appearance", "\uE713", "⚙", "Style"),
        ["Back"] = ("Back", "\uE76B", "‹", "Back"),
        ["Forward"] = ("Forward", "\uE76C", "›", "Next"),
        ["Add"] = ("Create playlist", "\uE710", "+", "Add"),
        ["More"] = ("Track actions", "\uE712", "···", "More"),
        ["Close"] = ("Close queue", "\uE711", "×", "Close"),
        ["Play"] = ("Play", "\uE768", "▶", "Play"),
        ["Pause"] = ("Pause", "\uE769", "Ⅱ", "Pause"),
        ["Previous"] = ("Previous track", "\uE892", "⏮", "Prev"),
        ["Next"] = ("Next track", "\uE893", "⏭", "Next"),
        ["Repeat"] = ("Repeat", "\uE8EE", "↻", "Repeat"),
        ["Queue"] = ("Queue", "\uE8FD", "☰", "Queue"),
        ["Volume"] = ("Volume", "\uE767", "♪", "Vol"),
        ["Favorite"] = ("Favorite", "\uEB51", "♡", "Like"),
        ["Favorited"] = ("Favorited", "\uEB52", "♥", "Liked")
    };

    internal static void Apply(StudioPreferences preferences)
    {
        var resources = Application.Current.Resources;
        foreach (var (key, option) in Options)
        {
            var design = preferences.IconSet switch
            {
                IconSet.Symbols => new IconDesign(option.Symbol, false),
                IconSet.Text => new IconDesign(option.Text, false, HideWhenLabelled: true),
                _ => new IconDesign(option.Outline, true)
            };
            if (preferences.Icons.TryGetValue(key, out var custom))
            {
                if (!string.IsNullOrWhiteSpace(custom.Glyph))
                    design = new IconDesign(custom.Glyph, false);
                if (StudioAssets.Resolve(custom.Asset) is { } path && !StudioAssets.IsVideo(path))
                {
                    try
                    {
                        if (!Imported.TryGetValue(path, out var image))
                        {
                            if (Imported.Count > 128)
                                Imported.Clear();
                            Imported[path] = image = StudioAssets.ReadBitmap(path, 80);
                        }
                        design = design with { Image = image, HideWhenLabelled = false };
                    }
                    catch (Exception error) when (error is IOException or NotSupportedException or InvalidOperationException or ArgumentException) { }
                }
            }
            resources["StudioIcon." + key] = design;
        }
        resources["StudioIconSize"] = (double)preferences.IconSize;
    }
}

public sealed class StudioIcon : Grid
{
    public static readonly DependencyProperty KeyProperty = DependencyProperty.Register(nameof(Key), typeof(string), typeof(StudioIcon),
        new PropertyMetadata("", (target, e) => ((StudioIcon)target).SetResourceReference(DesignProperty, "StudioIcon." + e.NewValue)));
    public static readonly DependencyProperty HasAdjacentLabelProperty = DependencyProperty.Register(nameof(HasAdjacentLabel), typeof(bool), typeof(StudioIcon),
        new PropertyMetadata(false, (target, _) => ((StudioIcon)target).SetDesign((IconDesign?)target.GetValue(DesignProperty))));
    public static readonly DependencyProperty UseAccentForegroundProperty = DependencyProperty.Register(nameof(UseAccentForeground), typeof(bool), typeof(StudioIcon),
        new PropertyMetadata(false, (target, _) => ((StudioIcon)target).SetGlyphColor()));
    private static readonly DependencyProperty DesignProperty = DependencyProperty.Register("Design", typeof(IconDesign), typeof(StudioIcon),
        new PropertyMetadata(null, (target, e) => ((StudioIcon)target).SetDesign(e.NewValue as IconDesign)));
    private readonly TextBlock glyph = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Image image = new() { Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };

    public string Key { get => (string)GetValue(KeyProperty); set => SetValue(KeyProperty, value); }
    public bool HasAdjacentLabel { get => (bool)GetValue(HasAdjacentLabelProperty); set => SetValue(HasAdjacentLabelProperty, value); }
    public bool UseAccentForeground { get => (bool)GetValue(UseAccentForegroundProperty); set => SetValue(UseAccentForegroundProperty, value); }

    public StudioIcon()
    {
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Center;
        SetGlyphColor();
        glyph.SetResourceReference(TextBlock.FontSizeProperty, "StudioIconSize");
        image.SetResourceReference(WidthProperty, "StudioIconSize");
        image.SetResourceReference(HeightProperty, "StudioIconSize");
        Children.Add(glyph);
        Children.Add(image);
        SetDesign(null);
    }

    private void SetDesign(IconDesign? design)
    {
        Visibility = HasAdjacentLabel && design?.HideWhenLabelled == true ? Visibility.Collapsed : Visibility.Visible;
        glyph.Text = design?.Value ?? "";
        glyph.FontFamily = new FontFamily(design?.Segoe == true ? "Segoe MDL2 Assets" : "Segoe UI, Segoe UI Symbol");
        if (design is { Segoe: false, Value.Length: > 2 })
            glyph.FontSize = 11;
        else
            glyph.SetResourceReference(TextBlock.FontSizeProperty, "StudioIconSize");
        image.Source = design?.Image;
        image.Visibility = image.Source is null ? Visibility.Collapsed : Visibility.Visible;
        glyph.Visibility = image.Source is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetGlyphColor() => glyph.SetResourceReference(TextBlock.ForegroundProperty, UseAccentForeground ? "AccentTextBrush" : "IconBrush");
}
