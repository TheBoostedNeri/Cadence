using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Cadence.Core.Config;
using Cadence.Core.Models;
using Cadence.Core.Text;

namespace Cadence.Core.Network;

/// <summary>Gives the signed-in account's access token, or null when no account is connected.</summary>
public interface IAccessTokenProvider
{
    Task<string?> ValidAccessTokenAsync(CancellationToken cancellation);
    Task RefreshAccessTokenAsync(CancellationToken cancellation);
}

/// <summary>No account: requests use the API key.</summary>
public sealed class NoAccount : IAccessTokenProvider
{
    public static readonly NoAccount Instance = new();
    public Task<string?> ValidAccessTokenAsync(CancellationToken cancellation) => Task.FromResult<string?>(null);
    public Task RefreshAccessTokenAsync(CancellationToken cancellation) => Task.CompletedTask;
}

/// <summary>
/// Client for the YouTube Data API v3, ported from android/shared/.../network/YouTubeApiClient.kt.
/// Requests use the connected account's token when there is one; otherwise read-only requests
/// fall back to the shared API key, sent with the iPhone app's bundle ID it is restricted to.
/// </summary>
public sealed class YouTubeApiClient(AppConfig config, HttpClient http, IAccessTokenProvider? auth = null)
{
    private readonly IAccessTokenProvider _auth = auth ?? NoAccount.Instance;

    public bool HasApiKey => config.YouTubeApiKey is not null;

    public string ChartDescription => $"Most popular music videos in {AppConfig.RegionName}";

    // Browse

    /// <summary>The most popular music videos in the user's region. Costs 1 quota unit.</summary>
    public async Task<IReadOnlyList<Track>> TrendingMusicAsync(CancellationToken cancellation = default)
    {
        var response = await SendAsync(HttpMethod.Get, "videos", new()
        {
            ["part"] = "snippet,contentDetails",
            ["chart"] = "mostPopular",
            ["videoCategoryId"] = YouTubeApiLimits.MusicCategoryId,
            ["regionCode"] = AppConfig.RegionCode,
            ["maxResults"] = YouTubeApiLimits.PageSize.ToString(),
        }, cancellation);
        return Items(response).Select(YouTubeJson.Track).ToList();
    }

    /// <summary>Embeddable music videos matching <paramref name="query"/>: the artists' official
    /// song uploads first, then the rest with plain songs ahead of their music videos. A search
    /// that asks for a video keeps YouTube's order. Costs ~101 quota units.</summary>
    public async Task<IReadOnlyList<Track>> SearchAsync(string query, CancellationToken cancellation = default)
    {
        // A search costs the same at any size, and a full page of details is still 1 unit, so
        // fetch extra results to find plain uploads YouTube ranks below the music video.
        var ids = await SearchVideoIdsAsync(query, YouTubeApiLimits.MaxPageSize, cancellation);
        var results = await VideoDetailsAsync(ids, cancellation);
        var ranked = VideoTitle.AsksForVideo(query)
            ? results
            : SearchRanking.OfficialUploadsFirst(PreferringPlainSongs(results), YouTubeJson.IsOfficialSongUpload);
        return ranked.Take(YouTubeApiLimits.PageSize).Select(YouTubeJson.Track).ToList();
    }

    /// <summary>Full video details in the order given. Unavailable videos are dropped.</summary>
    // Account

    /// <summary>The connected account's YouTube channel, or null if it has none. Costs 1 quota unit.</summary>
    public async Task<ChannelProfile?> MyChannelAsync(CancellationToken cancellation = default)
    {
        var response = await SendAsync(HttpMethod.Get, "channels", new()
        {
            ["part"] = "snippet",
            ["mine"] = "true",
        }, cancellation, requiresAccount: true);
        var channel = Items(response).Cast<JsonElement?>().FirstOrDefault();
        if (channel?.Object("snippet") is not { } snippet) return null;
        return new ChannelProfile(
            HtmlEntity.DecodeAll(snippet.String("title") ?? ""),
            snippet.Object("thumbnails").Url("medium", "default", "high"));
    }

