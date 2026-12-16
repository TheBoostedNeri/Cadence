using System.Text.Json;
using Cadence.Core.Config;
using Cadence.Core.Models;
using Cadence.Core.Network;
using Cadence.Core.Text;

namespace Cadence.Core.Catalog;

/// <summary>
/// Albums, artists and genre charts from Apple's public iTunes catalog, which needs no key and
/// uses no YouTube quota. Its songs play through YouTube: each one's video is found as it comes
/// up to play. Ported from android/shared/.../catalog/AppleCatalogClient.kt.
/// </summary>
public sealed class AppleCatalogClient(HttpClient http)
{
    private const string SongKind = "song";
    private const string CollectionWrapper = "collection";
    private const string ArtistWrapper = "artist";
    private static readonly string[] SingleSuffixes = [" - Single", " - EP"];

    /// <summary>The best-selling songs in a genre in <paramref name="country"/>, with full details from a lookup.</summary>
    public async Task<IReadOnlyList<Track>> TopSongsAsync(int genreId, string country, CancellationToken cancellation = default)
    {
        var chart = await GetAsync($"{AppleMusicEndpoint.GenreCharts}{country}/rss/topsongs/limit={AppleMusicLimits.GenreChartSize}/genre={genreId}/json", cancellation);
        var ids = ChartSongIds(chart);
        var detailed = (await LookupAsync(ids, country, cancellation)).GroupBy(track => track.Id).ToDictionary(group => group.Key, group => group.First());
        return ids.Where(detailed.ContainsKey).Select(id => detailed[id]).ToList();
    }

    /// <summary>Catalog details for song IDs, in no particular order.</summary>
    private async Task<List<Track>> LookupAsync(IReadOnlyList<string> ids, string country, CancellationToken cancellation)
    {
        var tracks = new List<Track>();
        foreach (var batch in ids.Chunk(AppleMusicLimits.LookupBatchSize))
        {
            var response = await GetAsync(Url(AppleMusicEndpoint.Lookup, ("id", string.Join(",", batch)), ("country", country)), cancellation);
            tracks.AddRange(Results(response).Select(ParseTrack).OfType<Track>());
        }
        return tracks;
    }

    /// <summary>The album <paramref name="track"/> is from: by catalog ID when the song came from
    /// Apple's catalog, otherwise by matching the artist and title in a search. Null when nothing matches.</summary>
    public async Task<Album?> AlbumContainingAsync(Track track, string country, CancellationToken cancellation = default)
    {
        long? collectionId;
        if (track.AppleCatalogId is { } catalogId)
        {
            var response = await GetAsync(Url(AppleMusicEndpoint.Lookup, ("id", catalogId), ("country", country)), cancellation);
            collectionId = Results(response).Select(result => result.Long("collectionId")).FirstOrDefault();
        }
        else
        {
            collectionId = (await CatalogSongAsync(track, country, cancellation))?.Long("collectionId");
        }
        return collectionId is { } id ? await AlbumAsync(id, country, cancellation) : null;
    }

    /// <summary>The catalog song a YouTube video is, found by its artist and title, preferring the
    /// same title. Null when no result is by that artist.</summary>
    private async Task<JsonElement?> CatalogSongAsync(Track track, string country, CancellationToken cancellation)
    {
        var song = SongQuery.From(track.Title, track.Artist);
        var response = await GetAsync(Url(AppleMusicEndpoint.Search,
            ("term", $"{song.Artist} {song.Title}"),
            ("entity", "song"),
            ("limit", AppleMusicLimits.CatalogMatchCandidates.ToString()),
            ("country", country)), cancellation);
        var byArtist = Results(response).Where(result => (result.String("artistName") ?? "").LooselyMatches(song.Artist)).ToList();
        return byArtist.Cast<JsonElement?>().FirstOrDefault(result => (result!.Value.String("trackName") ?? "").LooselyMatches(song.Title))
            ?? byArtist.Cast<JsonElement?>().FirstOrDefault();
    }

    public async Task<Album?> AlbumAsync(long id, string country, CancellationToken cancellation = default)
    {
        var results = Results(await GetAsync(Url(AppleMusicEndpoint.Lookup, ("id", id.ToString()), ("entity", "song"), ("country", country)), cancellation)).ToList();
        var collection = results.Cast<JsonElement?>().FirstOrDefault(result => result!.Value.String("wrapperType") == CollectionWrapper);
        if (collection is not { } album || album.String("collectionName") is not { Length: > 0 } title) return null;
        var songs = results
            .Where(result => result.String("kind") == SongKind)
            .OrderBy(result => result.Int("discNumber") ?? 0)
            .ThenBy(result => result.Int("trackNumber") ?? 0);
        return new Album(
            id.ToString(),
            title,
            album.String("artistName") ?? "",
            Artwork(album, AppleMusicLimits.ArtworkPixels),
            Artwork(album, AppleMusicLimits.LargeArtworkPixels),
            Year(album.String("releaseDate")),
            songs.Select(ParseTrack).OfType<Track>().ToList());
    }

