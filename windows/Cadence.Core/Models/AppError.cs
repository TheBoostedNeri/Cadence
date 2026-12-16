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
}

public enum PlaybackFailure
{
    InvalidVideo,
    Unavailable,
    EmbeddingDisabled,
    PlayerConfiguration,
    PlayerError,
}

/// <summary>Every failure the UI can present, with the same copy as the iPhone and Android apps.</summary>
public sealed class AppError : Exception
{
    public AppErrorKind Kind { get; }
    public PlaybackFailure? Failure { get; }
    public string? Detail { get; }

    public AppError(AppErrorKind kind, string? detail = null, PlaybackFailure? failure = null)
        : base(MessageFor(kind, detail, failure))
    {
        Kind = kind;
        Detail = detail;
        Failure = failure;
    }

    public static AppError Playback(PlaybackFailure failure) => new(AppErrorKind.Playback, failure: failure);

    /// <summary>Maps IFrame Player API <c>onError</c> codes.</summary>
    public static PlaybackFailure FailureFromYouTubeCode(int code) => code switch
    {
        YouTubePlayerErrorCode.InvalidParameter => PlaybackFailure.InvalidVideo,
        YouTubePlayerErrorCode.NotFound => PlaybackFailure.Unavailable,
        YouTubePlayerErrorCode.EmbeddingNotAllowed or YouTubePlayerErrorCode.EmbeddingNotAllowedAlternate => PlaybackFailure.EmbeddingDisabled,
        YouTubePlayerErrorCode.MissingClientIdentity => PlaybackFailure.PlayerConfiguration,
        _ => PlaybackFailure.PlayerError,
    };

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
            _ => "Playback Error",
        },
        _ => "Something Went Wrong",
    };

    private static string MessageFor(AppErrorKind kind, string? detail, PlaybackFailure? failure) => kind switch
    {
        AppErrorKind.MissingApiKey => "Connect your YouTube account, or add a YouTube Data API key (YOUTUBE_API_KEY) to Config/Secrets.xcconfig and build the app again.",
        AppErrorKind.MissingClientId => "Add an OAuth client ID to Config/Secrets.xcconfig to connect a YouTube account: GOOGLE_CLIENT_ID, the iOS client, for phones, or DESKTOP_GOOGLE_CLIENT_ID for Windows.",
        AppErrorKind.SignInRequired => "Connect your YouTube account to use your playlists.",
        AppErrorKind.SignInCancelled => "You can connect your account any time from Settings.",
        AppErrorKind.SessionExpired => "Connect your YouTube account again to continue.",
        AppErrorKind.AuthorizationFailed => detail ?? "Google didn't connect your account. Try again.",
        AppErrorKind.ChannelRequired => "This Google account doesn't have a YouTube channel yet. Create one on YouTube to use playlists.",
        AppErrorKind.InvalidApiKey => "YouTube rejected the API key. Check YOUTUBE_API_KEY and its iOS app restriction.",
        AppErrorKind.ApiNotEnabled => "Enable YouTube Data API v3 for your Google Cloud project, then try again.",
        AppErrorKind.Offline => "Check your internet connection and try again.",
        AppErrorKind.Network => detail ?? "The connection failed. Try again.",
        AppErrorKind.QuotaExceeded => "The app has used its YouTube API quota for today. Try again tomorrow.",
        AppErrorKind.Forbidden => detail ?? "YouTube didn't allow this request.",
        AppErrorKind.NotFound => "This item no longer exists on YouTube.",
        AppErrorKind.Server => detail ?? "YouTube returned an error. Please try again.",
        AppErrorKind.Decoding => "YouTube sent data this version of the app can't read.",
        AppErrorKind.Playback => failure switch
        {
            PlaybackFailure.EmbeddingDisabled => "The owner of this video doesn't allow it to play outside YouTube.",
            PlaybackFailure.Unavailable => "This video was removed or made private.",
            PlaybackFailure.InvalidVideo => "This video can't be loaded.",
            PlaybackFailure.PlayerConfiguration => "YouTube's player didn't accept this app's identity. Check the app ID and try again.",
            _ => detail ?? "The YouTube player reported an error.",
        },
        _ => "Something went wrong.",
    };
}
