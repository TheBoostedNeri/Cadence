using System.Collections.Concurrent;
using Cadence.Core.Config;
using Cadence.Core.Models;
using Cadence.Core.Network;
using Cadence.Core.Storage;
using Cadence.Core.Text;

namespace Cadence.Core.Catalog;

/// <summary>A genre Discover can browse, with Apple's ID for it, which its charts are filtered by.
/// <see cref="Glyph"/> is a Segoe Fluent Icons character.</summary>
public sealed record MusicGenre(int Id, string Name, string Glyph)
{
    /// <summary>Apple's main genres, each with a chart of its own in most countries.</summary>
    public static IReadOnlyList<MusicGenre> All { get; } =
    [
        new(14, "Pop", ""),
        new(18, "Hip-Hop/Rap", ""),
        new(21, "Rock", ""),
        new(20, "Alternative", ""),
        new(17, "Dance", ""),
        new(7, "Electronic", ""),
        new(15, "R&B/Soul", ""),
        new(6, "Country", ""),
        new(12, "Latin", ""),
        new(51, "K-Pop", ""),
        new(27, "J-Pop", ""),
        new(1153, "Metal", ""),
        new(11, "Jazz", ""),
        new(5, "Classical", ""),
        new(10, "Singer/Songwriter", ""),
        new(16, "Soundtrack", ""),
        new(24, "Reggae", ""),
        new(2, "Blues", ""),
        new(1289, "Folk", ""),
        new(19, "World", ""),
        new(22, "Christian & Gospel", ""),
        new(4, "Children's Music", ""),
    ];

    /// <summary>Words in Apple's genre names, checked in this order so that "K-Pop" isn't taken
    /// for Pop or "Pop/Rock" for Pop.</summary>
    private static readonly (int Id, string[] Keywords)[] CatalogKeywords =
    [
        (51, ["k-pop"]),
        (27, ["j-pop", "j-rock", "anime"]),
        (18, ["hip-hop", "hip hop", "rap"]),
        (15, ["r&b", "soul", "funk"]),
        (1153, ["metal"]),
        (20, ["alternative", "indie", "punk", "grunge", "emo"]),
        (21, ["rock"]),
        (7, ["electronic", "house", "techno", "trance", "dubstep", "ambient", "drum"]),
        (17, ["dance", "edm"]),
        (6, ["country", "americana", "bluegrass"]),
        (12, ["latin", "reggaeton", "urbano", "salsa", "bachata"]),
        (11, ["jazz"]),
        (5, ["classical", "opera", "orchestral"]),
        (10, ["singer/songwriter"]),
        (16, ["soundtrack", "score", "musical"]),
        (24, ["reggae", "dancehall"]),
        (2, ["blues"]),
        (1289, ["folk"]),
        (22, ["christian", "gospel", "worship"]),
        (4, ["children"]),
        (19, ["world", "afro"]),
        (14, ["pop"]),
    ];

    /// <summary>The browsable genre for one of Apple's more specific genre names, such as
    /// "Hard Rock" (Rock) or "Indie Pop" (Alternative). Null when none fits.</summary>
    public static MusicGenre? Matching(string catalogGenre)
    {
        var name = catalogGenre.ToLowerInvariant();
        var id = CatalogKeywords.FirstOrDefault(pair => pair.Keywords.Any(name.Contains)).Id;
        return All.FirstOrDefault(genre => genre.Id == id);
    }

    public override string ToString() => Name;
}

/// <summary>Albums, artists and genre charts from Apple's free catalog, since YouTube's API has
/// none. Pages already looked up are kept for the rest of the session.</summary>
public sealed class CatalogBrowser(AppleCatalogClient client)
{
    private readonly ConcurrentDictionary<string, Album?> _albums = new();
    private readonly ConcurrentDictionary<string, Album?> _albumsById = new();
    private readonly ConcurrentDictionary<string, Artist?> _artists = new();
    private readonly ConcurrentDictionary<int, IReadOnlyList<Track>> _genreCharts = new();

    private static string Country => AppConfig.RegionCode.ToLowerInvariant();

    /// <summary>The album <paramref name="track"/> is from, or null when Apple's catalog has none by its artist.</summary>
    public async Task<Album?> AlbumContainingAsync(Track track, CancellationToken cancellation = default)
    {
        var key = track.AppleCatalogId ?? track.Id;
        if (_albums.TryGetValue(key, out var known)) return known;
        var album = await client.AlbumContainingAsync(track, Country, cancellation);
        _albums[key] = album;
        return album;
    }

    /// <summary>An album picked by its catalog ID, such as from an artist's page.</summary>
    public async Task<Album?> AlbumAsync(string id, CancellationToken cancellation = default)
    {
        if (_albumsById.TryGetValue(id, out var known)) return known;
        if (!long.TryParse(id, out var numericId)) return null;
        var album = await client.AlbumAsync(numericId, Country, cancellation);
        _albumsById[id] = album;
        return album;
    }

    /// <summary>A genre's best-selling songs in the user's region, most popular first.</summary>
    public async Task<IReadOnlyList<Track>> TopSongsAsync(MusicGenre genre, CancellationToken cancellation = default)
    {
        if (_genreCharts.TryGetValue(genre.Id, out var known)) return known;
        var songs = await client.TopSongsAsync(genre.Id, Country, cancellation);
        _genreCharts[genre.Id] = songs;
        return songs;
    }