    /// <summary>The artist of <paramref name="track"/> and their most popular songs: by catalog ID
    /// when the song came from Apple's catalog, otherwise by the song's own catalog entry, then by
    /// the artist's name.</summary>
    public async Task<Artist?> ArtistOfAsync(Track track, string country, CancellationToken cancellation = default)
    {
        long? artistId;
        if (track.AppleCatalogId is { } catalogId)
        {
            var response = await GetAsync(Url(AppleMusicEndpoint.Lookup, ("id", catalogId), ("country", country)), cancellation);
            artistId = Results(response).Select(result => result.Long("artistId")).FirstOrDefault();
        }
        else
        {
            // The song's own credit beats a name search, which can't tell "A & B" from "A".
            artistId = (await CatalogSongAsync(track, country, cancellation))?.Long("artistId")
                ?? await ArtistIdAsync(SongQuery.From(track.Title, track.Artist).Artist, country, cancellation);
        }
        return artistId is { } id ? await ArtistAsync(id, country, cancellation) : null;
    }

    private async Task<long?> ArtistIdAsync(string named, string country, CancellationToken cancellation)
    {
        var artists = Results(await GetAsync(Url(AppleMusicEndpoint.Search,
                ("term", named),
                ("entity", "musicArtist"),
                ("limit", AppleMusicLimits.CatalogMatchCandidates.ToString()),
                ("country", country)), cancellation))
            .Where(result => result.String("wrapperType") == ArtistWrapper)
            .ToList();
        // "Daft Punk" also finds "Daft Punk is Dead", so the exact name wins.
        var exact = artists.Cast<JsonElement?>().FirstOrDefault(artist => string.Equals(artist!.Value.String("artistName"), named, StringComparison.OrdinalIgnoreCase));
        var match = exact ?? artists.Cast<JsonElement?>().FirstOrDefault(artist => (artist!.Value.String("artistName") ?? "").LooselyMatches(named));
        return match?.Long("artistId");
    }

    /// <summary>The artist's songs and releases, fetched side by side.</summary>
    private async Task<Artist?> ArtistAsync(long id, string country, CancellationToken cancellation)
    {
        var songLookup = GetAsync(LookupUrl(id, "song", AppleMusicLimits.ArtistSongs, country), cancellation);
        var releaseLookup = GetAsync(LookupUrl(id, "album", AppleMusicLimits.ArtistReleases, country), cancellation);
        var songResults = Results(await songLookup).ToList();
        var releaseResults = Results(await releaseLookup).ToList();
        var profile = songResults.Cast<JsonElement?>().FirstOrDefault(result => result!.Value.String("wrapperType") == ArtistWrapper);
        if (profile is not { } artist || artist.String("artistName") is not { Length: > 0 } name) return null;

        // Hits come back once per album, compilation and reissue they're on; the most popular stays.
        var songs = songResults.Select(ParseTrack).OfType<Track>()
            .DistinctBy(track => $"{track.Artist}|{track.Title}".ToLowerInvariant())
            .ToList();

        // Releases come most popular first, with explicit and clean copies; the first copy stays.
        var releases = releaseResults
            .Select(result => (Result: result, Release: ParseAlbumSummary(result)))
            .Where(pair => pair.Release is not null)
            .DistinctBy(pair => $"{pair.Release!.IsSingle}|{pair.Release.Title}".ToLowerInvariant())
            .ToList();
        var own = releases.Where(pair => pair.Result.Long("artistId") == id).Select(pair => pair.Release!)
            .OrderByDescending(release => release.ReleaseDate ?? "", StringComparer.Ordinal).ToList();
        var featured = releases.Where(pair => pair.Result.Long("artistId") != id).Select(pair => pair.Release!)
            .OrderByDescending(release => release.ReleaseDate ?? "", StringComparer.Ordinal).ToList();

        return new Artist(
            id.ToString(),
            name,
            artist.String("primaryGenreName") is { Length: > 0 } genre ? genre : null,
            songs,
            own.Where(release => !release.IsSingle).ToList(),
            own.Where(release => release.IsSingle).ToList(),
            featured);
    }

