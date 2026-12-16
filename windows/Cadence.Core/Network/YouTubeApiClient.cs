using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
        var results = await VideoDetailsAsync(await SearchVideoIdsAsync(query, YouTubeApiLimits.MaxPageSize, cancellation), cancellation);
        var ranked = VideoTitle.AsksForVideo(query)
            ? results
            : SearchRanking.OfficialUploadsFirst(PreferringPlainSongs(results), YouTubeJson.IsOfficialSongUpload);
        return ranked.Take(YouTubeApiLimits.PageSize).Select(YouTubeJson.Track).ToList();
    }

    /// <summary>The video for a song from Apple's catalog, or null when no result carries its title.
    /// Costs ~101 quota units, so <c>YouTubeMatcher</c> remembers the answer.</summary>
    public async Task<string?> VideoIdMatchingAsync(Track song, CancellationToken cancellation = default)
    {
        var title = SongQuery.Core(song.Title);
        var candidates = (await VideoDetailsAsync(await SearchVideoIdsAsync($"{song.Artist} {title}", YouTubeMatchPolicy.Candidates, cancellation), cancellation))
            .Where(video => HtmlEntity.DecodeAll(Snippet(video).String("title") ?? "").Contains(title, StringComparison.OrdinalIgnoreCase))
            .ToList();
        // The best rank wins; ties keep YouTube's own order.
        JsonElement? best = null;
        int[]? bestRank = null;
        foreach (var candidate in candidates)
        {
            var rank = Rank(candidate, song);
            if (bestRank is null || Compare(rank, bestRank) > 0)
            {
                best = candidate;
                bestRank = rank;
            }
        }
        return best?.String("id");
    }

    /// <summary>The ID of <paramref name="track"/>'s music video, or of its audio (a lyric video
    /// failing that), or null when the results hold neither. Costs ~101 quota units, so
    /// <c>SongVersions</c> remembers it.</summary>
    public async Task<string?> OtherVersionIdAsync(Track track, bool wantsVideo, CancellationToken cancellation = default)
    {
        var song = SongQuery.From(track.Title, track.Artist);
        var versions = (await VideoDetailsAsync(await SearchVideoIdsAsync($"{song.Artist} {song.Title}", YouTubeMatchPolicy.VersionCandidates, cancellation), cancellation))
            .Where(video => video.String("id") != track.Id && SongOf(video).IsSameSong(song))
            .ToList();
        // Ties keep YouTube's own order.
        JsonElement? match = wantsVideo
            ? versions.Cast<JsonElement?>().FirstOrDefault(video => YouTubeJson.Kind(video!.Value) == VideoKind.MusicVideo)
            : versions.Where(video => YouTubeJson.Kind(video) != VideoKind.MusicVideo)
                .Select((video, order) => (video, order))
                .OrderBy(pair => YouTubeJson.Kind(pair.video)).ThenBy(pair => pair.order)
                .Select(pair => (JsonElement?)pair.video)
                .FirstOrDefault();
        return match?.String("id");
    }

    /// <summary>Full video details in the order given. Unavailable videos are dropped.</summary>
    public async Task<IReadOnlyList<Track>> VideosAsync(IEnumerable<string> ids, CancellationToken cancellation = default) =>
        (await VideoDetailsAsync(ids.ToList(), cancellation)).Select(YouTubeJson.Track).ToList();

    // Personal

    /// <summary>Music videos the user liked on YouTube, most recent first. Costs 1 quota unit.</summary>
    public async Task<IReadOnlyList<Track>> LikedMusicAsync(CancellationToken cancellation = default)
    {
        var response = await SendAsync(HttpMethod.Get, "videos", new()
        {
            ["part"] = "snippet,contentDetails",
            ["myRating"] = "like",
            ["maxResults"] = YouTubeApiLimits.MaxPageSize.ToString(),
        }, cancellation, requiresAccount: true);
        return Items(response).Where(IsMusic).Select(YouTubeJson.Track).ToList();
    }

    /// <summary>The newest music uploads from channels the user subscribes to, newest first.
    /// Costs roughly 3 quota units plus 1 per channel checked.</summary>
    public async Task<IReadOnlyList<Track>> NewFromSubscriptionsAsync(CancellationToken cancellation = default)
    {
        var subscriptions = await SendAsync(HttpMethod.Get, "subscriptions", new()
        {
            ["part"] = "snippet",
            ["mine"] = "true",
            ["maxResults"] = YouTubeApiLimits.MaxPageSize.ToString(),
        }, cancellation, requiresAccount: true);
        var channelIds = Items(subscriptions)
            .Select(item => Snippet(item).Object("resourceId")?.String("channelId"))
            .Where(id => !string.IsNullOrEmpty(id))
            .Take(YouTubeApiLimits.SubscriptionChannelLimit)
            .ToList();
        if (channelIds.Count == 0) return [];

        var channels = await SendAsync(HttpMethod.Get, "channels", new()
        {
            ["part"] = "contentDetails",
            ["id"] = string.Join(",", channelIds),
            ["maxResults"] = YouTubeApiLimits.MaxPageSize.ToString(),
        }, cancellation, requiresAccount: true);
        var uploadPlaylists = Items(channels)
            .Select(channel => channel.Object("contentDetails")?.Object("relatedPlaylists")?.String("uploads"))
            .OfType<string>()
            .Where(id => id.Length > 0)
            .ToList();
        var videoIds = (await Task.WhenAll(uploadPlaylists.Select(id => LatestVideoIdsAsync(id, cancellation)))).SelectMany(ids => ids).ToList();
        return (await VideoDetailsAsync(videoIds, cancellation))
            .Where(IsMusic)
            .OrderByDescending(video => Snippet(video).String("publishedAt") ?? "", StringComparer.Ordinal)
            .Take(YouTubeApiLimits.NewUploadsLimit)
            .Select(YouTubeJson.Track)
            .ToList();
    }

    /// <summary>The songs most recently added across the user's playlists, newest first. Costs 1
    /// quota unit per 50 items read from each playlist, plus 1 for details.</summary>
    public async Task<IReadOnlyList<AddedTrack>> RecentlyAddedAsync(IReadOnlyList<Playlist> playlists, CancellationToken cancellation = default)
    {
        var pages = await Task.WhenAll(playlists.Take(YouTubeApiLimits.RecentlyAddedPlaylistLimit).Select(playlist =>
            AllPagesAsync("playlistItems", new() { ["part"] = "snippet,contentDetails", ["playlistId"] = playlist.Id }, cancellation)));
        // Newest addition of each video wins when it sits in several playlists. ISO 8601 in UTC,
        // so plain string comparison sorts by date.
        var addedDates = new Dictionary<string, string>();
        foreach (var item in pages.SelectMany(page => page))
        {
            if (VideoIdOfPlaylistItem(item) is not { } videoId) continue;
            if (Snippet(item).String("publishedAt") is not { Length: > 0 } addedAt) continue;
            if (string.CompareOrdinal(addedAt, addedDates.GetValueOrDefault(videoId, "")) > 0) addedDates[videoId] = addedAt;
        }
        var newestIds = addedDates.OrderByDescending(pair => pair.Value, StringComparer.Ordinal)
            .Take(YouTubeApiLimits.RecentlyAddedLimit)
            .Select(pair => pair.Key)
            .ToList();
        return (await VideosAsync(newestIds, cancellation))
            .Where(track => addedDates.ContainsKey(track.Id))
            .Select(track => new AddedTrack(track, addedDates[track.Id]))
            .ToList();
    }

    private async Task<IReadOnlyList<string>> LatestVideoIdsAsync(string playlistId, CancellationToken cancellation)
    {
        try
        {
            var response = await SendAsync(HttpMethod.Get, "playlistItems", new()
            {
                ["part"] = "contentDetails",
                ["playlistId"] = playlistId,
                ["maxResults"] = YouTubeApiLimits.UploadsPerChannel.ToString(),
            }, cancellation, requiresAccount: true);
            return Items(response).Select(VideoIdOfPlaylistItem).OfType<string>().ToList();
        }
        catch (AppError)
        {
            // A channel without public uploads shouldn't hide new music from the others.
            return [];
        }
    }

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

    // Playlists

    public async Task<IReadOnlyList<Playlist>> MyPlaylistsAsync(CancellationToken cancellation = default) =>
        (await AllPagesAsync("playlists", new() { ["part"] = "snippet,contentDetails,status", ["mine"] = "true" }, cancellation))
            .Select(YouTubeJson.Playlist)
            .ToList();

    public async Task<IReadOnlyList<PlaylistEntry>> EntriesAsync(string playlistId, CancellationToken cancellation = default)
    {
        var items = await AllPagesAsync("playlistItems", new() { ["part"] = "snippet,contentDetails", ["playlistId"] = playlistId }, cancellation);
        // Private and deleted videos come back without details from /videos, which drops them.
        var tracksById = (await VideosAsync(items.Select(VideoIdOfPlaylistItem).OfType<string>(), cancellation))
            .GroupBy(track => track.Id)
            .ToDictionary(group => group.Key, group => group.First());
        return items
            .Select(item => VideoIdOfPlaylistItem(item) is { } id && tracksById.TryGetValue(id, out var track)
                ? new PlaylistEntry(item.String("id") ?? "", track)
                : null)
            .OfType<PlaylistEntry>()
            .ToList();
    }

    public async Task<Playlist> CreatePlaylistAsync(string title, PlaylistPrivacy privacy, CancellationToken cancellation = default)
    {
        var body = new JsonObject
        {
            ["snippet"] = new JsonObject { ["title"] = title, ["description"] = "" },
            ["status"] = new JsonObject { ["privacyStatus"] = privacy.ApiValue() },
        };
        return YouTubeJson.Playlist(await SendAsync(HttpMethod.Post, "playlists", new() { ["part"] = "snippet,status" }, cancellation, requiresAccount: true, body: body));
    }

    /// <summary>Costs 50 quota units.</summary>
    public async Task AddAsync(string videoId, string playlistId, CancellationToken cancellation = default)
    {
        var body = new JsonObject
        {
            ["snippet"] = new JsonObject
            {
                ["playlistId"] = playlistId,
                ["resourceId"] = new JsonObject { ["kind"] = "youtube#video", ["videoId"] = videoId },
            },
        };
        await SendAsync(HttpMethod.Post, "playlistItems", new() { ["part"] = "snippet" }, cancellation, requiresAccount: true, body: body);
    }

    /// <summary>YouTube replaces the whole snippet, so the description goes along unchanged.
    /// Costs 50 quota units.</summary>
    public async Task RenamePlaylistAsync(Playlist playlist, string title, CancellationToken cancellation = default)
    {
        var body = new JsonObject
        {
            ["id"] = playlist.Id,
            ["snippet"] = new JsonObject { ["title"] = title, ["description"] = playlist.Summary },
        };
        await SendAsync(HttpMethod.Put, "playlists", new() { ["part"] = "snippet" }, cancellation, requiresAccount: true, body: body);
    }

    /// <summary>Costs 50 quota units.</summary>
    public Task DeletePlaylistAsync(string playlistId, CancellationToken cancellation = default) =>
        SendAsync(HttpMethod.Delete, "playlists", new() { ["id"] = playlistId }, cancellation, requiresAccount: true);

    public Task RemoveEntryAsync(string entryId, CancellationToken cancellation = default) =>
        SendAsync(HttpMethod.Delete, "playlistItems", new() { ["id"] = entryId }, cancellation, requiresAccount: true);

    // Likes

    /// <summary>Whether the user has liked a video. Costs 1 quota unit.</summary>
    public async Task<bool> IsLikedAsync(string videoId, CancellationToken cancellation = default)
    {
        var response = await SendAsync(HttpMethod.Get, "videos/getRating", new() { ["id"] = videoId }, cancellation, requiresAccount: true);
        return Items(response).Any(item => item.String("videoId") == videoId && item.String("rating") == "like");
    }

    /// <summary>Likes a video, or takes the like back. Costs 50 quota units.</summary>
    public Task SetLikedAsync(bool isLiked, string videoId, CancellationToken cancellation = default) =>
        SendAsync(HttpMethod.Post, "videos/rate", new() { ["id"] = videoId, ["rating"] = isLiked ? "like" : "none" }, cancellation, requiresAccount: true);

    // Ranking

    /// <summary>Moves each song's audio or lyric video up to where its music video ranked, since
    /// music videos' intros and outros throw synced lyrics off. Different songs keep YouTube's
    /// order, and a music video stays where it is when the results hold no other version.</summary>
    private static List<JsonElement> PreferringPlainSongs(List<JsonElement> videos)
    {
        var songs = videos.Select(SongOf).ToList();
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

    /// <summary>Higher is better: the artist's Topic channel (the album audio), then a video the
    /// album song's length, then anything but a music video, then any channel named after the artist.</summary>
    private static int[] Rank(JsonElement video, Track song)
    {
        var channel = Snippet(video).String("channelTitle") ?? "";
        var isArtistChannel = ArtistName.Clean(channel).LooselyMatches(song.Artist);
        var isTopicChannel = isArtistChannel && ArtistName.IsTopicChannel(channel);
        var length = video.Object("contentDetails")?.String("duration") is { } duration ? Iso8601Duration.Seconds(duration) : null;
        var hasAlbumLength = length is { } seconds && song.Duration is { } expected && Math.Abs(seconds - expected) <= YouTubeMatchPolicy.DurationTolerance;
        var isMusicVideo = YouTubeJson.Kind(video) == VideoKind.MusicVideo;
        return [isTopicChannel ? 1 : 0, hasAlbumLength ? 1 : 0, isMusicVideo ? 0 : 1, isArtistChannel ? 1 : 0];
    }

    private static int Compare(int[] left, int[] right)
    {
        for (var i = 0; i < left.Length; i++)
        {
            if (left[i] != right[i]) return left[i].CompareTo(right[i]);
        }
        return 0;
    }

    private static SongQuery SongOf(JsonElement video)
    {
        var track = YouTubeJson.Track(video);
        return SongQuery.From(track.Title, track.Artist);
    }

    private static bool IsMusic(JsonElement video) => Snippet(video).String("categoryId") == YouTubeApiLimits.MusicCategoryId;

    private static string? VideoIdOfPlaylistItem(JsonElement item) =>
        item.Object("contentDetails")?.String("videoId") is { Length: > 0 } id
            ? id
            : Snippet(item).Object("resourceId")?.String("videoId") is { Length: > 0 } resourceId ? resourceId : null;

    private static JsonElement Snippet(JsonElement item) => item.Object("snippet") ?? default;

    // Transport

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
            .Select(item => item.Object("id")?.String("videoId"))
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

    private async Task<List<JsonElement>> AllPagesAsync(string path, Dictionary<string, string> query, CancellationToken cancellation)
    {
        var items = new List<JsonElement>();
        string? pageToken = null;
        var pages = 0;
        do
        {
            var pageQuery = new Dictionary<string, string>(query) { ["maxResults"] = YouTubeApiLimits.MaxPageSize.ToString() };
            if (pageToken is not null) pageQuery["pageToken"] = pageToken;
            var response = await SendAsync(HttpMethod.Get, path, pageQuery, cancellation, requiresAccount: true);
            items.AddRange(Items(response));
            pageToken = response.String("nextPageToken") is { Length: > 0 } next ? next : null;
            pages += 1;
        }
        while (pageToken is not null && pages < YouTubeApiLimits.MaxPages);
        return items;
    }

    private async Task<JsonElement> SendAsync(
        HttpMethod method, string path, Dictionary<string, string> query, CancellationToken cancellation,
        bool requiresAccount = false, JsonObject? body = null, bool isRetry = false)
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
        if (body is not null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        string text;
        try
        {
            response = await http.SendAsync(request, cancellation);
            text = await response.Content.ReadAsStringAsync(cancellation);
        }
        catch (HttpRequestException error)
        {
            throw AppError.From(error);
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
                return await SendAsync(method, path, query, cancellation, requiresAccount, body, isRetry: true);
            }
            if (!response.IsSuccessStatusCode) throw ApiError((int)response.StatusCode, text);
        }
        if (string.IsNullOrWhiteSpace(text)) return JsonDocument.Parse("{}").RootElement.Clone();
        try
        {
            return JsonDocument.Parse(text).RootElement.Clone();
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
                _ => AppError.Server(statusCode, message),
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

    public static int? Int(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : null;

    public static long? Long(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number
            : null;

    public static double? Double(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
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

    public static Playlist Playlist(JsonElement json)
    {
        var snippet = Snippet(json);
        var thumbnails = snippet.Object("thumbnails");
        return new Playlist(
            Id: json.String("id") ?? "",
            Title: HtmlEntity.DecodeAll(snippet.String("title") ?? ""),
            Summary: snippet.String("description") ?? "",
            ArtworkUrl: thumbnails.Url("medium", "maxres", "high", "default"),
            LargeArtworkUrl: thumbnails.Url("maxres", "medium", "high", "default"),
            ItemCount: json.Object("contentDetails")?.Int("itemCount") ?? 0,
            Privacy: PlaylistPrivacyText.FromApiValue(json.Object("status")?.String("privacyStatus")));
    }
}
