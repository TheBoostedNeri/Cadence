using Cadence.Core.Config;
using Cadence.Core.Text;

namespace Cadence.Core.Models;

/// <summary>Which recording a YouTube video carries, best for synced lyrics first.</summary>
public enum VideoKind
{
    /// <summary>Topic and other audio uploads: the album recording LRCLIB's lyrics are timed against.</summary>
    Audio,
    /// <summary>Lyric videos, live versions and anything else the title doesn't call a music video.</summary>
    Other,
    MusicVideo,
}

/// <summary>A song. A YouTube video, or a song from Apple's catalog (an album, artist page or genre
/// chart) waiting for its YouTube video, which the player finds when it comes up to play.</summary>
public sealed record Track(
    /// <summary>The YouTube video ID, or Apple's catalog ID while <see cref="NeedsYouTubeMatch"/>.</summary>
    string Id,
    string Title,
    string Artist,
    /// <summary>Small artwork; for YouTube a 16:9 thumbnail without letterboxing, suitable for cropping.</summary>
    string? ArtworkUrl,
    string? LargeArtworkUrl,
    /// <summary>In seconds; null for live streams.</summary>
    double? Duration,
    /// <summary>The album it's on, for catalog songs and auto-generated YouTube videos.</summary>
    string? AlbumTitle = null,
    VideoKind? Kind = null,
    int? ReleaseYear = null,
    /// <summary>The Apple catalog song this plays for, for songs picked from Apple's catalog.</summary>
    string? AppleCatalogId = null,
    /// <summary>A catalog song waiting for its YouTube video. Until then <see cref="Id"/> is Apple's catalog ID.</summary>
    bool NeedsYouTubeMatch = false)
{
    /// <summary>Whether this is a song's music video rather than its audio, for Now Playing's Song
    /// and Video switch. Songs saved before Cadence recorded it go by their title.</summary>
    public bool IsMusicVideo =>
        (Kind ?? (VideoTitle.IsMusicVideo(Title) ? VideoKind.MusicVideo : VideoKind.Other)) == VideoKind.MusicVideo;

    /// <summary>Music videos show their video in Now Playing; songs show their artwork, played from
    /// the player's hidden spot.</summary>
    public bool ShowsVideo => !NeedsYouTubeMatch && IsMusicVideo;

    /// <summary>Songs with their video can switch between their audio and their music video.</summary>
    public bool HasOtherVersions => !NeedsYouTubeMatch;

    /// <summary>The song on YouTube: the video, or a search for it before it has one.</summary>
    public string ExternalUrl => NeedsYouTubeMatch
        ? $"{GoogleEndpoint.Results}?search_query={Uri.EscapeDataString($"{Artist} {Title}")}"
        : $"{GoogleEndpoint.Watch}?v={Uri.EscapeDataString(Id)}";

    /// <summary>"Album · 2013", like the lines under Apple Music's top songs.</summary>
    public string? AlbumAndYear
    {
        get
        {
            var parts = new[] { AlbumTitle, ReleaseYear?.ToString() }.Where(part => !string.IsNullOrEmpty(part));
            var text = string.Join(" · ", parts);
            return text.Length > 0 ? text : null;
        }
    }

    /// <summary>"4:13", or an empty string for a live stream.</summary>
    public string DurationText => Duration is { } seconds ? TimeFormatting.Format(seconds) : "";

    /// <summary>This catalog song, now playing as the YouTube video found for it.</summary>
    public Track Matched(string videoId) => this with { Id = videoId, NeedsYouTubeMatch = false };

    /// <summary>The same song, whichever form it's in: catalog songs match once they have their video.</summary>
    public bool IsSameSong(Track? other) => other is not null &&
        (Id == other.Id || (AppleCatalogId is not null && AppleCatalogId == other.AppleCatalogId));

    /// <summary>What a screen reader says for the song in a list: WinUI names a list's items by
    /// their ToString().</summary>
    public override string ToString() =>
        DurationText.Length > 0 ? $"{Title}, {Artist}, {DurationText}" : $"{Title}, {Artist}";
}

