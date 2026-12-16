using System.Text.Json;
using Cadence.Core.Config;

namespace Cadence.Core.Models;

public enum AppErrorKind
{
    MissingApiKey,
    MissingClientId,
    SignInRequired,
    SignInCancelled,
    SessionExpired,
    ChannelRequired,
    AuthorizationFailed,
    InvalidApiKey,
    ApiNotEnabled,
    Offline,
    Network,
    QuotaExceeded,
    Forbidden,
    NotFound,
    Server,
    Decoding,
    Playback,
    LyricsService,
    /// <summary>A song couldn't be saved for offline listening.</summary>
    Download,
}

public enum PlaybackFailure
{
    InvalidVideo,
    Unavailable,
    EmbeddingDisabled,
    PlayerConfiguration,
    PlayerError,
    /// <summary>A catalog song with no YouTube video to play.</summary>
    NoYouTubeMatch,
    /// <summary>A song with no music video to switch to.</summary>
    NoMusicVideo,
    /// <summary>A music video with no audio upload to switch to.</summary>
    NoSongVersion,
}

/// <summary>Every failure the UI can present, with the same copy as the iPhone and Android apps
/// (android/shared/.../model/AppError.kt).</summary>
public sealed class AppError : Exception
{
    public AppErrorKind Kind { get; }
    public PlaybackFailure? Failure { get; }
    public string? Detail { get; }
    /// <summary>The HTTP status for Server and LyricsService errors, or YouTube's player error code.</summary>
    public int? Code { get; }

    public AppError(AppErrorKind kind, string? detail = null, PlaybackFailure? failure = null, int? code = null)
        : base(MessageFor(kind, detail, failure, code))
    {
        Kind = kind;
        Detail = detail;
        Failure = failure;
        Code = code;
    }

    public static AppError Playback(PlaybackFailure failure, int? code = null) => new(AppErrorKind.Playback, failure: failure, code: code);

    public static AppError Server(int statusCode, string? detail = null) => new(AppErrorKind.Server, detail, code: statusCode);

    public static AppError Download(string detail) => new(AppErrorKind.Download, detail);

