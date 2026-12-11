using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace NovaStream.Desktop;

public partial class MainWindow
{
    private readonly AudioStreamHost streams = new();
    private readonly DispatcherTimer ticker = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer seekTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly DispatcherTimer volumeTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private CancellationTokenSource? playbackRequest;
    private MediaPlayer? audio;
    private Track[] queue = [];
    private int queueIndex = -1;
    private bool playing;
    private bool loadingTrack;
    private bool repeat;
    private bool settingSeek;
    private bool settingVolume;
    private bool queueKnown;
    private DateTime lastSync;
    private Task? syncPlayback;
    private ThumbButtonInfo? taskbarPrevious;
    private ThumbButtonInfo? taskbarToggle;
    private ThumbButtonInfo? taskbarNext;
    private HwndSource? windowSource;

    private Track? CurrentTrack => queueIndex >= 0 && queueIndex < queue.Length ? queue[queueIndex] : null;

    private void InitializePlayer()
    {
        ticker.Tick += (_, _) => TickPlayback();
        seekTimer.Tick += (_, _) =>
        {
            seekTimer.Stop();
            if (audio is { NaturalDuration.HasTimeSpan: true } player)
                player.Position = TimeSpan.FromSeconds(Math.Min(Seek.Value, player.NaturalDuration.TimeSpan.TotalSeconds));
        };
        volumeTimer.Tick += (_, _) => { volumeTimer.Stop(); SaveSettings(); };

        taskbarPrevious = TaskbarButton("Previous track", "\uE892", () => PreviousClicked(this, new RoutedEventArgs()));
        taskbarToggle = TaskbarButton("Play or pause", "\uE768", () => TogglePlayClicked(this, new RoutedEventArgs()));
        taskbarNext = TaskbarButton("Next track", "\uE893", () => NextClicked(this, new RoutedEventArgs()));
        TaskbarItemInfo = new TaskbarItemInfo { ThumbButtonInfos = [taskbarPrevious, taskbarToggle, taskbarNext] };
        SourceInitialized += (_, _) =>
        {
            windowSource = (HwndSource?)PresentationSource.FromVisual(this);
            windowSource?.AddHook(HandleMediaKeys);
        };
        UpdatePlaybackControls();
        ticker.Start();
    }

    private static ThumbButtonInfo TaskbarButton(string label, string glyph, Action action)
    {
        var button = new ThumbButtonInfo { Description = label, ImageSource = MediaIcon(glyph) };
        button.Click += (_, _) => action();
        return button;
    }