    /// <summary>The first word of the channel's name for the greeting, or null when it can't be loaded.</summary>
    public async Task<string?> ProfileFirstNameAsync(CancellationToken cancellation = default)
    {
        try
        {
            var name = (await MyChannelAsync(cancellation))?.Title.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            return string.IsNullOrEmpty(name) ? null : name;
        }
        catch (AppError)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<Track>> VideosAsync(IEnumerable<string> ids, CancellationToken cancellation = default) =>
        (await VideoDetailsAsync(ids.ToList(), cancellation)).Select(YouTubeJson.Track).ToList();

    /// <summary>Moves each song's audio or lyric video up to where its music video ranked. Different
    /// songs keep YouTube's order.</summary>
    private static List<JsonElement> PreferringPlainSongs(List<JsonElement> videos)
    {
        var songs = videos.Select(video => { var track = YouTubeJson.Track(video); return SongQuery.From(track.Title, track.Artist); }).ToList();
        var kinds = videos.Select(YouTubeJson.Kind).ToList();
        // Every version of a song takes the place of the version YouTube ranked highest.
        var places = songs.Select((song, index) =>
        {
            var first = songs.FindIndex(other => other.IsSameSong(song));
            return first >= 0 ? first : index;
        }).ToList();
        return Enumerable.Range(0, videos.Count)
            .OrderBy(index => places[index]).ThenBy(index => kinds[index]).ThenBy(index => index)
            .Select(index => videos[index])
            .ToList();
    }

    private async Task<List<string>> SearchVideoIdsAsync(string query, int count, CancellationToken cancellation)
    {
        var response = await SendAsync(HttpMethod.Get, "search", new()
        {
            ["part"] = "id",
            ["type"] = "video",
            ["videoCategoryId"] = YouTubeApiLimits.MusicCategoryId,
            ["videoEmbeddable"] = "true",
            ["q"] = query,
            ["maxResults"] = count.ToString(),
        }, cancellation);
        return Items(response)
            .Select(item => item.TryGetProperty("id", out var id) ? id.String("videoId") : null)
            .OfType<string>()
            .Where(id => id.Length > 0)
            .ToList();
    }

    private async Task<List<JsonElement>> VideoDetailsAsync(IReadOnlyList<string> ids, CancellationToken cancellation)
    {
        var byId = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var chunk in ids.Distinct().Chunk(YouTubeApiLimits.MaxPageSize))
        {
            var response = await SendAsync(HttpMethod.Get, "videos", new()
            {
                ["part"] = "snippet,contentDetails",
                ["id"] = string.Join(",", chunk),
                ["maxResults"] = YouTubeApiLimits.MaxPageSize.ToString(),
            }, cancellation);
            foreach (var item in Items(response))
            {
                if (item.String("id") is { } id) byId[id] = item;
            }
        }
        return ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
    }

    // Transport

    private async Task<JsonElement> SendAsync(
        HttpMethod method, string path, Dictionary<string, string> query, CancellationToken cancellation,
        bool requiresAccount = false, bool isRetry = false)
    {
        var parameters = new Dictionary<string, string>(query);
        var accessToken = await _auth.ValidAccessTokenAsync(cancellation);
        using var request = new HttpRequestMessage(method, "");
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }
        else if (requiresAccount)
        {
            throw new AppError(AppErrorKind.SignInRequired);
        }
        else if (config.YouTubeApiKey is { } key)
        {
            parameters["key"] = key;
            // Required while the key is restricted to iOS apps.
            request.Headers.Add("X-Ios-Bundle-Identifier", config.IosBundleIdentifier);
        }
        else
        {
            throw new AppError(AppErrorKind.MissingApiKey);
        }
        request.RequestUri = new Uri(GoogleEndpoint.YouTubeApi + path + "?" + FormEncode(parameters));

