using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace NovaStream.Desktop;

public partial class MainWindow
{
    private enum Page { Home, Search, Library, Playlist, Artist, Album }

    private sealed record Route(Page Page, string Query = "", long PlaylistId = 0, string Source = "", string CatalogId = "");
    private sealed record Card(string Title, string? Subtitle, string? Art, Route? Target = null, Track? Track = null);

    private Route route = new(Page.Home);
    private readonly Stack<Route> back = new();
    private readonly Stack<Route> forward = new();
    private CancellationTokenSource? pageLoad;
    private Playlist[] playlists = [];
    private Track[] songs = [];
    private Track[] visibleTracks = [];
    private Playlist? currentPlaylist;
    private CatalogItem? currentCatalog;
    private readonly Dictionary<string, Track> favorites = new(StringComparer.Ordinal);
    private readonly HashSet<string> favoriteChanges = new(StringComparer.Ordinal);
    private bool updatingSidebar;

    private async Task LoadAccountLibraryAsync(NovaApi account, CancellationToken token)
    {
        var songTask = account.GetAsync<SongResponse>("/songs", token);
        var playlistTask = LoadPlaylistsAsync(account, token);
        await Task.WhenAll(songTask, playlistTask);
        token.ThrowIfCancellationRequested();
        songs = (await songTask).Songs.Select(track => track.AsLibrarySong()).ToArray();
        await NavigateAsync(new Route(Page.Home), remember: false);
    }

    private async Task LoadPlaylistsAsync(NovaApi account, CancellationToken token)
    {
        var data = await account.GetAsync<PlaylistsResponse>("/playlists", token);
        token.ThrowIfCancellationRequested();
        playlists = data.Playlists.OrderByDescending(item => item.IsFavorites).ToArray();
        SyncSidebar();
        var playlist = playlists.FirstOrDefault(item => item.IsFavorites);
        if (playlist is null)
            return;
        var detail = await account.GetAsync<PlaylistResponse>($"/playlists/{playlist.Id}", token);
        token.ThrowIfCancellationRequested();
        favorites.Clear();
        foreach (var track in detail.Tracks ?? [])
            favorites[track.Key] = track;
        UpdateFavorite();
    }

    private void SyncSidebar()
    {
        updatingSidebar = true;
        PlaylistList.ItemsSource = playlists;
        PlaylistList.SelectedItem = playlists.FirstOrDefault(item => route.Page == Page.Playlist && item.Id == route.PlaylistId);
        updatingSidebar = false;
    }

    private async void HomeClicked(object sender, RoutedEventArgs e) => await NavigateAsync(new Route(Page.Home));
    private async void LibraryClicked(object sender, RoutedEventArgs e) => await NavigateAsync(new Route(Page.Library));

    private async void SearchPageClicked(object sender, RoutedEventArgs e)
    {
        await NavigateAsync(new Route(Page.Search));
        SearchInput.Focus();
        SearchInput.SelectAll();
    }

    private async void SearchClicked(object sender, RoutedEventArgs e) => await SearchAsync();

