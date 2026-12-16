using System.Net;
using Cadence.Core.Downloads;
using Cadence.Core.Models;
using YoutubeExplode;
using YoutubeExplode.Exceptions;
using YoutubeExplode.Videos.Streams;

namespace Cadence.Services;

/// <summary>
/// Finds a YouTube video's audio with YoutubeExplode, entirely on this computer, as the Kotlin
/// apps do with NewPipeExtractor. Unofficial: it stops working whenever YouTube changes its
/// player, until the library is updated.
/// </summary>
public sealed class YouTubeAudioResolver(HttpClient http) : IAudioStreamResolver
{
    private readonly YoutubeClient _youtube = new(http);

    /// <summary>The best audio-only stream in AAC (MP4), which Windows always plays, or else the
    /// best in any container.</summary>
    public async Task<AudioStream> AudioStreamAsync(string videoId, CancellationToken cancellation)
    {
        StreamManifest manifest;
        try
        {
            manifest = await _youtube.Videos.Streams.GetManifestAsync(videoId, cancellation);
        }
        catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.Forbidden)
        {
            // YouTube turns down some requests at random; a second one usually goes through.
            try
            {
                manifest = await _youtube.Videos.Streams.GetManifestAsync(videoId, cancellation);
            }
            catch (Exception retryError) when (retryError is not OperationCanceledException)
            {
                throw DownloadError(retryError);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw DownloadError(error);
        }
        var audio = manifest.GetAudioOnlyStreams().ToList();
        var best = audio.Where(stream => stream.Container == Container.Mp4).OrderByDescending(stream => stream.Bitrate.BitsPerSecond).FirstOrDefault()
            ?? audio.OrderByDescending(stream => stream.Bitrate.BitsPerSecond).FirstOrDefault()
            ?? throw AppError.Download("YouTube didn't offer audio for this song that Cadence can save.");
        return new AudioStream(best.Url, best.Container == Container.Mp4 ? "m4a" : best.Container.Name);
    }

    private static Exception DownloadError(Exception error) => error switch
    {
        AppError => error,
        HttpRequestException { StatusCode: { } status } => AppError.Download($"YouTube refused the download (error {(int)status}). Try again later."),
        HttpRequestException => AppError.From(error),
        VideoRequiresPurchaseException => AppError.Download("This video needs a paid membership."),
        VideoUnavailableException => AppError.Download("This video isn't available."),
        VideoUnplayableException unplayable when unplayable.Message.Contains("age", StringComparison.OrdinalIgnoreCase) =>
            AppError.Download("This video is age-restricted, so it can't be downloaded."),
        VideoUnplayableException => AppError.Download("This video can't be played outside YouTube, so it can't be downloaded."),
        RequestLimitExceededException => AppError.Download("YouTube is limiting requests from this computer. Try again later."),
        _ => AppError.Download("Cadence couldn't read this video's audio. YouTube may have changed, and the app needs an update."),
    };
}
