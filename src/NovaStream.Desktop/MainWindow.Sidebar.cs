using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using System.Windows;

namespace NovaStream.Desktop;

public partial class MainWindow
{
    private static readonly HttpClient lyricsClient = new() { Timeout = TimeSpan.FromSeconds(10) };
    private CancellationTokenSource? lyricsRequest;
    private string? lyricsTrackKey;

    private sealed record LyricsResult(string? TrackName, string? ArtistName, double Duration,
        string? PlainLyrics, string? SyncedLyrics, bool Instrumental);

    private void UpdateSidebarLyrics()
    {
        if (!QueuePanel.IsVisible || SidebarLyricsSection.Visibility != Visibility.Visible || CurrentTrack is not { } track)
        {
            lyricsRequest?.Cancel();
            lyricsTrackKey = null;
            SidebarLyricsText.Text = CurrentTrack is null ? "Play a track to see lyrics." : "";
            return;
        }

        var key = $"{track.Key}|{track.Name}|{track.Artist}";
        if (lyricsTrackKey == key)
            return;

        lyricsRequest?.Cancel();
        lyricsRequest?.Dispose();
        lyricsRequest = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        lyricsTrackKey = key;
        SidebarLyricsText.Text = "Finding lyrics…";
        _ = LoadLyricsAsync(track, lyricsRequest.Token);
    }

    private async Task LoadLyricsAsync(Track track, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(track.Artist) || string.IsNullOrWhiteSpace(track.Name))
        {
            SidebarLyricsText.Text = "Lyrics unavailable for this track.";
            return;
        }

        var url = "https://lrclib.net/api/get?track_name=" + Uri.EscapeDataString(track.Name)
            + "&artist_name=" + Uri.EscapeDataString(track.Artist);
        if (!string.IsNullOrWhiteSpace(track.Album))
            url += "&album_name=" + Uri.EscapeDataString(track.Album);
        if (track.DurationSeconds is > 0)
            url += "&duration=" + Math.Round(track.DurationSeconds.Value).ToString(System.Globalization.CultureInfo.InvariantCulture);

        try
        {
            LyricsResult? lyrics;
            try
            {
                lyrics = await lyricsClient.GetFromJsonAsync<LyricsResult>(url, token);
            }
            catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound)
            {
                var searchUrl = "https://lrclib.net/api/search?track_name=" + Uri.EscapeDataString(track.Name)
                    + "&artist_name=" + Uri.EscapeDataString(track.Artist);
                var matches = await lyricsClient.GetFromJsonAsync<LyricsResult[]>(searchUrl, token);
                lyrics = matches?.FirstOrDefault(match =>
                    string.Equals(match.TrackName, track.Name, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(match.ArtistName, track.Artist, StringComparison.OrdinalIgnoreCase) &&
                    (!(track.DurationSeconds > 0) || Math.Abs(match.Duration - track.DurationSeconds.Value) <= 8));
            }
            token.ThrowIfCancellationRequested();
            var content = lyrics?.PlainLyrics;
            if (string.IsNullOrWhiteSpace(content) && !string.IsNullOrWhiteSpace(lyrics?.SyncedLyrics))
                content = Regex.Replace(lyrics.SyncedLyrics, @"(?m)^\[[^\]]+\]\s*", "");
            SidebarLyricsText.Text = lyrics?.Instrumental == true ? "Instrumental track."
                : string.IsNullOrWhiteSpace(content) ? "Lyrics unavailable for this track." : content.Trim();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            if (!token.IsCancellationRequested)
                SidebarLyricsText.Text = error is HttpRequestException { StatusCode: HttpStatusCode.NotFound }
                    ? "Lyrics unavailable for this track." : "Could not load lyrics.";
        }
    }
}