    /// <summary>Wraps any failure for display. Cancellation passes through so callers can ignore it.</summary>
    public static AppError From(Exception error) => error switch
    {
        OperationCanceledException => throw error,
        AppError appError => appError,
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError } => new AppError(AppErrorKind.Offline),
        HttpRequestException http => new AppError(AppErrorKind.Network, http.Message),
        JsonException => new AppError(AppErrorKind.Decoding),
        IOException io => new AppError(AppErrorKind.Network, io.Message),
        _ => new AppError(AppErrorKind.Network, error.Message),
    };

    /// <summary>Maps IFrame Player API <c>onError</c> codes.</summary>
    public static PlaybackFailure FailureFromYouTubeCode(int code) => code switch
    {
        YouTubePlayerErrorCode.InvalidParameter => PlaybackFailure.InvalidVideo,
        YouTubePlayerErrorCode.NotFound => PlaybackFailure.Unavailable,
        YouTubePlayerErrorCode.EmbeddingNotAllowed or YouTubePlayerErrorCode.EmbeddingNotAllowedAlternate => PlaybackFailure.EmbeddingDisabled,
        YouTubePlayerErrorCode.MissingClientIdentity => PlaybackFailure.PlayerConfiguration,
        _ => PlaybackFailure.PlayerError,
    };

    public bool IsRetryable => Kind switch
    {
        AppErrorKind.Offline or AppErrorKind.Network or AppErrorKind.Server or AppErrorKind.Decoding or AppErrorKind.ApiNotEnabled
            or AppErrorKind.LyricsService or AppErrorKind.AuthorizationFailed or AppErrorKind.Download => true,
        AppErrorKind.Playback => Failure is PlaybackFailure.PlayerConfiguration or PlaybackFailure.PlayerError,
        _ => false,
    };

    /// <summary>Errors the user resolves by connecting a YouTube account.</summary>
    public bool OffersAccountConnection => Kind is AppErrorKind.MissingApiKey or AppErrorKind.SignInRequired or AppErrorKind.SessionExpired;

    public string Title => Kind switch
    {
        AppErrorKind.MissingApiKey => "Connect to Start Listening",
        AppErrorKind.MissingClientId => "Account Connection Not Set Up",
        AppErrorKind.SignInRequired => "Connect Your Account",
        AppErrorKind.SignInCancelled => "Sign-In Cancelled",
        AppErrorKind.SessionExpired => "Session Expired",
        AppErrorKind.ChannelRequired => "YouTube Channel Needed",
        AppErrorKind.AuthorizationFailed => "Couldn't Connect",
        AppErrorKind.InvalidApiKey => "Invalid API Key",
        AppErrorKind.ApiNotEnabled => "YouTube API Not Enabled",
        AppErrorKind.Offline => "You're Offline",
        AppErrorKind.Network => "Connection Problem",
        AppErrorKind.QuotaExceeded => "Daily Limit Reached",
        AppErrorKind.Forbidden => "Access Denied",
        AppErrorKind.NotFound => "Not Found",
        AppErrorKind.Server => "YouTube Error",
        AppErrorKind.Decoding => "Unexpected Response",
        AppErrorKind.Playback => Failure switch
        {
            PlaybackFailure.EmbeddingDisabled => "Can't Play Here",
            PlaybackFailure.Unavailable => "Video Unavailable",
            PlaybackFailure.InvalidVideo => "Can't Play This Video",
            PlaybackFailure.PlayerConfiguration => "Player Setup Problem",
            PlaybackFailure.NoYouTubeMatch => "Not on YouTube",
            PlaybackFailure.NoMusicVideo => "No Music Video",
            PlaybackFailure.NoSongVersion => "No Song Version",
            _ => "Playback Error",
        },
        AppErrorKind.LyricsService => "Lyrics Unavailable",
        AppErrorKind.Download => "Couldn't Download",
        _ => "Something Went Wrong",
    };

    private static string MessageFor(AppErrorKind kind, string? detail, PlaybackFailure? failure, int? code) => kind switch
    {
        AppErrorKind.MissingApiKey => "Connect your YouTube account, or add a YouTube Data API key (YOUTUBE_API_KEY) to Config/Secrets.xcconfig and build the app again.",
        AppErrorKind.MissingClientId => "Add an OAuth client ID to Config/Secrets.xcconfig to connect a YouTube account: GOOGLE_CLIENT_ID, the iOS client, for phones, or DESKTOP_GOOGLE_CLIENT_ID for Windows.",
        AppErrorKind.SignInRequired => "Connect your YouTube account to use your playlists.",
        AppErrorKind.SignInCancelled => "You can connect your account any time from Settings.",
        AppErrorKind.SessionExpired => "Connect your YouTube account again to continue.",
        AppErrorKind.ChannelRequired => "This Google account doesn't have a YouTube channel yet. Create one on YouTube to use playlists.",
        AppErrorKind.AuthorizationFailed => detail ?? "Google didn't connect your account. Try again.",
        AppErrorKind.InvalidApiKey => "YouTube rejected the API key. Check YOUTUBE_API_KEY and its iOS app restriction.",
        AppErrorKind.ApiNotEnabled => "Enable YouTube Data API v3 for your Google Cloud project, then try again.",
        AppErrorKind.Offline => "Check your internet connection and try again.",
        AppErrorKind.Network => detail ?? "The connection failed. Try again.",
        AppErrorKind.QuotaExceeded => "The app has used its YouTube API quota for today. Try again tomorrow.",
        AppErrorKind.Forbidden => detail ?? "YouTube didn't allow this request.",
        AppErrorKind.NotFound => "This item no longer exists on YouTube.",
        AppErrorKind.Server => detail ?? $"YouTube returned an error ({code}). Please try again.",
        AppErrorKind.Decoding => "YouTube sent data this version of the app can't read.",
        AppErrorKind.Playback => failure switch
        {
            PlaybackFailure.EmbeddingDisabled => "The owner of this video doesn't allow it to play outside YouTube.",
            PlaybackFailure.Unavailable => "This video was removed or made private.",
            PlaybackFailure.InvalidVideo => "This video can't be loaded.",
            PlaybackFailure.PlayerConfiguration => "YouTube's player didn't accept this app's identity. Check the app ID and try again.",
            PlaybackFailure.NoYouTubeMatch => "Cadence couldn't find a YouTube video of this song.",
            PlaybackFailure.NoMusicVideo => "Cadence couldn't find a music video of this song on YouTube.",
            PlaybackFailure.NoSongVersion => "Cadence couldn't find this song's audio on YouTube.",
            _ => code is { } playerCode ? $"The YouTube player reported error {playerCode}." : detail ?? "The YouTube player reported an error.",
        },
        AppErrorKind.LyricsService => $"The lyrics service returned an error ({code}). Try again later.",
        AppErrorKind.Download => detail ?? "The song couldn't be saved.",
        _ => "Something went wrong.",
    };
}