    /// <summary>The artist of <paramref name="track"/> and their songs, or null when Apple's catalog
    /// has no such artist.</summary>
    public async Task<Artist?> ArtistOfAsync(Track track, CancellationToken cancellation = default)
    {
        var key = track.AppleCatalogId ?? track.Id;
        if (_artists.TryGetValue(key, out var known)) return known;
        var artist = await client.ArtistOfAsync(track, Country, cancellation);
        _artists[key] = artist;
        return artist;
    }

    /// <summary>Songs for Autoplay to play after <paramref name="track"/>: popular songs in the
    /// same genre, with about one in three by the same artist, like a radio station built from the
    /// song. Only the artist's songs when the genre has no chart, and none when Apple doesn't know
    /// the artist.</summary>
    public async Task<IReadOnlyList<Track>> AutoplayTracksAsync(Track track, CancellationToken cancellation = default)
    {
        var artist = await ArtistOfAsync(track, cancellation);
        if (artist is null) return [];
        if (artist.Genre is null || MusicGenre.Matching(artist.Genre) is not { } genre) return artist.Tracks;
        IReadOnlyList<Track> chart;
        try { chart = await TopSongsAsync(genre, cancellation); }
        catch (AppError) { return artist.Tracks; }
        // Shuffled, so each top-up brings different songs rather than the chart's top every time.
        var similar = chart.Where(song => !song.Artist.LooselyMatches(artist.Name)).OrderBy(_ => Random.Shared.Next()).ToList();
        return Interleave(similar, artist.Tracks, PlaybackPolicy.AutoplaySimilarPerArtistSong);
    }

    /// <summary><paramref name="run"/> songs from <paramref name="main"/>, then one from
    /// <paramref name="other"/>, and so on, until both run out.</summary>
    internal static List<Track> Interleave(IReadOnlyList<Track> main, IReadOnlyList<Track> other, int run)
    {
        var result = new List<Track>();
        int mainIndex = 0, otherIndex = 0;
        while (mainIndex < main.Count || otherIndex < other.Count)
        {
            var runEnd = Math.Min(mainIndex + run, main.Count);
            for (; mainIndex < runEnd; mainIndex++) result.Add(main[mainIndex]);
            if (otherIndex < other.Count) result.Add(other[otherIndex++]);
        }
        return result;
    }
}

/// <summary>Finds the YouTube video for each catalog song. Every new match costs a YouTube search
/// (about 100 quota units), so each song is searched for only once on this device.</summary>
public sealed class YouTubeMatcher(IStorage storage, YouTubeApiClient api)
{
    /// <summary>Video IDs by Apple catalog song ID.</summary>
    private readonly IKeyValueStore _store = storage.KeyValueStore("youtube_matches");

    /// <summary><paramref name="track"/> as its YouTube video. Throws NoYouTubeMatch when YouTube has none.</summary>
    public async Task<Track> MatchAsync(Track track, CancellationToken cancellation = default)
    {
        var songId = track.AppleCatalogId ?? track.Id;
        if (_store.GetString(songId) is { } known) return track.Matched(known);
        var videoId = await api.VideoIdMatchingAsync(track, cancellation) ?? throw AppError.Playback(PlaybackFailure.NoYouTubeMatch);
        _store.PutString(songId, videoId);
        return track.Matched(videoId);
    }
}

/// <summary>Finds the other version of a YouTube song for Now Playing's Song and Video switch: the
/// music video of a song playing as audio, or the audio of a music video. Each new lookup costs a
/// YouTube search (about 100 quota units), so answers, including songs that have no other version,
/// are kept on this device both ways round.</summary>
public sealed class SongVersions(IStorage storage, YouTubeApiClient api)
{
    /// <summary>The other version's video ID by key; empty when YouTube has none.</summary>
    private readonly IKeyValueStore _store = storage.KeyValueStore("song_versions");

    /// <summary><paramref name="track"/> as its music video, or as its audio. Throws NoMusicVideo or
    /// NoSongVersion when YouTube has none.</summary>
    public async Task<Track> OtherVersionAsync(Track track, bool wantsVideo, CancellationToken cancellation = default)
    {
        var key = Key(track.Id, wantsVideo);
        var videoId = _store.GetString(key);
        if (videoId is null)
        {
            videoId = await api.OtherVersionIdAsync(track, wantsVideo, cancellation) ?? "";
            var found = videoId;
            _store.Edit(store =>
            {
                store.PutString(key, found);
                if (found.Length > 0) store.PutString(Key(found, !wantsVideo), track.Id);
            });
        }
        var version = videoId.Length > 0 ? (await api.VideosAsync([videoId], cancellation)).FirstOrDefault() : null;
        if (version is null) throw AppError.Playback(wantsVideo ? PlaybackFailure.NoMusicVideo : PlaybackFailure.NoSongVersion);
        // A catalog song keeps Apple's title and artwork, as its first video did.
        return track.AppleCatalogId is null ? version : track.Matched(version.Id) with { Kind = version.Kind };
    }

    private static string Key(string videoId, bool wantsVideo) => $"{videoId}>{(wantsVideo ? "video" : "song")}";
}
