using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace NovaStream.Desktop;

public partial class AppearanceWindow : Window
{
    private static readonly string[] PageNames = ["Presets", "Colors", "Backgrounds", "Visualizer", "Layout", "Icons & buttons", "Motion"];
    private readonly Action<DesktopSettings> preview;
    private readonly string? albumArtwork;
    private readonly DispatcherTimer changes = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(45) };
    private readonly DispatcherTimer samples = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(42) };
    private double phase;
    private bool importing;
    private bool closed;

    internal DesktopSettings Settings { get; private set; }

    internal AppearanceWindow(DesktopSettings settings, Action<DesktopSettings> preview, string? albumArtwork = null)
    {
        Settings = settings;
        this.preview = preview;
        this.albumArtwork = albumArtwork;
        InitializeComponent();
        Sections.ItemsSource = PageNames;
        Sections.SelectedIndex = 0;
        changes.Tick += (_, _) => { changes.Stop(); PreviewNow(); };
        samples.Tick += (_, _) => DrawSample();
        foreach (var renderer in new[] { SampleWindowBackground, SampleHeaderBackground, SamplePlayerBackground })
            renderer.MediaFailed += message => ShowStatus(message, error: true);
        Loaded += (_, _) => PreviewNow();
        Closed += (_, _) =>
        {
            closed = true;
            changes.Stop();
            samples.Stop();
        };
    }

    private void SectionChanged(object sender, SelectionChangedEventArgs e) => BuildPage();

    private void BuildPage()
    {
        if (Editor is null)
            return;
        Editor.Children.Clear();
        EditorScroll.ScrollToTop();
        switch (Sections.SelectedIndex)
        {
            case 0: PresetsPage(); break;
            case 1: ColorsPage(); break;
            case 2: BackgroundsPage(); break;
            case 3: VisualizerPage(); break;
            case 4: LayoutPage(); break;
            case 5: IconsPage(); break;
            case 6: MotionPage(); break;
        }
    }

    private void PresetsPage()
    {
        Section("Built-in presets");
        var cards = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
        Editor.Children.Add(cards);
        foreach (var preset in StudioPresets.BuiltIn)
        {
            var look = UsePreset(preset);
            var palette = StudioPalette.Resolve(look);
            var card = new StackPanel { Width = 115 };
            Brush swatch = StudioPalette.Gradient(palette["Background"], palette["Accent"]);
            if (StudioAssets.IsBundledWinterAsset(preset.Studio.WindowBackground.Asset) &&
                StudioAssets.Resolve(preset.Studio.WindowBackground.Asset) is { } artwork)
                swatch = new ImageBrush(StudioAssets.ReadBitmap(artwork, 300)) { Stretch = Stretch.UniformToFill };
            card.Children.Add(new Border
            {
                Height = 23, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 0, 5),
                Background = swatch
            });
            card.Children.Add(new TextBlock { Text = preset.Name, TextTrimming = TextTrimming.CharacterEllipsis });
            var button = MakeButton(card, () => LoadPreset(preset));
            button.Padding = new Thickness(8, 6, 8, 6);
            button.Margin = new Thickness(0, 0, 7, 7);
            button.ToolTip = $"Preview {preset.Name}";
            cards.Children.Add(button);
        }

        Section("Your presets");
        Editor.Children.Add(MakeButton("Save current look…", SavePreset));
        foreach (var preset in Settings.Presets.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var row = NewRow();
            var remove = MakeButton("Remove", () => RemovePreset(preset));
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(MakeButton(preset.Name, () => LoadPreset(preset)));
            Editor.Children.Add(row);
        }
    }

    private DesktopSettings UsePreset(StudioPreset preset) => Settings with
    {
        Theme = preset.Theme, Studio = preset.Studio, Density = preset.Density, Zoom = preset.Zoom,
        SidebarWidth = preset.SidebarWidth, ReduceMotion = preset.ReduceMotion, Accent = ""
    };

    private void LoadPreset(StudioPreset preset)
    {
        Settings = UsePreset(preset);
        PreviewNow();
        ShowStatus($"Previewing {preset.Name}. Apply to keep it.");
    }

    private void SavePreset()
    {
        var name = EditorDialog.Ask(this, "Save appearance preset", "Save", ("Preset name", "", 50))?[0];
        if (name is null)
            return;
        var existing = Settings.Presets.FirstOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing is null && Settings.Presets.Length >= 50)
        {
            ShowStatus("Remove a preset before saving another.", error: true);
            return;
        }
        if (existing is not null && MessageBox.Show(this, $"Replace your “{existing.Name}” preset?", "Replace preset",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        var custom = Settings.Studio;
        if (Settings.Accent.Length > 0 && !custom.Colors.ContainsKey("Accent"))
            custom = custom with { Colors = new(custom.Colors) { ["Accent"] = Settings.Accent } };
        var preset = new StudioPreset(name, Settings.Theme, custom, Settings.Density, Settings.Zoom, Settings.SidebarWidth, Settings.ReduceMotion);
        Settings = Settings with { Presets = [.. Settings.Presets.Where(item => item != existing), preset] };
        BuildPage();
        ShowStatus($"Saved “{name}”. Apply to keep it.");
    }

    private void RemovePreset(StudioPreset preset)
    {
        Settings = Settings with { Presets = Settings.Presets.Where(item => item != preset).ToArray() };
        BuildPage();
        ShowStatus("Preset removed. Apply to keep the change.");
    }

    private void ColorsPage()
    {
        Section("Base theme");
        Choice("Base", Settings.Theme, value => { Settings = Settings with { Theme = value }; SchedulePreview(); BuildPage(); },
            (ColorTheme.Website, "NovaStream"), (ColorTheme.Windows, "Follow Windows"), (ColorTheme.Dark, "Dark"), (ColorTheme.Light, "Light"));
        foreach (var group in StudioPalette.Options.GroupBy(role => role.Group))
        {
            Section(group.Key);
            foreach (var (key, label, _) in group)
                AddColor(key, label);
        }
    }

    private void AddColor(string key, string label)
    {
        var row = NewRow();
        var swatch = MakeButton("", () => { });
        swatch.Width = 33;
        swatch.MinHeight = 30;
        swatch.Margin = new Thickness(5, 0, 5, 0);
        swatch.ToolTip = $"Pick {label.ToLowerInvariant()} color";
        System.Windows.Automation.AutomationProperties.SetName(swatch, swatch.ToolTip.ToString()!);
        var hex = new TextBox { Width = 90, MaxLength = 7, MinHeight = 30, Margin = new Thickness(4, 0, 2, 0) };
        System.Windows.Automation.AutomationProperties.SetName(hex, $"{label} hex color");
        var reset = MakeButton("Reset", () =>
        {
            SetColor(key, null);
            ShowCurrent();
        });
        DockPanel.SetDock(reset, Dock.Right);
        DockPanel.SetDock(hex, Dock.Right);
        DockPanel.SetDock(swatch, Dock.Right);
        row.Children.Add(reset);
        row.Children.Add(hex);
        row.Children.Add(swatch);
        row.Children.Add(RowLabel(label));
        Editor.Children.Add(row);

        void ShowCurrent()
        {
            var color = StudioPalette.Resolve(Settings)[key];
            hex.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            swatch.Background = StudioPalette.Brush(color);
        }
        void Commit()
        {
            var requested = hex.Text.Trim();
            if (DesktopSettings.IsAccent(requested))
                SetColor(key, requested.ToUpperInvariant());
            else
                ShowStatus("Use a six-digit hex color such as #FF536D.", error: true);
            ShowCurrent();
        }
        swatch.Click += (_, _) =>
        {
            var existing = StudioPalette.Resolve(Settings)[key];
            using var picker = new Forms.ColorDialog
            {
                FullOpen = true, Color = System.Drawing.Color.FromArgb(existing.R, existing.G, existing.B)
            };
            if (picker.ShowDialog(new DialogOwner(new System.Windows.Interop.WindowInteropHelper(this).Handle)) == Forms.DialogResult.OK)
            {
                SetColor(key, $"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}");
                ShowCurrent();
            }
        };
        hex.LostKeyboardFocus += (_, _) =>
        {
            var current = StudioPalette.Resolve(Settings)[key];
            if (hex.Text.Trim() != $"#{current.R:X2}{current.G:X2}{current.B:X2}")
                Commit();
        };
        hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
        ShowCurrent();
    }

    private void SetColor(string key, string? value)
    {
        var colors = new Dictionary<string, string>(Settings.Studio.Colors);
        if (value is not null)
            colors[key] = value;
        else
            colors.Remove(key);
        if (key == "Accent")
            Settings = Settings with { Accent = "" };
        Edit(look => look with { Colors = colors });
    }

    private sealed class DialogOwner(IntPtr handle) : Forms.IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }

    private void BackgroundsPage()
    {
        BackgroundEditor("Window", look => look.WindowBackground, (look, value) => look with { WindowBackground = value });
        Dial("Panel opacity", Settings.Studio.PanelOpacity, 15, 100, 5, "%", value => Edit(look => look with { PanelOpacity = value }));
        Note("Lower panel opacity to see more of the window background.");
        BackgroundEditor("Page header", look => look.HeaderBackground, (look, value) => look with { HeaderBackground = value });
        BackgroundEditor("Player", look => look.PlayerBackground, (look, value) => look with { PlayerBackground = value });
        Note("Lunar Christmas cycles three images per area. GIFs and videos also loop; videos are muted and use Windows codecs.");
    }

    private void BackgroundEditor(string title, Func<StudioPreferences, BackgroundSkin> get, Func<StudioPreferences, BackgroundSkin, StudioPreferences> set)
    {
        Section(title);
        var skin = get(Settings.Studio);
        void Change(Func<BackgroundSkin, BackgroundSkin> edit) => Edit(look => set(look, edit(get(look))));
        Choice("Source", skin.Mode, value => Change(current => current with { Mode = value }),
            (BackgroundMode.Theme, "Theme"), (BackgroundMode.Gradient, "Gradient"), (BackgroundMode.AlbumArtwork, "Album artwork"),
            (BackgroundMode.ImportedMedia, "Imported media"));
        Choice("Fit", skin.Fit, value => Change(current => current with { Fit = value }),
            (BackgroundFit.Fill, "Crop to fill"), (BackgroundFit.Fit, "Fit inside"), (BackgroundFit.Stretch, "Stretch"));
        Choice("Gradient motion", skin.Motion, value => Change(current => current with { Motion = value }),
            (GradientMotion.Still, "Still"), (GradientMotion.Drift, "Drift"), (GradientMotion.Pulse, "Pulse"));
        Dial("Motion cycle", skin.CycleSeconds, 3, 30, 1, " s", value => Change(current => current with { CycleSeconds = value }));
        Dial("Media opacity", skin.Opacity, 0, 100, 5, "%", value => Change(current => current with { Opacity = value }));
        Dial("Media shade", skin.Shade, 0, 85, 5, "%", value => Change(current => current with { Shade = value }));
        var row = NewRow();
        var browse = MakeButton("Import file…", () => { });
        browse.Click += async (_, _) => await ImportAsync(iconsOnly: false, (id, name) =>
            Change(current => current with { Asset = id, Name = name, Mode = BackgroundMode.ImportedMedia }));
        var clear = MakeButton("Clear", () =>
        {
            Change(current => new BackgroundSkin());
            BuildPage();
        });
        DockPanel.SetDock(clear, Dock.Right);
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(clear);
        row.Children.Add(browse);
        row.Children.Add(RowLabel(skin.Name ?? (skin.Asset is null ? "No imported file" : "Imported media")));
        Editor.Children.Add(row);
    }

    private void VisualizerPage()
    {
        Section("Audio display");
        Choice("Style", Settings.Studio.Visualizer, value => Edit(look => look with { Visualizer = value }),
            (VisualizerMode.Off, "Off"), (VisualizerMode.Spectrum, "Spectrum bars"), (VisualizerMode.Waveform, "Waveform line"),
            (VisualizerMode.Mirror, "Mirrored bars"), (VisualizerMode.Ring, "Circular spectrum"), (VisualizerMode.Dots, "Spectral dots"),
            (VisualizerMode.Peaks, "Peak markers"));
        Choice("Placement", Settings.Studio.VisualizerPlacement, value => Edit(look => look with { VisualizerPlacement = value }),
            (VisualizerPlacement.Strip, "Above controls"), (VisualizerPlacement.Player, "Behind controls"),
            (VisualizerPlacement.Header, "In the page header"));
        Dial("Bars or points", Settings.Studio.VisualizerBars, 8, 64, 4, "", value => Edit(look => look with { VisualizerBars = value }));
        Dial("Sensitivity", Settings.Studio.VisualizerSensitivity, 25, 300, 5, "%", value => Edit(look => look with { VisualizerSensitivity = value }));
        Dial("Smoothing", Settings.Studio.VisualizerSmoothing, 0, 95, 5, "%", value => Edit(look => look with { VisualizerSmoothing = value }));
        Dial("Opacity", Settings.Studio.VisualizerOpacity, 0, 100, 5, "%", value => Edit(look => look with { VisualizerOpacity = value }));
        Dial("Bar spacing", Settings.Studio.VisualizerGap, 0, 75, 5, "%", value => Edit(look => look with { VisualizerGap = value }));
        Dial("Strip height", Settings.Studio.VisualizerHeight, 30, 130, 2, " px", value => Edit(look => look with { VisualizerHeight = value }));
        Toggle("Blend from start to end color", Settings.Studio.UseGradient, value => Edit(look => look with { UseGradient = value }));
        AddColor("VisualizerStart", "Start color");
        AddColor("VisualizerEnd", "End color");
        Note("The preview uses sample motion. During playback, the visualizer follows the track’s audio.");
    }

    private void LayoutPage()
    {
        Section("Panel placement");
        Choice("Library side", Settings.Studio.LibrarySide, value => Edit(look => look with { LibrarySide = value }),
            (PanelSide.Left, "Left"), (PanelSide.Right, "Right"));
        Choice("Queue side", Settings.Studio.QueueSide, value => Edit(look => look with { QueueSide = value }),
            (PanelSide.Left, "Left"), (PanelSide.Right, "Right"));
        Toggle("Expanded sidebar", Settings.Studio.ExpandedSidebar, value => Edit(look => look with { ExpandedSidebar = value }));
        Toggle("Sidebar visualizer", Settings.Studio.SidebarVisualizer, value => Edit(look => look with { SidebarVisualizer = value }));
        Toggle("Sidebar lyrics", Settings.Studio.SidebarLyrics, value => Edit(look => look with { SidebarLyrics = value }));
        Toggle("Sidebar queue", Settings.Studio.SidebarQueue, value => Edit(look => look with { SidebarQueue = value }));
        Note("When lyrics are enabled, the player sends track details to LRCLIB to find a match.");
        Choice("Player position", Settings.Studio.PlayerDock, value => Edit(look => look with { PlayerDock = value }),
            (PlayerDock.Bottom, "Bottom"), (PlayerDock.Top, "Top"));
        Toggle("Open the sidebar on sign-in", Settings.Studio.QueueOpen, value => Edit(look => look with { QueueOpen = value }));
        Toggle("Show the page header", Settings.Studio.ShowHeader, value => Edit(look => look with { ShowHeader = value }));
        Dial("Library width", Settings.SidebarWidth, 180, 320, 5, " px", value => Change(Settings with { SidebarWidth = value }));
        Dial("Sidebar width", Settings.Studio.QueueWidth, 160, 420, 5, " px", value => Edit(look => look with { QueueWidth = value }));
        Dial("Panel spacing", Settings.Studio.Spacing, 0, 20, 1, " px", value => Edit(look => look with { Spacing = value }));
        Dial("Panel corner radius", Settings.Studio.CornerRadius, 0, 28, 1, " px", value => Edit(look => look with { CornerRadius = value }));
        Section("Tracks and typography");
        Choice("Track layout", Settings.Studio.TrackLayout, value => Edit(look => look with { TrackLayout = value }),
            (TrackLayout.List, "List"), (TrackLayout.ArtworkGrid, "Artwork grid"));
        Choice("List density", Settings.Density, value => Change(Settings with { Density = value }),
            (Density.Comfortable, "Comfortable"), (Density.Compact, "Compact"));
        Dial("Cover tile size", Settings.Studio.CoverSize, 105, 210, 1, " px", value => Edit(look => look with { CoverSize = value }));
        Toggle("Show artwork in list rows", Settings.Studio.ShowTrackArt, value => Edit(look => look with { ShowTrackArt = value }));
        Toggle("Show the album column", Settings.Studio.ShowAlbumColumn, value => Edit(look => look with { ShowAlbumColumn = value }));
        Toggle("Show track durations", Settings.Studio.ShowDurationColumn, value => Edit(look => look with { ShowDurationColumn = value }));
        Choice("Font", Settings.Studio.Font, value => Edit(look => look with { Font = value }),
            (AppFont.Segoe, "Segoe UI"), (AppFont.Aptos, "Aptos"), (AppFont.Arial, "Arial"), (AppFont.Verdana, "Verdana"),
            (AppFont.Consolas, "Consolas"), (AppFont.Georgia, "Georgia"));
        Dial("Text size", Settings.Studio.TextSize, 12, 19, 1, " px", value => Edit(look => look with { TextSize = value }));
        Dial("Interface zoom", Settings.Zoom, 85, 125, 5, "%", value => Change(Settings with { Zoom = value }));
    }

    private void IconsPage()
    {
        Section("Button style");
        Choice("Icon pack", Settings.Studio.IconSet, value => Edit(look => look with { IconSet = value }),
            (IconSet.Outline, "Windows outline"), (IconSet.Symbols, "Symbols"), (IconSet.Text, "Text labels"));
        Choice("Button treatment", Settings.Studio.ButtonLook, value => Edit(look => look with { ButtonLook = value }),
            (ButtonLook.Filled, "Filled"), (ButtonLook.Outline, "Outline"), (ButtonLook.Quiet, "Minimal"));
        Dial("Button height", Settings.Studio.ButtonHeight, 26, 49, 1, " px", value => Edit(look => look with { ButtonHeight = value }));
        Dial("Button corner radius", Settings.Studio.ButtonRadius, 0, 26, 1, " px", value => Edit(look => look with { ButtonRadius = value }));
        Dial("Button border", Settings.Studio.ButtonBorder, 0, 3, 1, " px", value => Edit(look => look with { ButtonBorder = value }));
        Dial("Icon size", Settings.Studio.IconSize, 12, 24, 1, " px", value => Edit(look => look with { IconSize = value }));
        Section("Individual icons");
        Note("Use a symbol, a short label, or a local image for any action below.");
        foreach (var (key, option) in StudioIcons.Options)
            AddIcon(key, option.Label);
    }

    private void AddIcon(string key, string label)
    {
        Settings.Studio.Icons.TryGetValue(key, out var existing);
        var row = NewRow();
        var clear = MakeButton("Reset", () =>
        {
            ChangeIcon(key, null);
            BuildPage();
        });
        var image = MakeButton(existing?.Asset is null ? "Image…" : "Replace…", () => { });
        var glyph = new TextBox { Width = 70, MaxLength = 12, MinHeight = 30, Text = existing?.Glyph ?? "", Margin = new Thickness(5, 0, 3, 0) };
        System.Windows.Automation.AutomationProperties.SetName(glyph, $"{label} custom symbol or label");
        glyph.TextChanged += (_, _) =>
        {
            Settings.Studio.Icons.TryGetValue(key, out var current);
            ChangeIcon(key, new IconOverride(glyph.Text.Trim(), current?.Asset));
        };
        image.Click += async (_, _) => await ImportAsync(iconsOnly: true, (id, _) =>
        {
            Settings.Studio.Icons.TryGetValue(key, out var current);
            ChangeIcon(key, new IconOverride(current?.Glyph, id));
        });
        var previewIcon = new StudioIcon { Key = key, Width = 36, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(clear, Dock.Right);
        DockPanel.SetDock(image, Dock.Right);
        DockPanel.SetDock(glyph, Dock.Right);
        DockPanel.SetDock(previewIcon, Dock.Left);
        row.Children.Add(clear);
        row.Children.Add(image);
        row.Children.Add(glyph);
        row.Children.Add(previewIcon);
        row.Children.Add(RowLabel(label));
        Editor.Children.Add(row);
    }

    private void ChangeIcon(string key, IconOverride? value)
    {
        var icons = new Dictionary<string, IconOverride>(Settings.Studio.Icons);
        if (value is null || string.IsNullOrEmpty(value.Glyph) && value.Asset is null)
            icons.Remove(key);
        else
            icons[key] = value;
        Edit(look => look with { Icons = icons });
    }

    private void MotionPage()
    {
        Section("Animations");
        Choice("Page transition", Settings.Studio.Transition, value => Edit(look => look with { Transition = value }),
            (PageMotion.None, "None"), (PageMotion.Fade, "Fade"), (PageMotion.Slide, "Slide"), (PageMotion.Zoom, "Zoom"));
        Dial("Transition duration", Settings.Studio.TransitionDuration, 60, 500, 10, " ms", value => Edit(look => look with { TransitionDuration = value }));
        Dial("Visualizer and GIF frame cap", Settings.Studio.FrameRate, 15, 60, 5, " FPS", value => Edit(look => look with { FrameRate = value }));
        Toggle("Reduce motion", Settings.ReduceMotion, value => Change(Settings with { ReduceMotion = value }));
        Note("Reduce motion stops animated backgrounds and the live visualizer. Music continues to play.");
        Editor.Children.Add(MakeButton("Preview transition", AnimateSample));
    }

    private void AnimateSample() => StudioMotion.Animate(SampleHeading, Settings);

    private async Task ImportAsync(bool iconsOnly, Action<string, string> complete)
    {
        if (importing)
            return;
        var dialog = new OpenFileDialog { Title = iconsOnly ? "Import an icon" : "Import a background", Filter = iconsOnly ? StudioAssets.ImageFilter : StudioAssets.MediaFilter };
        if (dialog.ShowDialog(this) != true)
            return;
        importing = true;
        ApplyButton.IsEnabled = false;
        ShowStatus("Importing file…");
        try
        {
            var id = await StudioAssets.ImportAsync(dialog.FileName, iconsOnly);
            if (!closed)
            {
                complete(id, Path.GetFileName(dialog.FileName));
                PreviewNow();
                BuildPage();
                ShowStatus($"Imported {Path.GetFileName(dialog.FileName)}.");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            if (!closed)
                ShowStatus(error.Message, error: true);
        }
        finally
        {
            importing = false;
            if (!closed)
                ApplyButton.IsEnabled = true;
        }
    }

    private void Edit(Func<StudioPreferences, StudioPreferences> edit) => Change(Settings with { Studio = edit(Settings.Studio) });
    private void Change(DesktopSettings value) { Settings = value; SchedulePreview(); }
    private void SchedulePreview() { changes.Stop(); changes.Start(); }

    private void PreviewNow()
    {
        changes.Stop();
        preview(Settings);
        MainWindow.ApplyCaption(this, Settings.IsLight);
        var look = Settings.Studio;
        var radius = look.CornerRadius;
        SampleWindowBackground.SetCorner(radius);
        SampleHeaderBackground.SetCorner(radius);
        SamplePlayerBackground.SetCorner(radius);
        SampleWindowBackground.Apply(look.WindowBackground, albumArtwork, Settings.ReduceMotion, look.FrameRate);
        SampleHeaderBackground.Apply(look.HeaderBackground, albumArtwork, Settings.ReduceMotion, look.FrameRate);
        SamplePlayerBackground.Apply(look.PlayerBackground, albumArtwork, Settings.ReduceMotion, look.FrameRate);
        SampleVisualizer.Apply(look, StudioPalette.Resolve(Settings));
        SampleVisualizer.Visibility = look.Visualizer == VisualizerMode.Off ? Visibility.Collapsed : Visibility.Visible;
        samples.Interval = TimeSpan.FromSeconds(1d / Math.Min(30, look.FrameRate));
        if (!Settings.ReduceMotion && look.Visualizer != VisualizerMode.Off)
            samples.Start();
        else
            samples.Stop();
        DrawSample();
    }

    private void DrawSample()
    {
        if (SampleVisualizer.Visibility != Visibility.Visible)
            return;
        phase += .17;
        var peaks = new float[AudioFrame.Size];
        var wave = new float[AudioFrame.Size];
        for (var i = 0; i < AudioFrame.Size; i++)
        {
            peaks[i] = (float)((.34 + .28 * Math.Sin(phase + i * .27) + .15 * Math.Sin(phase * 2.1 - i * .57)) * (1 - i / 105d));
            wave[i] = (float)(.42 * Math.Sin(i * .27 + phase) * (.48 + .42 * Math.Cos(i * .105 + phase * .4)));
        }
        SampleVisualizer.Update(new AudioFrame(peaks, wave, .58f));
    }

    private void ResetClicked(object sender, RoutedEventArgs e)
    {
        Settings = UsePreset(StudioPresets.BuiltIn[0]);
        PreviewNow();
        BuildPage();
        ShowStatus("Default appearance restored in preview.");
    }

    private void ApplyClicked(object sender, RoutedEventArgs e)
    {
        if (!importing)
            DialogResult = true;
    }

    private void ShowStatus(string message, bool error = false)
    {
        Status.Text = message;
        Status.ToolTip = message;
        Status.SetResourceReference(ForegroundProperty, error ? "ErrorBrush" : "MutedBrush");
    }

    private void Section(string title) => Editor.Children.Add(new TextBlock
    {
        Text = title, Style = (Style)FindResource("SectionTitle"), Margin = new Thickness(0, Editor.Children.Count == 0 ? 0 : 12, 0, 7)
    });

    private void Note(string message) => Editor.Children.Add(new TextBlock
    {
        Text = message, Style = (Style)FindResource("Muted"), Margin = new Thickness(0, 3, 0, 8), FontSize = 12
    });

    private static DockPanel NewRow() => new() { LastChildFill = true, Margin = new Thickness(0, 0, 0, 5), MinHeight = 30 };
    private static TextBlock RowLabel(string title) => new()
    {
        Text = title, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 6, 1)
    };
    private static Button MakeButton(object content, Action action)
    {
        var button = new Button { Content = content, Padding = new Thickness(8, 4, 8, 4), MinHeight = 30, Margin = new Thickness(2, 0, 0, 0) };
        button.Click += (_, _) => action();
        return button;
    }

    private void Choice<T>(string label, T initial, Action<T> change, params (T Value, string Label)[] choices) where T : struct, Enum
    {
        var row = NewRow();
        var picker = new ComboBox
        {
            ItemsSource = choices.Select(item => item.Label), SelectedIndex = Array.FindIndex(choices, item => EqualityComparer<T>.Default.Equals(item.Value, initial)),
            Width = 174, Style = (Style)FindResource("StudioChoice")
        };
        System.Windows.Automation.AutomationProperties.SetName(picker, label);
        picker.SelectionChanged += (_, _) => { if (picker.SelectedIndex >= 0) change(choices[picker.SelectedIndex].Value); };
        DockPanel.SetDock(picker, Dock.Right);
        row.Children.Add(picker);
        row.Children.Add(RowLabel(label));
        Editor.Children.Add(row);
    }

    private void Dial(string label, int initial, int minimum, int maximum, int tick, string suffix, Action<int> change)
    {
        var row = NewRow();
        var valueLabel = RowLabel(initial + suffix);
        valueLabel.Width = 51;
        valueLabel.TextAlignment = TextAlignment.Right;
        var slider = new Slider
        {
            Width = 118, Minimum = minimum, Maximum = maximum, Value = initial, TickFrequency = tick,
            Style = (Style)FindResource("PlayerSlider"), IsMoveToPointEnabled = true
        };
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, e) =>
        {
            var value = (int)e.NewValue;
            valueLabel.Text = value + suffix;
            change(value);
        };
        DockPanel.SetDock(valueLabel, Dock.Right);
        DockPanel.SetDock(slider, Dock.Right);
        row.Children.Add(valueLabel);
        row.Children.Add(slider);
        row.Children.Add(RowLabel(label));
        Editor.Children.Add(row);
    }

    private void Toggle(string label, bool initial, Action<bool> change)
    {
        var check = new CheckBox { Content = label, IsChecked = initial, Margin = new Thickness(0, 5, 0, 7) };
        check.Checked += (_, _) => change(true);
        check.Unchecked += (_, _) => change(false);
        Editor.Children.Add(check);
    }
}
