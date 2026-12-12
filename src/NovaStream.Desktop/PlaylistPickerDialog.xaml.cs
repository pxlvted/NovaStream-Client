using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NovaStream.Desktop;

internal sealed record PlaylistChoice(Playlist? Playlist, string NewPlaylistName);

public sealed partial class PlaylistPickerDialog : Window
{
    private readonly Playlist[] allPlaylists;
    private bool creating;

    private PlaylistPickerDialog(Track track, Playlist[] playlists)
    {
        InitializeComponent();
        allPlaylists = playlists;
        TrackName.Text = track.Name;
        TrackArtist.Text = string.IsNullOrWhiteSpace(track.Artist) ? "Unknown artist" : track.Artist;
        TrackDuration.Text = track.Duration;
        TrackCover.SourcePath = track.Art;
        FilterPlaylists();
        Loaded += (_, _) =>
        {
            MainWindow.ApplyCaption(this, DesktopSettings.Load().IsLight);
            SearchInput.Focus();
        };
    }

    internal PlaylistChoice? Choice { get; private set; }

    internal static PlaylistChoice? Pick(Window owner, Track track, Playlist[] playlists)
    {
        var dialog = new PlaylistPickerDialog(track, playlists) { Owner = owner };
        dialog.SetValue(AlbumArt.CacheProperty, owner.GetValue(AlbumArt.CacheProperty));
        return dialog.ShowDialog() == true ? dialog.Choice : null;
    }

    private void FilterPlaylists()
    {
        var selectedId = (PlaylistList.SelectedItem as Playlist)?.Id;
        var query = SearchInput.Text.Trim();
        var visible = query.Length == 0
            ? allPlaylists
            : allPlaylists.Where(item => item.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        PlaylistList.ItemsSource = visible;
        PlaylistList.SelectedItem = visible.FirstOrDefault(item => item.Id == selectedId) ?? visible.FirstOrDefault();
        PlaylistCount.Text = query.Length == 0
            ? $"{visible.Length} {(visible.Length == 1 ? "playlist" : "playlists")}"
            : $"{visible.Length} of {allPlaylists.Length}";
        SearchPlaceholder.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearSearchButton.Visibility = query.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyState.Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = allPlaylists.Length == 0 ? "No playlists yet" : "No matches found";
        EmptyMessage.Text = allPlaylists.Length == 0
            ? "Create your first playlist below and start building your collection."
            : "Try another search or create a new playlist below.";
        UpdateSelectionState();
    }

    private void UpdateSelectionState()
    {
        if (creating)
        {
            var name = NewPlaylistNameInput.Text.Trim();
            var duplicate = name.Length > 0 && allPlaylists.Any(item => item.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
            PrimaryButton.IsEnabled = name.Length > 0 && !duplicate;
            NameCounter.Text = $"{NewPlaylistNameInput.Text.Length} / 60";
            NameHint.Text = duplicate
                ? "A playlist with this name already exists. Try a different name."
                : "You can add a cover and description later.";
            NameHint.SetResourceReference(TextBlock.ForegroundProperty, duplicate ? "ErrorBrush" : "MutedBrush");
            return;
        }

        var selected = PlaylistList.SelectedItem as Playlist;
        PrimaryButton.IsEnabled = selected is not null;
        SelectionHint.Text = selected is null ? "Choose a playlist" : $"Adding to “{selected.Name}”";
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) => FilterPlaylists();

    private void ClearSearch(object sender, RoutedEventArgs e)
    {
        SearchInput.Clear();
        SearchInput.Focus();
    }

    private void SearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down || PlaylistList.Items.Count == 0)
            return;
        e.Handled = true;
        FocusSelectedPlaylist();
    }

    private void FocusSelectedPlaylist()
    {
        PlaylistList.UpdateLayout();
        if (PlaylistList.ItemContainerGenerator.ContainerFromItem(PlaylistList.SelectedItem) is ListBoxItem item)
            item.Focus();
        else
            PlaylistList.Focus();
    }

    private void PlaylistSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelectionState();

    private void PlaylistDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PlaylistList.SelectedItem is not null)
            ConfirmSelection();
    }

    private void PlaylistKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || PlaylistList.SelectedItem is null)
            return;
        e.Handled = true;
        ConfirmSelection();
    }

    private void ShowNewPlaylist(object sender, RoutedEventArgs e)
    {
        creating = true;
        SelectionView.Visibility = Visibility.Collapsed;
        CreateView.Visibility = Visibility.Visible;
        PrimaryButtonText.Text = "Create & add";
        SelectionHint.Text = "A new playlist and a new home for this track";
        KeyboardHint.Text = "Enter to create · Esc to cancel";
        UpdateSelectionState();
        NewPlaylistNameInput.Focus();
        NewPlaylistNameInput.SelectAll();
    }

    private void ShowPlaylistSelection(object sender, RoutedEventArgs e)
    {
        creating = false;
        CreateView.Visibility = Visibility.Collapsed;
        SelectionView.Visibility = Visibility.Visible;
        PrimaryButtonText.Text = "Add to playlist";
        KeyboardHint.Text = "Type to search · Enter to add";
        UpdateSelectionState();
        SearchInput.Focus();
    }

    private void NewPlaylistNameChanged(object sender, TextChangedEventArgs e) => UpdateSelectionState();

    private void Confirm(object sender, RoutedEventArgs e) => ConfirmSelection();

    private void ConfirmSelection()
    {
        if (creating)
        {
            var name = NewPlaylistNameInput.Text.Trim();
            if (name.Length == 0 || allPlaylists.Any(item => item.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)))
                return;
            Choice = new PlaylistChoice(null, name);
        }
        else
        {
            if (PlaylistList.SelectedItem is not Playlist selected)
                return;
            Choice = new PlaylistChoice(selected, "");
        }
        DialogResult = true;
    }
}
