using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace NovaStream.Desktop;

public partial class MainWindow
{
    private readonly DispatcherTimer visualizerTimer = new(DispatcherPriority.Render);
    private DesktopSettings? previewAppearance;
    private AudioAnalysis? analysis;
    private Uri? analyzerSource;
    private int galleryColumns;

    private DesktopSettings Appearance => previewAppearance ?? settings;

    private void InitializeVisuals()
    {
        visualizerTimer.Tick += (_, _) => RenderAudioFrame();
        SizeChanged += (_, _) => UpdatePanelWidths();
        StateChanged += (_, _) =>
        {
            var minimized = WindowState == WindowState.Minimized;
            WindowBackdrop.SetSuspended(minimized);
            HeaderBackdrop.SetSuspended(minimized);
            PlayerBackdrop.SetSuspended(minimized);
            UpdateAnalysis();
        };
        foreach (var renderer in new[] { WindowBackdrop, HeaderBackdrop, PlayerBackdrop })
            renderer.MediaFailed += message =>
            {
                if (Workspace.IsVisible)
                    ShowStatus(message, error: true);
            };
    }

    private void ApplyAppearance(DesktopSettings? preview = null, bool? previewQueue = null)
    {
        previewAppearance = preview;
        var view = Appearance;
        var custom = view.Studio;
        StudioPalette.Apply(view);
        StudioIcons.Apply(custom);
        var expanded = custom.ExpandedSidebar;
        SidebarTitle.Text = expanded ? "Now playing" : "Queue";
        QueueButton.ToolTip = expanded ? "Show sidebar" : "Show queue";
        System.Windows.Automation.AutomationProperties.SetName(QueueButton, QueueButton.ToolTip.ToString()!);
        SidebarVisualizerSection.Visibility = expanded && custom.SidebarVisualizer ? Visibility.Visible : Visibility.Collapsed;
        SidebarLyricsSection.Visibility = expanded && custom.SidebarLyrics ? Visibility.Visible : Visibility.Collapsed;
        var showQueue = !expanded || custom.SidebarQueue || (!custom.SidebarVisualizer && !custom.SidebarLyrics);
        QueueList.Visibility = showQueue ? Visibility.Visible : Visibility.Collapsed;
        SidebarQueueHeading.Visibility = expanded && showQueue ? Visibility.Visible : Visibility.Collapsed;
        LyricsRow.Height = SidebarLyricsSection.Visibility == Visibility.Visible
            ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        QueueListRow.Height = showQueue ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        QueueCount.Visibility = showQueue ? Visibility.Visible : Visibility.Collapsed;
        UpdateSidebarLyrics();
        Resources["TrackHeight"] = view.Density == Density.Compact ? 43d : 55d;
        Resources["GalleryCoverWidth"] = (double)custom.CoverSize;
        Resources["GalleryArtSize"] = custom.CoverSize - 12d;
        InterfaceScale.ScaleX = InterfaceScale.ScaleY = view.Zoom / 100d;
        ApplyCaption(this, view.IsLight);

        var panels = new List<Border>(3);
        if (custom.QueueSide == PanelSide.Left)
            panels.Add(QueuePanel);
        if (custom.LibrarySide == PanelSide.Left)
            panels.Add(LibraryPanel);
        panels.Add(ContentPanel);
        if (custom.LibrarySide == PanelSide.Right)
            panels.Add(LibraryPanel);
        if (custom.QueueSide == PanelSide.Right)
            panels.Add(QueuePanel);

        var top = custom.PlayerDock == PlayerDock.Top;
        FirstWorkspaceRow.Height = top ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        SecondWorkspaceRow.Height = top ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        Grid.SetRow(PlayerPanel, top ? 0 : 1);
        PlayerPanel.Margin = top ? new Thickness(0, 0, 0, custom.Spacing) : new Thickness(0, custom.Spacing, 0, 0);
        for (var column = 0; column < panels.Count; column++)
        {
            var panel = panels[column];
            Grid.SetColumn(panel, column);
            Grid.SetRow(panel, top ? 1 : 0);
            Workspace.ColumnDefinitions[column].Width = panel == ContentPanel ? new GridLength(1, GridUnitType.Star)
                : panel == QueuePanel ? GridLength.Auto : new GridLength(view.SidebarWidth);
            var gap = panel == ContentPanel ? 0 : custom.Spacing;
            var contentIndex = panels.IndexOf(ContentPanel);
            panel.Margin = column < contentIndex ? new Thickness(0, 0, gap, 0) : new Thickness(gap, 0, 0, 0);
        }

        if (previewQueue.HasValue)
            SetQueueVisible(previewQueue.Value);
        UpdatePanelWidths();
        PageHero.Visibility = custom.ShowHeader ? Visibility.Visible : Visibility.Collapsed;
        TrackList.Visibility = custom.TrackLayout == TrackLayout.List ? Visibility.Visible : Visibility.Collapsed;
        TrackGallery.Visibility = custom.TrackLayout == TrackLayout.ArtworkGrid ? Visibility.Visible : Visibility.Collapsed;
        UpdateTrackLayout(force: true);
        StripVisualizer.Height = custom.VisualizerHeight;
        var visuals = custom.Visualizer != VisualizerMode.Off && !view.ReduceMotion;
        var placement = !custom.ShowHeader && custom.VisualizerPlacement == VisualizerPlacement.Header
            ? VisualizerPlacement.Strip : custom.VisualizerPlacement;
        StripVisualizer.Visibility = visuals && placement == VisualizerPlacement.Strip ? Visibility.Visible : Visibility.Collapsed;
        PlayerVisualizer.Visibility = visuals && placement == VisualizerPlacement.Player ? Visibility.Visible : Visibility.Collapsed;
        HeaderVisualizer.Visibility = visuals && placement == VisualizerPlacement.Header ? Visibility.Visible : Visibility.Collapsed;
        var palette = StudioPalette.Resolve(view);
        foreach (var visualizer in new[] { StripVisualizer, PlayerVisualizer, HeaderVisualizer })
            visualizer.Apply(custom, palette);
        SidebarVisualizerView.Apply(custom.Visualizer == VisualizerMode.Off
            ? custom with { Visualizer = VisualizerMode.Spectrum } : custom, palette);
        visualizerTimer.Interval = TimeSpan.FromSeconds(1d / custom.FrameRate);
        HeaderBackdrop.SetCorner(custom.CornerRadius);
        PlayerBackdrop.SetCorner(custom.CornerRadius);
        UpdateBackdropArtwork();
        UpdateAnalysis();
        if (taskbarPrevious is not null)
            taskbarPrevious.ImageSource = TaskbarIcon("Previous", "\uE892");
        if (taskbarNext is not null)
            taskbarNext.ImageSource = TaskbarIcon("Next", "\uE893");
        UpdatePlaybackControls();
    }

