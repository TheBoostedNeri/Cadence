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

public static class YouTubeApiLimits
{
    public const int PageSize = 25;
    public const int MaxPageSize = 50;
    public const int MaxPages = 4;
    /// <summary>YouTube's "Music" video category.</summary>
    public const string MusicCategoryId = "10";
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