        HttpResponseMessage response;
        string body;
        try
        {
            response = await http.SendAsync(request, cancellation);
            body = await response.Content.ReadAsStringAsync(cancellation);
        }
        catch (HttpRequestException error)
        {
            throw new AppError(error.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
                ? AppErrorKind.Offline : AppErrorKind.Network, error.Message);
        }
        catch (TaskCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new AppError(AppErrorKind.Network, "YouTube took too long to answer.");
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized && accessToken is not null && !isRetry)
            {
                await _auth.RefreshAccessTokenAsync(cancellation);
                return await SendAsync(method, path, query, cancellation, requiresAccount, isRetry: true);
            }
            if (!response.IsSuccessStatusCode) throw ApiError((int)response.StatusCode, body);
        }
        if (string.IsNullOrWhiteSpace(body)) return JsonDocument.Parse("{}").RootElement;
        try
        {
            return JsonDocument.Parse(body).RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new AppError(AppErrorKind.Decoding);
        }
    }

    internal static AppError ApiError(int statusCode, string body)
    {
        string? message = null;
        string? reason = null;
        try
        {
            var error = JsonDocument.Parse(body).RootElement.GetProperty("error");
            message = error.String("message");
            if (error.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
            {
                reason = errors[0].String("reason");
            }
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
        }
        return reason switch
        {
            "quotaExceeded" or "dailyLimitExceeded" or "rateLimitExceeded" or "userRateLimitExceeded" => new AppError(AppErrorKind.QuotaExceeded),
            "keyInvalid" or "keyExpired" => new AppError(AppErrorKind.InvalidApiKey),
            "accessNotConfigured" => new AppError(AppErrorKind.ApiNotEnabled),
            "youtubeSignupRequired" or "channelNotFound" => new AppError(AppErrorKind.ChannelRequired),
            _ when message?.Contains("API key", StringComparison.OrdinalIgnoreCase) == true => new AppError(AppErrorKind.InvalidApiKey),
            _ => statusCode switch
            {
                401 => new AppError(AppErrorKind.SessionExpired),
                403 => new AppError(AppErrorKind.Forbidden, message),
                404 => new AppError(AppErrorKind.NotFound),
                _ => new AppError(AppErrorKind.Server, message ?? $"YouTube returned an error ({statusCode}). Please try again."),
            },
        };
    }

    private static string FormEncode(Dictionary<string, string> parameters) =>
        string.Join("&", parameters.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));

    private static IEnumerable<JsonElement> Items(JsonElement response) =>
        response.ValueKind == JsonValueKind.Object && response.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray()
            : [];
}

internal static class JsonElementExtensions
{
    public static string? String(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public static JsonElement? Object(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    /// <summary>The URL of the first thumbnail size present.</summary>
    public static string? Url(this JsonElement? thumbnails, params string[] sizes) =>
        thumbnails is { } value
            ? sizes.Select(size => value.Object(size)?.String("url")).FirstOrDefault(url => !string.IsNullOrEmpty(url))
            : null;
}

/// <summary>Maps the API's JSON to the app's models. Only the fields the app reads are used.</summary>
internal static class YouTubeJson
{
    private static JsonElement Snippet(JsonElement video) => video.Object("snippet") ?? default;

    public static VideoKind Kind(JsonElement video)
    {
        var snippet = Snippet(video);
        var title = HtmlEntity.DecodeAll(snippet.String("title") ?? "");
        var isAutoGenerated = AutoGeneratedCredits.Parse(snippet.String("description") ?? "") is not null;
        if (ArtistName.IsTopicChannel(snippet.String("channelTitle") ?? "") || isAutoGenerated || VideoTitle.IsAudio(title)) return VideoKind.Audio;
        return VideoTitle.IsMusicVideo(title) ? VideoKind.MusicVideo : VideoKind.Other;
    }

    public static bool IsOfficialSongUpload(JsonElement video)
    {
        var snippet = Snippet(video);
        return SearchRanking.IsOfficialSongUpload(
            HtmlEntity.DecodeAll(snippet.String("title") ?? ""),
            snippet.String("channelTitle") ?? "",
            AutoGeneratedCredits.Parse(snippet.String("description") ?? "") is not null);
    }

    public static Track Track(JsonElement video)
    {
        var snippet = Snippet(video);
        var thumbnails = snippet.Object("thumbnails");
        // Auto-generated videos name the real artists; their channel may be a distributor's.
        var credits = AutoGeneratedCredits.Parse(snippet.String("description") ?? "");
        var duration = video.Object("contentDetails")?.String("duration");
        return new Track(
            Id: video.String("id") ?? "",
            Title: HtmlEntity.DecodeAll(snippet.String("title") ?? ""),
            Artist: credits?.Artist ?? ArtistName.Clean(snippet.String("channelTitle") ?? ""),
            // `medium` and `maxres` are true 16:9 images; `high` and `standard` are letterboxed 4:3.
            ArtworkUrl: thumbnails.Url("medium", "maxres", "high", "default"),
            LargeArtworkUrl: thumbnails.Url("maxres", "medium", "high", "default"),
            Duration: duration is null ? null : Iso8601Duration.Seconds(duration),
            AlbumTitle: credits?.Album,
            Kind: Kind(video));
    }
}