    private static ImageSource TaskbarIcon(string key, string fallback)
    {
        var design = Application.Current.TryFindResource("StudioIcon." + key) as IconDesign;
        return design?.Image ?? MediaIcon(design?.Value ?? fallback, design?.Segoe ?? true);
    }

    private void SetQueueVisible(bool open)
    {
        QueuePanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SetNavSelection(QueueButton, open);
        UpdatePanelWidths();
        UpdateSidebarLyrics();
        UpdateAnalysis();
    }

    private void UpdatePanelWidths()
    {
        if (ActualWidth <= 0)
            return;
        var view = Appearance;
        var queueOpen = QueuePanel.Visibility == Visibility.Visible;
        var available = Math.Max(0, ActualWidth / (view.Zoom / 100d) - 332 - view.Studio.Spacing * 2);
        var requestedQueue = queueOpen ? view.Studio.QueueWidth : 0;
        var excess = Math.Max(0, view.SidebarWidth + requestedQueue - available);
        var reduction = Math.Min(excess / (queueOpen ? 2 : 1), view.SidebarWidth - 155);
        Workspace.ColumnDefinitions[Grid.GetColumn(LibraryPanel)].Width = new GridLength(view.SidebarWidth - reduction);
        QueuePanel.Width = Math.Max(135, view.Studio.QueueWidth - (excess - reduction));
    }

    private void GallerySizeChanged(object sender, SizeChangedEventArgs e) => UpdateTrackLayout();

    private void UpdateTrackLayout(bool force = false)
    {
        if (Appearance.Studio.TrackLayout != TrackLayout.ArtworkGrid)
        {
            TrackGallery.ItemsSource = null;
            galleryColumns = 0;
            return;
        }

        var columns = Math.Max(1, (int)Math.Floor((TrackGallery.ActualWidth - 18) / (Appearance.Studio.CoverSize + 6)));
        if (force || columns != galleryColumns)
        {
            galleryColumns = columns;
            TrackGallery.ItemsSource = visibleTracks.Chunk(columns).ToArray();
        }
    }

    private void UpdateBackdropArtwork()
    {
        var view = Appearance;
        var custom = view.Studio;
        var art = NowCover.SourcePath;
        WindowBackdrop.Apply(custom.WindowBackground, art, view.ReduceMotion, custom.FrameRate);
        HeaderBackdrop.Apply(custom.HeaderBackground, HeroArt.SourcePath ?? art, view.ReduceMotion, custom.FrameRate);
        PlayerBackdrop.Apply(custom.PlayerBackground, art, view.ReduceMotion, custom.FrameRate);
    }

    private void AnimateHeader() => StudioMotion.Animate(PageTitle, Appearance);

    private void UpdateAnalysis()
    {
        var view = Appearance;
        var sidebarVisual = QueuePanel.IsVisible && SidebarVisualizerSection.IsVisible;
        if ((view.Studio.Visualizer == VisualizerMode.Off && !sidebarVisual) || view.ReduceMotion || WindowState == WindowState.Minimized)
        {
            StopAnalysis();
            visualizerTimer.Stop();
            return;
        }
        if (audio is { Source: { } source, NaturalDuration.HasTimeSpan: true } player && playing && analyzerSource != source)
        {
            StopAnalysis();
            analyzerSource = source;
            analysis = new AudioAnalysis(source, player.Position.TotalSeconds);
        }
        visualizerTimer.Start();
    }

    private void RenderAudioFrame()
    {
        var frame = analysis is not null && audio is { } player && playing && Workspace.IsVisible
            ? analysis.Get(player.Position.TotalSeconds) : null;
        if (StripVisualizer.IsVisible)
            StripVisualizer.Update(frame);
        if (HeaderVisualizer.IsVisible)
            HeaderVisualizer.Update(frame);
        if (PlayerVisualizer.IsVisible)
            PlayerVisualizer.Update(frame);
        if (SidebarVisualizerView.IsVisible)
            SidebarVisualizerView.Update(frame);
    }

    private void StopAnalysis()
    {
        analysis?.Dispose();
        analysis = null;
        analyzerSource = null;
    }

    private void DisposeVisuals()
    {
        visualizerTimer.Stop();
        StopAnalysis();
        WindowBackdrop.SetSuspended(true);
        HeaderBackdrop.SetSuspended(true);
        PlayerBackdrop.SetSuspended(true);
    }
}