    private async void SearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await SearchAsync();
        }
    }

    private Task SearchAsync()
    {
        var query = SearchInput.Text.Trim();
        if (query.Length >= 2)
            return NavigateAsync(new Route(Page.Search, Query: query));
        ShowStatus("Search needs at least two characters.", error: true);
        return Task.CompletedTask;
    }

    private async void BackClicked(object sender, RoutedEventArgs e)
    {
        if (!back.TryPop(out var previous))
            return;
        forward.Push(route);
        await NavigateAsync(previous, remember: false);
    }

    private async void ForwardClicked(object sender, RoutedEventArgs e)
    {
        if (!forward.TryPop(out var next))
            return;
        back.Push(route);
        await NavigateAsync(next, remember: false);
    }

    private Task RefreshPageAsync() => NavigateAsync(route, remember: false);

    private async Task NavigateAsync(Route target, bool remember = true)
    {
        if (api is not { } current || session is null)
            return;
        if (remember && target != route)
        {
            back.Push(route);
            forward.Clear();
        }
        route = target;
        pageLoad?.Cancel();
        pageLoad?.Dispose();
        pageLoad = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        var token = pageLoad.Token;
        currentPlaylist = null;
        currentCatalog = null;
        if (target.Page == Page.Search)
            SearchInput.Text = target.Query;
        UpdateNavigation();
        ShowStatus("");
        SetCards(null, []);
        ShowTracks("", [], "");
        SetActions(false, false, false);
        ShowHeader("", "Loading…", "");
        try
        {
            switch (target.Page)
            {
                case Page.Home:
                    await LoadHomeAsync(current, token);
                    break;
                case Page.Library:
                    var library = await current.GetAsync<SongResponse>("/songs", token);
                    token.ThrowIfCancellationRequested();
                    songs = library.Songs.Select(track => track.AsLibrarySong()).ToArray();
                    ShowHeader("YOUR LIBRARY", "Saved tracks", $"{songs.Length} tracks in your server library");
                    ShowTracks("Tracks", songs, "Tracks you play or save through NovaStream appear here.");
                    SetActions(songs.Length > 0, false, false);
                    break;
                case Page.Search:
                    await LoadSearchAsync(current, target.Query, token);
                    break;
                case Page.Playlist:
                    await LoadPlaylistAsync(current, target.PlaylistId, token);
                    break;
                case Page.Artist:
                case Page.Album:
                    await LoadCatalogAsync(current, target, token);
                    break;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (IsExpected(error) && !token.IsCancellationRequested)
        {
            if (PageTitle.Text == "Loading…")
                ShowHeader("", "Couldn’t load this page", "Press Ctrl+R to try again.");
            if (visibleTracks.Length == 0)
                EmptyMessage.Text = "";
            ShowStatus(ErrorMessage(error), error: true);
        }
        catch (Exception error) when (token.IsCancellationRequested && IsExpected(error)) { }
    }

    private void UpdateNavigation()
    {
        BackNav.IsEnabled = back.Count > 0;
        ForwardNav.IsEnabled = forward.Count > 0;
        SetNavSelection(HomeNav, route.Page == Page.Home);
        SetNavSelection(SearchNav, route.Page == Page.Search);
        SetNavSelection(LibraryNav, route.Page == Page.Library);
        SyncSidebar();
    }

    private static void SetNavSelection(Button element, bool active)
    {
        if (active)
            element.SetResourceReference(BackgroundProperty, "InputBrush");
        else
            element.ClearValue(BackgroundProperty);
    }

    private async Task LoadHomeAsync(NovaApi current, CancellationToken token)
    {
        var greeting = DateTime.Now.Hour switch { < 12 => "Good morning", < 18 => "Good afternoon", _ => "Good evening" };
        ShowHeader(greeting, "Made for listening", $"Welcome, {listener?.Username}");
        var recent = songs.Where(track => track.PlayableId.HasValue).Take(8)
            .Select(track => new Card(track.Name, track.Artist, track.Art, Track: track)).ToArray();
        var collections = playlists.Take(8).Select(item => new Card(item.Name, item.Summary, item.CoverUrl,
            new Route(Page.Playlist, PlaylistId: item.Id))).ToArray();
        SetCards("Recent tracks", recent, "Your playlists", collections);
        ShowTracks("Discover something new", [], "Finding recommendations…");
        var picks = await current.GetAsync<RecommendationsResponse>("/search/recommendations", token);
        token.ThrowIfCancellationRequested();
        ShowTracks("Discover something new", picks.Results, "Play tracks or add them to a playlist to get recommendations.");
    }

    private async Task LoadSearchAsync(NovaApi current, string query, CancellationToken token)
    {
        ShowHeader("BROWSE", "Find your next favorite", "Search tracks, artists, and albums.");
        if (query.Length == 0)
        {
            ShowTracks("", [], "Enter a track, artist, or album in the search box above.");
            return;
        }
        ShowTracks("Tracks", [], "Searching…");
        var results = await current.GetAsync<SearchResponse>($"/search?include=catalog&q={Uri.EscapeDataString(query)}", token);
        token.ThrowIfCancellationRequested();
        ShowHeader("SEARCH", query, string.Join(" · ", CountLabel(results.Results.Length, "track"),
            CountLabel(results.Artists?.Length ?? 0, "artist"), CountLabel(results.Albums?.Length ?? 0, "album")));
        SetCards("Artists", CatalogCards(results.Artists, Page.Artist), "Albums", CatalogCards(results.Albums, Page.Album));
        ShowTracks("Tracks", results.Results, "No tracks matched your search.");
        if (results.Unavailable is { Length: > 0 })
            ShowStatus($"Temporarily unavailable · {string.Join(", ", results.Unavailable)}", error: true);
    }

    private static string CountLabel(int count, string label) => $"{count} {label}{(count == 1 ? "" : "s")}";

    private async Task LoadPlaylistAsync(NovaApi current, long playlistId, CancellationToken token)
    {
        var detail = await current.GetAsync<PlaylistResponse>($"/playlists/{playlistId}", token);
        token.ThrowIfCancellationRequested();
        currentPlaylist = detail.Playlist;
        var tracks = detail.Tracks ?? [];
        var art = detail.Playlist.CoverUrl ?? tracks.FirstOrDefault()?.Art;
        var description = string.IsNullOrWhiteSpace(detail.Playlist.Description) ? $"{tracks.Length} tracks" : detail.Playlist.Description;
        ShowHeader("PLAYLIST", detail.Playlist.Name, description, art, showCover: true);
        ShowTracks("Tracks", tracks, "This playlist is empty. Use Search to find a track to add.");
        SetActions(tracks.Length > 0, !detail.Playlist.IsFavorites, false);
    }

    private async Task LoadCatalogAsync(NovaApi current, Route target, CancellationToken token)
    {
        var artist = target.Page == Page.Artist;
        var kind = artist ? "artists" : "albums";
        var detail = await current.GetAsync<CatalogItem>(
            $"/search/{kind}/{Uri.EscapeDataString(target.Source)}/{Uri.EscapeDataString(target.CatalogId)}", token);
        token.ThrowIfCancellationRequested();
        currentCatalog = detail;
        var tracks = detail.Tracks ?? [];
        var description = artist ? detail.Genre ?? "Popular tracks and releases"
            : string.Join(" · ", new[] { detail.Artist, $"{tracks.Length} tracks" }.Where(value => !string.IsNullOrWhiteSpace(value)));
        ShowHeader(artist ? "ARTIST" : "ALBUM", detail.Name, description, detail.ImageUrl, showCover: true);
        if (artist)
            SetCards("Albums", CatalogCards(detail.Albums, Page.Album));
        else if (detail.ArtistId.ValueKind is System.Text.Json.JsonValueKind.Number or System.Text.Json.JsonValueKind.String)
            SetCards("Artist", [new Card(detail.Artist ?? "Artist", null, null, new Route(Page.Artist, Source: detail.Source, CatalogId: detail.ArtistId.ToString()))]);
        ShowTracks(artist ? "Popular tracks" : "Tracks", tracks, "No tracks are available.");
        SetActions(tracks.Length > 0, false, !artist && tracks.Length > 0);
        SaveAlbumButton.Content = detail.Incomplete ? "Save available tracks" : "Save album";
        if (detail.Incomplete)
            ShowStatus($"The catalog has {tracks.Length} of this album’s {detail.TrackCount} tracks.");
    }

    private static Card[] CatalogCards(CatalogItem[]? items, Page page) => (items ?? [])
        .Where(item => item.Id.ValueKind is System.Text.Json.JsonValueKind.Number or System.Text.Json.JsonValueKind.String)
        .Select(item => new Card(item.Name, item.Artist ?? item.Genre, item.ImageUrl,
            new Route(page, Source: item.Source, CatalogId: item.Id.ToString()))).ToArray();

    private void ShowHeader(string kind, string title, string? description, string? art = null, bool showCover = false)
    {
        PageKind.Text = kind;
        PageKind.Visibility = kind.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = title;
        PageDescription.Text = description ?? "";
        PageDescription.Visibility = string.IsNullOrWhiteSpace(description) ? Visibility.Collapsed : Visibility.Visible;
        HeroArt.SourcePath = art;
        HeroArt.Visibility = showCover ? Visibility.Visible : Visibility.Collapsed;
        if (!settings.ReduceMotion)
            PageTitle.BeginAnimation(OpacityProperty, new DoubleAnimation(.72, 1, TimeSpan.FromMilliseconds(160)));
    }

    private void ShowTracks(string heading, Track[] tracks, string empty)
    {
        visibleTracks = tracks;
        TrackList.ItemsSource = tracks;
        TrackHeading.Text = heading;
        TrackHeading.Visibility = heading.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyMessage.Text = empty;
        EmptyMessage.Visibility = tracks.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetCards(string? firstTitle, Card[] first, string? secondTitle = null, Card[]? second = null)
    {
        if (first.Length == 0 && second is { Length: > 0 })
            (firstTitle, first, secondTitle, second) = (secondTitle, second, null, null);
        FeaturedCards.ItemsSource = first;
        FeaturedCards.ItemTemplate = (DataTemplate)FindResource(firstTitle == "Your playlists" ? "LargeMusicCard" : "MusicCard");
        CardHeading.Text = firstTitle ?? "";
        CardArea.Visibility = first.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        SecondCards.ItemsSource = second;
        SecondCards.ItemTemplate = (DataTemplate)FindResource(secondTitle == "Your playlists" ? "LargeMusicCard" : "MusicCard");
        SecondCardHeading.Text = secondTitle ?? "";
        SecondCardHeading.Visibility = SecondCardScroll.Visibility = second is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetActions(bool play, bool edit, bool album)
    {
        PageActions.Visibility = play || edit || album ? Visibility.Visible : Visibility.Collapsed;
        PlayPageButton.Visibility = ShufflePageButton.Visibility = play ? Visibility.Visible : Visibility.Collapsed;
        EditPlaylistButton.Visibility = edit ? Visibility.Visible : Visibility.Collapsed;
        SaveAlbumButton.Visibility = album ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void CardClicked(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is not Card card)
            return;
        if (card.Target is { } target)
            await NavigateAsync(target);
        else if (card.Track is { } track)
            await StartQueueAsync([track]);
    }

    private async void SidebarSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!updatingSidebar && PlaylistList.SelectedItem is Playlist item)
            await NavigateAsync(new Route(Page.Playlist, PlaylistId: item.Id));
    }

    private void PlaylistMenuClicked(object sender, RoutedEventArgs e) => OpenMenu((Button)sender,
        ("Create playlist", CreatePlaylistAsync), ("Import Spotify playlist", ImportSpotifyAsync));

    private void PlaylistActionsClicked(object sender, RoutedEventArgs e) => OpenMenu((Button)sender,
        ("Edit name and description", EditPlaylistAsync), ("Upload cover image", UploadCoverAsync), ("Delete playlist", DeletePlaylistAsync));

    private async Task CreatePlaylistAsync()
    {
        if (api is not { } current || session is null)
            return;
        var input = EditorDialog.Ask(this, "Create playlist", "Create", ("Name", "", 60));
        if (input is null)
            return;
        var token = session.Token;
        var reply = await current.SendAsync<PlaylistResponse>(HttpMethod.Post, "/playlists", new { name = input[0] }, token);
        await LoadPlaylistsAsync(current, token);
        await NavigateAsync(new Route(Page.Playlist, PlaylistId: reply.Playlist.Id));
    }

    private async Task ImportSpotifyAsync()
    {
        if (api is not { } current || session is null)
            return;
        var input = EditorDialog.Ask(this, "Import Spotify playlist", "Import", ("Public Spotify playlist link", "", 1000));
        if (input is null)
            return;
        var token = session.Token;
        ShowStatus("Importing playlist…");
        var reply = await current.SendAsync<PlaylistResponse>(HttpMethod.Post, "/playlists/import/spotify", new { url = input[0] }, token);
        await LoadPlaylistsAsync(current, token);
        await NavigateAsync(new Route(Page.Playlist, PlaylistId: reply.Playlist.Id));
    }

    private async void SaveAlbumClicked(object sender, RoutedEventArgs e) => await RunActionAsync(async () =>
    {
        if (api is not { } current || session is null || currentCatalog is not { } album)
            return;
        var token = session.Token;
        var result = await current.SendAsync<PlaylistResponse>(HttpMethod.Post, "/playlists/import/album",
            new { album.Source, album.Id, availableTracksOnly = album.Incomplete }, token);
        await LoadPlaylistsAsync(current, token);
        await NavigateAsync(new Route(Page.Playlist, PlaylistId: result.Playlist.Id));
    });

    private async Task EditPlaylistAsync()
    {
        if (api is not { } current || session is null || currentPlaylist is not { IsFavorites: false } item)
            return;
        var input = EditorDialog.Ask(this, "Edit playlist", "Save", ("Name", item.Name, 60), ("Description", item.Description ?? "", 300));
        if (input is null)
            return;
        var token = session.Token;
        await current.SendAsync(HttpMethod.Patch, $"/playlists/{item.Id}", new { name = input[0], description = input[1] }, token);
        await LoadPlaylistsAsync(current, token);
        if (route.PlaylistId == item.Id)
            await RefreshPageAsync();
    }

    private async Task UploadCoverAsync()
    {
        if (api is not { } current || session is null || currentPlaylist is not { IsFavorites: false } item)
            return;
        var dialog = new OpenFileDialog { Filter = "Cover images|*.jpg;*.jpeg;*.png;*.webp" };
        if (dialog.ShowDialog(this) != true)
            return;
        var token = session.Token;
        using var image = File.OpenRead(dialog.FileName);
        if (image.Length is < 1 or > 5 * 1024 * 1024)
            throw new InvalidOperationException("Choose an image up to 5 MB.");
        var mediaType = await ReadCoverTypeAsync(image, token);
        using var content = new StreamContent(image);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        await current.SendAsync(HttpMethod.Put, $"/playlists/{item.Id}/cover", content, token);
        await LoadPlaylistsAsync(current, token);
        if (route.PlaylistId == item.Id)
            await RefreshPageAsync();
    }

    private static async Task<string> ReadCoverTypeAsync(Stream image, CancellationToken token)
    {
        var bytes = new byte[12];
        var length = await image.ReadAtLeastAsync(bytes, bytes.Length, false, token);
        image.Position = 0;
        if (length >= 3 && bytes.AsSpan(0, 3).SequenceEqual(new byte[] { 0xff, 0xd8, 0xff }))
            return "image/jpeg";
        if (length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }))
            return "image/png";
        if (length == 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8))
            return "image/webp";
        throw new InvalidOperationException("Choose a valid JPEG, PNG, or WebP image.");
    }

    private async Task DeletePlaylistAsync()
    {
        if (api is not { } current || session is null || currentPlaylist is not { IsFavorites: false } item ||
            MessageBox.Show(this, $"Delete “{item.Name}” from your library?", "Delete playlist", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        var token = session.Token;
        await current.SendAsync(HttpMethod.Delete, $"/playlists/{item.Id}", null, token);
        await LoadPlaylistsAsync(current, token);
        await NavigateAsync(new Route(Page.Home));
    }

    private void TrackMenuClicked(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        if (button.DataContext is not Track track)
            return;
        List<(string, Func<Task>)> actions =
        [
            ("Play", () => PlayTrackAsync(track)),
            ("Add to queue", () => { AddToQueue(track); return Task.CompletedTask; }),
            (favorites.ContainsKey(track.Key) ? "Remove from Favorites" : "Add to Favorites", () => ToggleFavoriteAsync(track)),
            ("Add to playlist…", () => AddTrackToPlaylistAsync(track))
        ];
        if (!track.PlayableId.HasValue)
            actions.Add(("Save to server library", () => SaveTrackAsync(track)));
        if (route.Page == Page.Playlist && currentPlaylist is { IsFavorites: false } item && track.Id > 0)
            actions.Add(("Remove from this playlist", () => RemoveFromPlaylistAsync(item, track)));
        OpenMenu(button, actions.ToArray());
    }

    private async Task SaveTrackAsync(Track track)
    {
        if (api is not { } current || session is null)
            return;
        var token = session.Token;
        var saved = await current.PrepareTrackAsync(track, new Progress<string>(message =>
        {
            if (!token.IsCancellationRequested)
                ShowStatus($"{track.Name} · {message}");
        }), token);
        token.ThrowIfCancellationRequested();
        RememberPrepared(saved);
        if (route.Page is Page.Library or Page.Playlist)
            await RefreshPageAsync();
        ShowStatus($"Saved “{saved.Name}” to your library.");
    }

    private async Task AddTrackToPlaylistAsync(Track track)
    {
        if (api is not { } current || session is null)
            return;
        var token = session.Token;
        var target = EditorDialog.PickPlaylist(this, playlists);
        if (target is null)
            return;
        if (target.Id == 0)
        {
            var input = EditorDialog.Ask(this, "Create playlist", "Create", ("Name", "", 60));
            if (input is null)
                return;
            var reply = await current.SendAsync<PlaylistResponse>(HttpMethod.Post, "/playlists", new { name = input[0] }, token);
            target = reply.Playlist;
        }
        await current.SendAsync(HttpMethod.Post, $"/playlists/{target.Id}/tracks", track.ServerData(), token);
        await LoadPlaylistsAsync(current, token);
        if (currentPlaylist?.Id == target.Id)
            await RefreshPageAsync();
        ShowStatus($"Added to {target.Name}.");
    }

    private async Task RemoveFromPlaylistAsync(Playlist playlist, Track track)
    {
        if (api is not { } current || session is null)
            return;
        var token = session.Token;
        await current.SendAsync(HttpMethod.Delete, $"/playlists/{playlist.Id}/tracks/{track.Id}", null, token);
        await LoadPlaylistsAsync(current, token);
        if (currentPlaylist?.Id == playlist.Id)
            await RefreshPageAsync();
    }

    private async Task ToggleFavoriteAsync(Track track)
    {
        if (api is not { } current || session is null || playlists.FirstOrDefault(item => item.IsFavorites) is not { } playlist ||
            !favoriteChanges.Add(track.Key))
            return;
        try
        {
            var token = session.Token;
            if (favorites.TryGetValue(track.Key, out var existing))
                await current.SendAsync(HttpMethod.Delete, $"/playlists/{playlist.Id}/tracks/{existing.Id}", null, token);
            else
                await current.SendAsync(HttpMethod.Post, $"/playlists/{playlist.Id}/tracks", track.ServerData(), token);
            await LoadPlaylistsAsync(current, token);
            if (currentPlaylist?.Id == playlist.Id)
                await RefreshPageAsync();
        }
        finally
        {
            favoriteChanges.Remove(track.Key);
        }
    }

    private void ResetLibrary()
    {
        pageLoad?.Cancel();
        pageLoad?.Dispose();
        pageLoad = null;
        route = new Route(Page.Home);
        back.Clear();
        forward.Clear();
        favorites.Clear();
        favoriteChanges.Clear();
        playlists = [];
        songs = [];
        currentPlaylist = null;
        currentCatalog = null;
        SetCards(null, []);
        ShowTracks("", [], "");
        ShowStatus("");
        SearchInput.Clear();
        UpdateNavigation();
    }
}
