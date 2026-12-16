namespace Cadence.Core.Config;

// The same limits and policies as the iPhone and Android apps
// (android/shared/.../config/ServiceConstants.kt).

public static class GoogleEndpoint
{
    public const string YouTubeApi = "https://www.googleapis.com/youtube/v3/";
    public const string Authorize = "https://accounts.google.com/o/oauth2/v2/auth";
    public const string Token = "https://oauth2.googleapis.com/token";
    public const string Revoke = "https://oauth2.googleapis.com/revoke";
    public const string IframeApi = "https://www.youtube.com/iframe_api";
    public const string Watch = "https://www.youtube.com/watch";
    public const string Results = "https://www.youtube.com/results";
}

/// <summary>Apple's public, keyless catalog services.</summary>
public static class AppleMusicEndpoint
{
    public const string Search = "https://itunes.apple.com/search";
    public const string Lookup = "https://itunes.apple.com/lookup";
    /// <summary>Append <c>{country}/rss/topsongs/limit={count}/genre={id}/json</c>.</summary>
    public const string GenreCharts = "https://itunes.apple.com/";
}

public static class AppleMusicLimits
{
    /// <summary>Search results checked when finding which album or artist a YouTube song is from.</summary>
    public const int CatalogMatchCandidates = 10;
    /// <summary>The most songs, and releases, Apple's lookup returns for an artist.</summary>
    public const int ArtistSongs = 200;
    public const int ArtistReleases = 200;
    /// <summary>The most songs Apple's genre charts list.</summary>
    public const int GenreChartSize = 100;
    public const int LookupBatchSize = 150;
    /// <summary>Artwork comes as <c>…/100x100bb.jpg</c>; these are the sizes Cadence asks for instead.</summary>
    public const int ArtworkPixels = 300;
    public const int LargeArtworkPixels = 600;
    public const string ArtworkSizeToken = "100x100bb";
}

/// <summary>Links YouTube's API policies require apps to show.</summary>
public static class LegalLink
{
    public const string YouTubeTerms = "https://www.youtube.com/t/terms";
    public const string GooglePrivacy = "https://policies.google.com/privacy";
    public const string ManageAccess = "https://myaccount.google.com/permissions";
    public const string Lrclib = "https://lrclib.net";
}

/// <summary>Finding the YouTube video for a song from Apple's catalog.</summary>
public static class YouTubeMatchPolicy
{
    /// <summary>Search results compared. A search costs 100 quota units however many it returns.</summary>
    public const int Candidates = 5;
    /// <summary>A video this close to the album song's length is likely the album version, in seconds.</summary>
    public const double DurationTolerance = 10.0;
    /// <summary>Results searched for a song's other version, its music video or its audio.</summary>
    public const int VersionCandidates = 10;
}

public static class RecentsPolicy
{
    public const int MaxEntries = 200;
}

public static class YouTubeApiLimits
{
    public const int PageSize = 25;
    public const int MaxPageSize = 50;
    public const int MaxPages = 4;
    /// <summary>YouTube's "Music" video category.</summary>
    public const string MusicCategoryId = "10";
    public const int MaxPlaylistTitleLength = 150;
    /// <summary>Subscribed channels checked for new uploads; each costs one quota unit.</summary>
    public const int SubscriptionChannelLimit = 15;
    public const int UploadsPerChannel = 3;
    public const int NewUploadsLimit = 20;
    /// <summary>Playlists scanned for Recently Added; each costs 1 quota unit per 50 songs read.</summary>
    public const int RecentlyAddedPlaylistLimit = 10;
    /// <summary>One page of video details, so the full Recently Added list still costs a single unit.</summary>
    public const int RecentlyAddedLimit = 50;
}

/// <summary><c>onError</c> codes from the YouTube IFrame Player API.</summary>
public static class YouTubePlayerErrorCode
{
    public const int InvalidParameter = 2;
    public const int NotFound = 100;
    public const int EmbeddingNotAllowed = 101;
    public const int EmbeddingNotAllowedAlternate = 150;
    public const int MissingClientIdentity = 153;
}

public static class SearchPolicy
{
    /// <summary>Live search waits this long after the last keystroke, so a query costs one
    /// YouTube search (100 quota units) per pause in typing rather than one per character.</summary>
    public static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(500);
    public const int MinimumQueryLength = 2;
}

public static class PlaybackPolicy
{
    /// <summary>"Previous" restarts the current song when played past this point, in seconds.</summary>
    public const double RestartThreshold = 3.0;
    /// <summary>How often the player reports its position, in seconds.</summary>
    public const double ProgressInterval = 0.25;
    /// <summary>A position report this close to a seek target means the seek has landed, in seconds.</summary>
    public const double SeekTolerance = 2.0;
    /// <summary>Give up waiting for a seek to land after this long and trust the player again.</summary>
    public static readonly TimeSpan SeekSettleTimeout = TimeSpan.FromMilliseconds(1_200);
    public const int UpNextPreviewLimit = 20;
    /// <summary>Songs Autoplay adds at a time.</summary>
    public const int AutoplayBatchSize = 10;
    /// <summary>Autoplay plays this many similar songs by other artists for each one by the same artist.</summary>
    public const int AutoplaySimilarPerArtistSong = 2;
    /// <summary>Autoplay finds more once fewer than this many of its songs are still to play.</summary>
    public const int AutoplayRefillThreshold = 3;
    /// <summary>Autoplay songs Up Next lists.</summary>
    public const int AutoplayPreviewLimit = 10;
}

public static class DownloadPolicy
{
    /// <summary>YouTube slows long single requests to playback speed, so audio is fetched in ranges.</summary>
    public const long ChunkBytes = 10L * 1024 * 1024;
    /// <summary>The folder in the app's files that holds downloaded songs.</summary>
    public const string Directory = "Downloads";
    public const string ListFile = "downloads.json";
    public const string ArtworkExtension = "jpg";
    public const string PartialExtension = "part";
    /// <summary>YouTube serves audio to browsers; a plain client is refused more often.</summary>
    public const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:140.0) Gecko/20100101 Firefox/140.0";
}

public static class LyricsEndpoint
{
    public const string Search = "https://lrclib.net/api/search";
}

public static class LyricsPolicy
{
    /// <summary>Ignore lyrics recorded for a version this much longer or shorter than the video, in
    /// seconds (music videos often add intros, so this is generous).</summary>
    public const double MaxDurationMismatch = 90.0;
    public const double OffsetStep = 0.5;
    /// <summary>Highlight each line this much before its timestamp, as Apple Music does.</summary>
    public const double HighlightLead = 0.35;
    /// <summary>Slowest the estimated word sweep may go, so pauses before the next line don't drag it out.</summary>
    public const double MaxSecondsPerCharacter = 0.12;
    /// <summary>Typical singing pace, used for the last line, which has no next line to end at.</summary>
    public const double FallbackSecondsPerCharacter = 0.07;
    public const double MinimumSweepDuration = 0.5;
    public const double OffsetPrecision = 0.1;
}

public static class GoogleScope
{
    /// <summary>View and manage the user's YouTube account; needed to create and edit playlists.</summary>
    public const string YouTube = "https://www.googleapis.com/auth/youtube";
}

public static class OAuthPolicy
{
    /// <summary>Refresh access tokens this long before Google says they expire.</summary>
    public static readonly TimeSpan ExpiryLeeway = TimeSpan.FromMinutes(1);
    /// <summary>The browser can't tell the app it was closed, so a sign-in left alone gives up.</summary>
    public static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(5);
}

public static class NetworkPolicy
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
}