    private static ImageSource MediaIcon(string glyph, bool outline = true)
    {
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            var text = new FormattedText(glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(outline ? "Segoe MDL2 Assets" : "Segoe UI, Segoe UI Symbol"), glyph.Length > 2 ? 10 : 15, Brushes.White, 1);
            context.DrawText(text, new Point(2, 1));
        }
        var image = new DrawingImage(drawing.Drawing);
        image.Freeze();
        return image;
    }

    private IntPtr HandleMediaKeys(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int appCommand = 0x0319;
        if (message != appCommand || CurrentTrack is null)
            return IntPtr.Zero;
        switch ((lParam.ToInt64() >> 16) & 0x0fff)
        {
            case 11: NextClicked(this, new RoutedEventArgs()); break;
            case 12: PreviousClicked(this, new RoutedEventArgs()); break;
            case 13: SetPlaying(false); break;
            case 14: TogglePlayClicked(this, new RoutedEventArgs()); break;
            case 46 when !playing: TogglePlayClicked(this, new RoutedEventArgs()); break;
            case 47: SetPlaying(false); break;
            default: return IntPtr.Zero;
        }
        handled = true;
        return new IntPtr(1);
    }

    private void SetVolumeForServer(Uri server)
    {
        settingVolume = true;
        Volume.Value = settings.ServerVolumes.TryGetValue(server.AbsoluteUri, out var value) && double.IsFinite(value)
            ? Math.Clamp(value, 0, 1) : .8;
        settingVolume = false;
    }

    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (audio is not null)
            audio.Volume = e.NewValue;
        if (settingVolume || api is null)
            return;
        settings.ServerVolumes[api.Server.AbsoluteUri] = e.NewValue;
        volumeTimer.Stop();
        volumeTimer.Start();
    }

    private void SeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (settingSeek || audio is not { NaturalDuration.HasTimeSpan: true })
            return;
        PositionLabel.Text = Track.FormatDuration(e.NewValue);
        seekTimer.Stop();
        seekTimer.Start();
    }

    private async void TrackPlayClicked(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is Track track)
            await PlayTrackAsync(track);
    }

    private async void TrackDoubleClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject visual && ItemsControl.ContainerFromElement(TrackList, visual) is ListBoxItem { Content: Track track } &&
            !IsInsideButton(visual))
            await PlayTrackAsync(track);
    }

    private static bool IsInsideButton(DependencyObject? visual)
    {
        while (visual is Visual)
        {
            if (visual is Button)
                return true;
            if (visual is ListBoxItem)
                return false;
            visual = VisualTreeHelper.GetParent(visual);
        }
        return false;
    }

    private async void TrackKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && TrackList.SelectedItem is Track track)
        {
            e.Handled = true;
            await PlayTrackAsync(track);
        }
    }

    private Task PlayTrackAsync(Track track)
    {
        var index = Array.IndexOf(visibleTracks, track);
        return index >= 0 && route.Page is Page.Playlist or Page.Artist or Page.Album
            ? StartQueueAsync(visibleTracks, index) : StartQueueAsync([track]);
    }

    private async void PlayPageClicked(object sender, RoutedEventArgs e) => await StartQueueAsync(visibleTracks);

    private async void ShufflePageClicked(object sender, RoutedEventArgs e)
    {
        var shuffled = visibleTracks.ToArray();
        Random.Shared.Shuffle(shuffled.AsSpan());
        await StartQueueAsync(shuffled);
    }

    private async Task StartQueueAsync(Track[] tracks, int start = 0)
    {
        if (tracks.Length == 0 || api is null)
            return;
        queue = tracks.ToArray();
        queueKnown = true;
        await OpenQueueTrackAsync(start);
    }

    private void AddToQueue(Track track)
    {
        if (queue.Length >= 500)
        {
            ShowStatus("The playback queue already contains 500 tracks.", error: true);
            return;
        }
        queue = [.. queue, track];
        queueKnown = true;
        UpdateQueue();
        ShowStatus($"Added “{track.Name}” to the queue.");
    }

    private async void TogglePlayClicked(object sender, RoutedEventArgs e)
    {
        if (loadingTrack)
            return;
        if (audio is null && queue.Length > 0)
            await OpenQueueTrackAsync(Math.Max(0, queueIndex));
        else if (audio?.NaturalDuration.HasTimeSpan == true && audio.Position >= audio.NaturalDuration.TimeSpan - TimeSpan.FromMilliseconds(150))
        {
            audio.Position = TimeSpan.Zero;
            SetPlaying(true);
        }
        else
            SetPlaying(!playing);
    }

    private async void PreviousClicked(object sender, RoutedEventArgs e)
    {
        if (audio?.Position.TotalSeconds > 3)
        {
            audio.Position = TimeSpan.Zero;
            return;
        }
        if (queueIndex > 0)
            await OpenQueueTrackAsync(queueIndex - 1);
        else if (repeat && queue.Length > 1)
            await OpenQueueTrackAsync(queue.Length - 1);
        else if (audio is not null)
            audio.Position = TimeSpan.Zero;
    }

    private async void NextClicked(object sender, RoutedEventArgs e) => await AdvanceAsync();

    private Task AdvanceAsync()
    {
        if (queueIndex + 1 < queue.Length)
            return OpenQueueTrackAsync(queueIndex + 1);
        if (repeat && queue.Length > 0)
            return OpenQueueTrackAsync(0);
        SetPlaying(false);
        return Task.CompletedTask;
    }

    private void RepeatClicked(object sender, RoutedEventArgs e)
    {
        repeat = !repeat;
        SetNavSelection(RepeatButton, repeat);
        RepeatButton.ToolTip = repeat ? "Repeat queue is on" : "Repeat queue";
        AutomationProperties.SetName(RepeatButton, RepeatButton.ToolTip.ToString()!);
        UpdatePlaybackControls();
    }

    private void QueueClicked(object sender, RoutedEventArgs e)
    {
        SetQueueVisible(QueuePanel.Visibility != Visibility.Visible);
    }

    private async void QueuedTrackClicked(object sender, RoutedEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(QueueList, (DependencyObject)sender) is ListBoxItem item)
            await OpenQueueTrackAsync(QueueList.ItemContainerGenerator.IndexFromContainer(item));
    }

    private async void QueueDoubleClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject visual && ItemsControl.ContainerFromElement(QueueList, visual) is ListBoxItem item &&
            !IsInsideButton(visual))
            await OpenQueueTrackAsync(QueueList.ItemContainerGenerator.IndexFromContainer(item));
    }

    private async void QueueKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && QueueList.SelectedIndex >= 0)
        {
            e.Handled = true;
            await OpenQueueTrackAsync(QueueList.SelectedIndex);
        }
    }

    private async void FavoriteClicked(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is { } track)
            await RunActionAsync(() => ToggleFavoriteAsync(track));
    }

    private async Task OpenQueueTrackAsync(int index, double position = 0, bool autoplay = true)
    {
        if (api is not { } current || session is null || index < 0 || index >= queue.Length)
            return;
        playbackRequest?.Cancel();
        playbackRequest?.Dispose();
        playbackRequest = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        var token = playbackRequest.Token;
        queueIndex = index;
        var track = queue[index];
        CloseAudio();
        loadingTrack = true;
        NowTitle.Text = track.Name;
        NowDetail.Text = track.PlayableId.HasValue ? track.Artist : "Preparing on server…";
        NowCover.SourcePath = track.Art;
        UpdateBackdropArtwork();
        UpdateQueue();
        ResetTimeline();

        try
        {
            var prepared = await current.PrepareTrackAsync(track, new Progress<string>(message =>
            {
                if (!token.IsCancellationRequested && loadingTrack)
                    NowDetail.Text = message;
            }), token);
            token.ThrowIfCancellationRequested();
            queue[index] = prepared;
            RememberPrepared(prepared);
            var source = await streams.OpenAsync(current, prepared.PlayableId!.Value, token);
            token.ThrowIfCancellationRequested();

            var player = new MediaPlayer { Volume = Volume.Value };
            audio = player;
            player.MediaOpened += (_, _) =>
            {
                if (token.IsCancellationRequested || !ReferenceEquals(audio, player))
                    return;
                loadingTrack = false;
                NowDetail.Text = prepared.Artist;
                NowCover.SourcePath = prepared.Art;
                UpdateBackdropArtwork();
                if (player.NaturalDuration.HasTimeSpan)
                    player.Position = TimeSpan.FromSeconds(Math.Clamp(position, 0,
                        Math.Max(0, player.NaturalDuration.TimeSpan.TotalSeconds - .25)));
                SetPlaying(autoplay);
                UpdateAnalysis();
                TickPlayback();
                _ = PrepareNextTrackAsync(current, queue, index, token);
            };
            player.MediaEnded += async (_, _) =>
            {
                if (ReferenceEquals(audio, player))
                    await AdvanceAsync();
            };
            player.MediaFailed += (_, _) =>
            {
                if (!ReferenceEquals(audio, player))
                    return;
                CloseAudio();
                NowDetail.Text = "Playback unavailable";
                ShowStatus("Windows could not play this track. Check the server connection and try again.", error: true);
                UpdatePlaybackControls();
            };
            player.Open(source);
            UpdateQueue();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (IsExpected(error) && !token.IsCancellationRequested)
        {
            CloseAudio();
            NowDetail.Text = "Playback unavailable";
            ShowStatus(ErrorMessage(error), error: true);
            UpdatePlaybackControls();
        }
        catch (Exception error) when (token.IsCancellationRequested && IsExpected(error)) { }
    }

    private void SetPlaying(bool value)
    {
        var started = value && !playing;
        playing = value && audio is not null;
        if (playing)
        {
            audio!.Play();
            if (started && CurrentTrack?.PlayableId is { } songId && api is { } current && session is not null)
                _ = RecordPlayAsync(current, songId, session.Token);
        }
        else
            audio?.Pause();
        UpdatePlaybackControls();
        UpdateAnalysis();
    }

    private async Task PrepareNextTrackAsync(NovaApi current, Track[] currentQueue, int index, CancellationToken token)
    {
        var next = index + 1;
        if (next >= currentQueue.Length || currentQueue[next].PlayableId.HasValue)
            return;
        try
        {
            var prepared = await current.PrepareTrackAsync(currentQueue[next], null, token);
            if (!token.IsCancellationRequested && ReferenceEquals(queue, currentQueue))
            {
                currentQueue[next] = prepared;
                RememberPrepared(prepared);
                UpdateQueue();
            }
        }
        catch (Exception error) when (IsExpected(error)) { }
    }

    private async Task RecordPlayAsync(NovaApi current, long songId, CancellationToken token)
    {
        if (recordedSong == songId)
            return;
        recordedSong = songId;
        try { await current.SendAsync(HttpMethod.Post, $"/history/{songId}", null, token); }
        catch (Exception error) when (IsExpected(error)) { }
    }

    private long? recordedSong;

    private void RememberPrepared(Track prepared)
    {
        var previous = songs.FirstOrDefault(track => track.Key == prepared.Key);
        if (previous is not null)
            songs = songs.Where(track => track.Key != prepared.Key).ToArray();
        songs = [prepared, .. songs];
    }

    private void UpdateQueue()
    {
        QueueList.ItemsSource = null;
        QueueList.ItemsSource = queue;
        QueueList.SelectedIndex = queueIndex;
        QueueCount.Text = queue.Length == 1 ? "1 track" : $"{queue.Length} tracks";
        UpdateSidebarLyrics();
        UpdateFavorite();
        UpdatePlaybackControls();
    }

    private void UpdateFavorite()
    {
        FavoriteButton.IsEnabled = CurrentTrack is not null;
        var favorite = CurrentTrack is { } track && favorites.ContainsKey(track.Key);
        FavoriteIcon.Key = favorite ? "Favorited" : "Favorite";
        FavoriteButton.ToolTip = favorite ? "Remove from Favorites" : "Add to Favorites";
        AutomationProperties.SetName(FavoriteButton, FavoriteButton.ToolTip.ToString()!);
    }

    private void UpdatePlaybackControls()
    {
        PlayButton.IsEnabled = !loadingTrack && queue.Length > 0;
        PreviousButton.IsEnabled = queueIndex >= 0;
        NextButton.IsEnabled = queueIndex + 1 < queue.Length || (repeat && queue.Length > 0);
        PlayGlyph.Key = playing ? "Pause" : "Play";
        if (taskbarToggle is not null)
        {
            taskbarToggle.IsEnabled = PlayButton.IsEnabled;
            taskbarToggle.ImageSource = TaskbarIcon(PlayGlyph.Key, playing ? "\uE769" : "\uE768");
            taskbarPrevious!.IsEnabled = PreviousButton.IsEnabled;
            taskbarNext!.IsEnabled = NextButton.IsEnabled;
        }
        Seek.IsEnabled = audio is { NaturalDuration.HasTimeSpan: true };
    }

    private void TickPlayback()
    {
        if (audio is { NaturalDuration.HasTimeSpan: true } player && !seekTimer.IsEnabled)
        {
            var duration = player.NaturalDuration.TimeSpan.TotalSeconds;
            var position = player.Position.TotalSeconds;
            settingSeek = true;
            Seek.Maximum = Math.Max(1, duration);
            Seek.Value = Math.Clamp(position, 0, Seek.Maximum);
            settingSeek = false;
            PositionLabel.Text = Track.FormatDuration(position);
            DurationLabel.Text = Track.FormatDuration(duration);
        }

        if (queueKnown && !closing && !connecting && api is { } current && session is not null &&
            DateTime.UtcNow - lastSync > TimeSpan.FromSeconds(5) && (syncPlayback is null || syncPlayback.IsCompleted))
        {
            lastSync = DateTime.UtcNow;
            syncPlayback = SavePlaybackAsync(current, session.Token);
        }
    }

    private void ResetTimeline()
    {
        seekTimer.Stop();
        settingSeek = true;
        Seek.Value = Seek.Minimum;
        Seek.Maximum = 1;
        settingSeek = false;
        PositionLabel.Text = DurationLabel.Text = "0:00";
    }

    private async Task RestorePlaybackAsync(NovaApi current, CancellationToken token)
    {
        var response = await current.GetAsync<PlaybackResponse>("/playback-state", token);
        if (token.IsCancellationRequested || queueKnown)
            return;
        if (response.State is not { Queue.Length: > 0 } saved)
            return;
        queue = saved.Queue.Select(track => track.AsLibrarySong()).ToArray();
        queueKnown = true;
        if (saved.QueueIndex >= 0 && saved.QueueIndex < queue.Length)
            await OpenQueueTrackAsync(saved.QueueIndex, saved.PositionSeconds, autoplay: false);
        else
            UpdateQueue();
    }

    private async Task SavePlaybackAsync(NovaApi current, CancellationToken token)
    {
        var ready = queue.Select((track, index) => (track.PlayableId, index)).Where(item => item.PlayableId.HasValue).Take(500).ToArray();
        var selected = Array.FindIndex(ready, item => item.index == queueIndex);
        if (selected == -1 && queueIndex >= 0 && ready.Length > 0)
            selected = 0;
        var position = audio?.Position.TotalSeconds ?? 0;
        try
        {
            await current.SendAsync(HttpMethod.Put, "/playback-state", new
            {
                queue = ready.Select(item => new { id = item.PlayableId!.Value }),
                queueIndex = selected,
                positionSeconds = CurrentTrack?.PlayableId is null ? 0 : Math.Max(0, position)
            }, token);
        }
        catch (Exception error) when (IsExpected(error)) { }
    }

    private async Task FinishPlaybackAsync()
    {
        if (!queueKnown || api is not { } current || session is null)
            return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            if (syncPlayback is { IsCompleted: false })
                await syncPlayback.WaitAsync(timeout.Token);
            await SavePlaybackAsync(current, timeout.Token);
        }
        catch (OperationCanceledException) { }
    }

    private void CloseAudio()
    {
        var old = audio;
        audio = null;
        StopAnalysis();
        old?.Close();
        streams.CloseTrack();
        loadingTrack = false;
        playing = false;
        recordedSong = null;
    }

    private void StopPlayback()
    {
        playbackRequest?.Cancel();
        playbackRequest?.Dispose();
        playbackRequest = null;
        CloseAudio();
        queue = [];
        queueIndex = -1;
        queueKnown = false;
        syncPlayback = null;
        repeat = false;
        SetQueueVisible(false);
        SetNavSelection(RepeatButton, false);
        NowCover.SourcePath = null;
        UpdateBackdropArtwork();
        NowTitle.Text = "Nothing playing";
        NowDetail.Text = "Choose a track";
        ResetTimeline();
        UpdateQueue();
    }

    private async Task DisposePlayerAsync()
    {
        ticker.Stop();
        DisposeVisuals();
        seekTimer.Stop();
        volumeTimer.Stop();
        windowSource?.RemoveHook(HandleMediaKeys);
        await streams.DisposeAsync();
    }
}