    // Wire formats

    private static Track? ParseTrack(JsonElement json)
    {
        if (json.String("kind") != SongKind) return null;
        if (json.Long("trackId") is not { } trackId) return null;
        if (json.String("trackName") is not { Length: > 0 } title) return null;
        if (json.String("artistName") is not { Length: > 0 } artist) return null;
        var id = trackId.ToString();
        return new Track(
            Id: id,
            Title: title,
            Artist: artist,
            ArtworkUrl: Artwork(json, AppleMusicLimits.ArtworkPixels),
            LargeArtworkUrl: Artwork(json, AppleMusicLimits.LargeArtworkPixels),
            Duration: json.Double("trackTimeMillis") / 1000.0,
            AlbumTitle: json.String("collectionName") is { Length: > 0 } album ? album : null,
            ReleaseYear: Year(json.String("releaseDate")),
            AppleCatalogId: id,
            NeedsYouTubeMatch: true);
    }

    /// <summary>An album, single or EP, from an artist lookup.</summary>
    private static AlbumSummary? ParseAlbumSummary(JsonElement json)
    {
        if (json.String("wrapperType") != CollectionWrapper) return null;
        if (json.Long("collectionId") is not { } id) return null;
        if (json.String("collectionName") is not { Length: > 0 } name) return null;
        var trackCount = json.Int("trackCount") is > 0 and var count ? (int?)count : null;
        // Apple names singles and EPs "Title - Single" and "Title - EP"; a lone song is a single too.
        var suffix = SingleSuffixes.FirstOrDefault(name.EndsWith);
        return new AlbumSummary(
            id.ToString(),
            suffix is null ? name : name[..^suffix.Length],
            Artwork(json, AppleMusicLimits.ArtworkPixels),
            Artwork(json, AppleMusicLimits.LargeArtworkPixels),
            json.String("releaseDate") is { Length: > 0 } date ? date : null,
            trackCount,
            suffix is not null || trackCount == 1);
    }

    /// <summary>Swaps the <c>100x100bb</c> size in an Apple artwork URL for a larger square.</summary>
    private static string? Artwork(JsonElement json, int pixels) =>
        json.String("artworkUrl100") is { Length: > 0 } url ? url.Replace(AppleMusicLimits.ArtworkSizeToken, $"{pixels}x{pixels}bb") : null;

    private static int? Year(string? date) => date is { Length: >= 4 } && int.TryParse(date[..4], out var year) ? year : null;

    /// <summary>The iTunes Store's genre charts. Each song sits under <c>entry</c>, which is a lone
    /// object instead of a list when a chart has only one song, and missing when it has none.</summary>
    private static List<string> ChartSongIds(JsonElement chart)
    {
        if (chart.Object("feed") is not { } feed || !feed.TryGetProperty("entry", out var entry)) return [];
        IEnumerable<JsonElement> entries = entry.ValueKind switch
        {
            JsonValueKind.Array => entry.EnumerateArray(),
            JsonValueKind.Object => [entry],
            _ => [],
        };
        return entries
            .Select(item => item.Object("id")?.Object("attributes")?.String("im:id"))
            .Where(id => !string.IsNullOrEmpty(id))
            .Select(id => id!)
            .ToList();
    }

    private static IEnumerable<JsonElement> Results(JsonElement response) =>
        response.ValueKind == JsonValueKind.Object && response.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array
            ? results.EnumerateArray()
            : [];

    private static string LookupUrl(long id, string entity, int limit, string country) =>
        Url(AppleMusicEndpoint.Lookup, ("id", id.ToString()), ("entity", entity), ("limit", limit.ToString()), ("country", country));

    private static string Url(string baseUrl, params (string Name, string Value)[] parameters) =>
        baseUrl + "?" + string.Join("&", parameters.Select(pair => $"{Uri.EscapeDataString(pair.Name)}={Uri.EscapeDataString(pair.Value)}"));

    private async Task<JsonElement> GetAsync(string url, CancellationToken cancellation)
    {
        string body;
        try
        {
            using var response = await http.GetAsync(url, cancellation);
            body = await response.Content.ReadAsStringAsync(cancellation);
            if (!response.IsSuccessStatusCode) throw AppError.Server((int)response.StatusCode);
        }
        catch (HttpRequestException error)
        {
            throw AppError.From(error);
        }
        catch (TaskCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new AppError(AppErrorKind.Network, "Apple's catalog took too long to answer.");
        }
        try
        {
            return JsonDocument.Parse(body).RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new AppError(AppErrorKind.Decoding);
        }
    }
}