/// <summary>An album from Apple's catalog. YouTube's API has no albums, so they come from there.</summary>
public sealed record Album(
    string Id,
    string Title,
    string Artist,
    string? ArtworkUrl,
    string? LargeArtworkUrl,
    int? ReleaseYear,
    /// <summary>Catalog songs in album order.</summary>
    IReadOnlyList<Track> Tracks);

/// <summary>An artist from Apple's catalog, with their songs and releases.</summary>
public sealed record Artist(
    string Id,
    string Name,
    string? Genre,
    /// <summary>Most popular first, as Apple ranks them, with one copy of each song.</summary>
    IReadOnlyList<Track> Tracks,
    /// <summary>The artist's own albums, newest first.</summary>
    IReadOnlyList<AlbumSummary> Albums,
    /// <summary>Singles and EPs, newest first.</summary>
    IReadOnlyList<AlbumSummary> Singles,
    /// <summary>Other artists' releases they're featured on.</summary>
    IReadOnlyList<AlbumSummary> AppearsOn)
{
    public AlbumSummary? LatestRelease => Albums.Concat(Singles).MaxBy(release => release.ReleaseDate ?? "");
}

/// <summary>An album, single or EP listed on an artist's page.</summary>
public sealed record AlbumSummary(
    string Id,
    string Title,
    string? ArtworkUrl,
    string? LargeArtworkUrl,
    /// <summary>ISO 8601, so plain string comparison sorts by date.</summary>
    string? ReleaseDate,
    int? TrackCount,
    bool IsSingle)
{
    public int? ReleaseYear => ReleaseDate is { Length: >= 4 } date && int.TryParse(date[..4], out var year) ? year : null;

    public override string ToString() => ReleaseYear is { } year ? $"{Title}, {year}" : Title;
}

public enum PlaylistPrivacy
{
    Private,
    Unlisted,
    Public,
}

public static class PlaylistPrivacyText
{
    public static string ApiValue(this PlaylistPrivacy privacy) => privacy.ToString().ToLowerInvariant();

    public static string Explanation(this PlaylistPrivacy privacy) => privacy switch
    {
        PlaylistPrivacy.Private => "Only you can see this playlist.",
        PlaylistPrivacy.Unlisted => "Anyone with the link can see this playlist.",
        _ => "Anyone can search for and see this playlist.",
    };

    public static PlaylistPrivacy FromApiValue(string? value) =>
        Enum.GetValues<PlaylistPrivacy>().FirstOrDefault(privacy => privacy.ApiValue() == value, PlaylistPrivacy.Private);
}

public sealed record Playlist(
    string Id,
    string Title,
    string Summary,
    string? ArtworkUrl,
    string? LargeArtworkUrl,
    int ItemCount,
    PlaylistPrivacy Privacy)
{
    public string CountText => Songs.Count(ItemCount);

    public override string ToString() => $"{Title}, {CountText}";
}

/// <summary>A song inside a playlist. <see cref="Id"/> is the playlist item ID, needed to remove it.</summary>
public sealed record PlaylistEntry(string Id, Track Track)
{
    public override string ToString() => Track.ToString();
}

/// <summary>A song the user recently added to one of their playlists.</summary>
public sealed record AddedTrack(Track Track, string AddedAt);

/// <summary>A song at a position in the play queue. <see cref="Key"/> stays with the song as Up Next
/// is reordered, and tells copies of the same song apart.</summary>
public sealed record QueueItem(string Key, int Index, Track Track)
{
    public override string ToString() => Track.ToString();
}

public static class Songs
{
    /// <summary>Number of songs, as "1 song" or "12 songs".</summary>
    public static string Count(int count) => count == 1 ? "1 song" : $"{count} songs";
}
