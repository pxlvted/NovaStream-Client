using System.Text.Json;

namespace NovaStream.Desktop;

internal sealed record Listener(long Id, string Username);
internal sealed record AccountResponse(Listener User);
internal sealed record SongResponse(Track[] Songs);
internal sealed record PlaylistsResponse(Playlist[] Playlists);
internal sealed record PlaylistResponse(Playlist Playlist, Track[]? Tracks);
internal sealed record SearchResponse(Track[] Results, CatalogItem[]? Artists, CatalogItem[]? Albums, string[]? Unavailable);
internal sealed record RecommendationsResponse(Track[] Results, string[] BasedOn);
internal sealed record PlaybackResponse(PlaybackState? State);
internal sealed record PlaybackState(Track[] Queue, int QueueIndex, double PositionSeconds);
internal sealed record DownloadJob(long? DownloadId, long SongId, string Status, double Progress, string? Message, Track? Song);

internal sealed record Track
{
    public long Id { get; init; }
    public long? SongId { get; init; }
    public string? Title { get; init; }
    public string? SongName { get; init; }
    public string Artist { get; init; } = "";
    public string? Album { get; init; }
    public string ExternalId { get; init; } = "";
    public string Source { get; init; } = "";
    public string? CoverUrl { get; init; }
    public string? AlbumCoverUrl { get; init; }
    public double? DurationSeconds { get; init; }
    public string? Status { get; init; }
    public string? SongStatus { get; init; }
    public bool Downloaded { get; init; }

    public string Name => Title ?? SongName ?? "Unknown track";
    public string? Art => CoverUrl ?? AlbumCoverUrl;
    public string Key => $"{Source}:{ExternalId}";
    public string State => SongStatus ?? Status ?? "";
    public string Duration => DurationSeconds is { } seconds ? FormatDuration(seconds) : "—";
    public long? PlayableId => Downloaded ? SongId : null;

    internal Track AsLibrarySong() => this with { SongId = Id, Downloaded = State == "completed" };
    internal object ServerData() => new
    {
        songName = Name, Artist, Album, ExternalId, Source, DurationSeconds,
        albumCoverUrl = AlbumCoverUrl ?? (CoverUrl?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true ? CoverUrl : null)
    };

    internal static string FormatDuration(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, int.MaxValue));
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }
}

internal sealed record Playlist
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string? Description { get; init; }
    public string? CoverUrl { get; init; }
    public int TrackCount { get; init; }
    public bool IsFavorites => Name.Trim().Equals("Favorites", StringComparison.OrdinalIgnoreCase);
    public string Summary => TrackCount == 1 ? "1 track" : $"{TrackCount} tracks";
}

internal sealed record CatalogItem
{
    public JsonElement Id { get; init; }
    public string Source { get; init; } = "";
    public string Name { get; init; } = "";
    public string? ImageUrl { get; init; }
    public string? Artist { get; init; }
    public string? Genre { get; init; }
    public string? Description { get; init; }
    public int? TrackCount { get; init; }
    public bool Incomplete { get; init; }
    public Track[]? Tracks { get; init; }
    public CatalogItem[]? Albums { get; init; }
    public JsonElement ArtistId { get; init; }
}
