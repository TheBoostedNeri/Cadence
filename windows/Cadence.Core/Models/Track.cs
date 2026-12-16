using Cadence.Core.Config;
using Cadence.Core.Text;

namespace Cadence.Core.Models;

/// <summary>Which recording a YouTube video carries, best for synced lyrics first.</summary>
public enum VideoKind
{
    /// <summary>Topic and other audio uploads: the album recording.</summary>
    Audio,
    /// <summary>Lyric videos, live versions and anything else the title doesn't call a music video.</summary>
    Other,
    MusicVideo,
}

/// <summary>A song: a YouTube video.</summary>
public sealed record Track(
    /// <summary>The YouTube video ID.</summary>
    string Id,
    string Title,
    string Artist,
    /// <summary>Small artwork: a 16:9 thumbnail without letterboxing, suitable for cropping.</summary>
    string? ArtworkUrl,
    string? LargeArtworkUrl,
    /// <summary>In seconds; null for live streams.</summary>
    double? Duration,
    /// <summary>The album it's on, for auto-generated YouTube videos.</summary>
    string? AlbumTitle = null,
    VideoKind? Kind = null)
{
    /// <summary>Whether this is a song's music video rather than its audio. Songs saved before
    /// the kind was recorded go by their title.</summary>
    public bool IsMusicVideo =>
        (Kind ?? (VideoTitle.IsMusicVideo(Title) ? VideoKind.MusicVideo : VideoKind.Other)) == VideoKind.MusicVideo;

    /// <summary>Music videos show their video in Now Playing; songs show their artwork.</summary>
    public bool ShowsVideo => IsMusicVideo;

    /// <summary>The song on YouTube.</summary>
    public string ExternalUrl => $"{GoogleEndpoint.Watch}?v={Uri.EscapeDataString(Id)}";

    /// <summary>"4:13", or an empty string for a live stream.</summary>
    public string DurationText => Duration is { } seconds ? TimeFormatting.Format(seconds) : "";

    /// <summary>What a screen reader says for the song in a list: WinUI names a list's items by
    /// their ToString().</summary>
    public override string ToString() =>
        DurationText.Length > 0 ? $"{Title}, {Artist}, {DurationText}" : $"{Title}, {Artist}";
}
