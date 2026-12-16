using System.Net;
using System.Text;
using Cadence.Core.Catalog;
using Cadence.Core.Config;
using Cadence.Core.Library;
using Cadence.Core.Lyrics;
using Cadence.Core.Models;
using Cadence.Core.Network;
using Cadence.Core.Storage;

namespace Cadence.Core.Tests;

public sealed class TempStorage : IDisposable
{
    public string Directory { get; } = Path.Combine(Path.GetTempPath(), "cadence-tests-" + Guid.NewGuid().ToString("N"));
    public FileStorage Storage => new(Directory);
    public void Dispose()
    {
        if (System.IO.Directory.Exists(Directory)) System.IO.Directory.Delete(Directory, recursive: true);
    }
}

public sealed class FakeHttp(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];
    /// <summary>Request bodies by request: the client disposes requests once sent.</summary>
    public Dictionary<HttpRequestMessage, string> Bodies { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Requests)
        {
            Requests.Add(request);
            if (request.Content is not null) Bodies[request] = request.Content.ReadAsStringAsync(cancellationToken).Result;
        }
        var (status, body) = answer(request);
        return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}

public sealed class StaticAccount : IAccessTokenProvider
{
    public Task<string?> ValidAccessTokenAsync(CancellationToken cancellation) => Task.FromResult<string?>("token");
    public Task RefreshAccessTokenAsync(CancellationToken cancellation) => Task.CompletedTask;
}

public class StorageTests
{
    [Fact]
    public void StoresSurviveARestartAndBrokenFilesStartEmpty()
    {
        using var temp = new TempStorage();
        var store = temp.Storage.KeyValueStore("settings");
        store.PutBoolean("autoplay", true);
        store.Edit(edit =>
        {
            edit.PutString("name", "value");
            edit.PutDouble("offset", 1.5);
        });

        var reopened = new FileStorage(temp.Directory).KeyValueStore("settings");
        Assert.True(reopened.GetBoolean("autoplay", false));
        Assert.Equal("value", reopened.GetString("name"));
        Assert.Equal(1.5, reopened.GetDouble("offset"));
        Assert.Equal(new Dictionary<string, double> { ["offset"] = 1.5 }, reopened.Doubles());

        File.WriteAllText(Path.Combine(temp.Directory, "broken.json"), "{ not json");
        Assert.Null(new FileStorage(temp.Directory).KeyValueStore("broken").GetString("name"));
    }

    [Fact]
    public async Task RecentsKeepOneEntryPerSongNewestFirst()
    {
        using var temp = new TempStorage();
        var recents = new RecentsStore(temp.Storage);
        var song = new Track("aaa", "Song", "Artist", "https://art/a.jpg", null, 200, Kind: VideoKind.Audio, AppleCatalogId: "111");
        recents.Record(song);
        recents.Record(new Track("bbb", "Other", "Artist", null, null, null));
        recents.Record(song);
        Assert.Equal(["aaa", "bbb"], recents.Plays.Select(play => play.Track.Id));
        Assert.Equal(2, recents.Plays[0].PlayCount);
        await recents.FlushAsync();

        var reloaded = new RecentsStore(new FileStorage(temp.Directory));
        Assert.Equal(song, reloaded.Plays[0].Track);
        Assert.Null(reloaded.Plays[1].Track.Duration);
        reloaded.Remove(song);
        Assert.Equal(["bbb"], reloaded.Plays.Select(play => play.Track.Id));
    }
}

public class CatalogTests
{
    private static string Song(long id, string title, string artist = "Band", int disc = 1, int number = 1) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            wrapperType = "track",
            kind = "song",
            trackId = id,
            trackName = title,
            artistName = artist,
            artistId = 7,
            collectionId = 99,
            collectionName = "Album",
            artworkUrl100 = "https://is1.mzstatic.com/a/100x100bb.jpg",
            trackTimeMillis = 200_000,
            releaseDate = "2013-05-17T07:00:00Z",
            discNumber = disc,
            trackNumber = number,
        });

    [Fact]
    public async Task AlbumsComeInTrackOrderWithLargerArtwork()
    {
        var handler = new FakeHttp(_ => (HttpStatusCode.OK,
            "{\"results\":[{\"wrapperType\":\"collection\",\"collectionId\":99,\"collectionName\":\"Album\",\"artistName\":\"Band\",\"artworkUrl100\":\"https://is1.mzstatic.com/a/100x100bb.jpg\",\"releaseDate\":\"2013-05-17T07:00:00Z\"},"
            + Song(2, "Second", number: 2) + "," + Song(1, "First", number: 1) + "]}"));
        var album = await new AppleCatalogClient(new HttpClient(handler)).AlbumAsync(99, "us");

        Assert.NotNull(album);
        Assert.Equal(["First", "Second"], album.Tracks.Select(track => track.Title));
        Assert.Equal(2013, album.ReleaseYear);
        Assert.Equal("https://is1.mzstatic.com/a/600x600bb.jpg", album.LargeArtworkUrl);
        var first = album.Tracks[0];
        Assert.True(first.NeedsYouTubeMatch);
        Assert.Equal("1", first.AppleCatalogId);
        Assert.Equal(200, first.Duration);
        Assert.Equal("Album · 2013", first.AlbumAndYear);
        Assert.StartsWith(GoogleEndpoint.Results, first.ExternalUrl);
    }

    [Fact]
    public async Task GenreChartsKeepTheirOrderAndAcceptALoneEntry()
    {
        var handler = new FakeHttp(request => request.RequestUri!.AbsolutePath.Contains("/rss/")
            ? (HttpStatusCode.OK, """{"feed":{"entry":[{"id":{"attributes":{"im:id":"2"}}},{"id":{"attributes":{"im:id":"1"}}}]}}""")
            : (HttpStatusCode.OK, "{\"results\":[" + Song(1, "One") + "," + Song(2, "Two") + "]}"));
        var songs = await new AppleCatalogClient(new HttpClient(handler)).TopSongsAsync(14, "us");
        Assert.Equal(["Two", "One"], songs.Select(track => track.Title));

        var lone = new FakeHttp(request => request.RequestUri!.AbsolutePath.Contains("/rss/")
            ? (HttpStatusCode.OK, """{"feed":{"entry":{"id":{"attributes":{"im:id":"1"}}}}}""")
            : (HttpStatusCode.OK, "{\"results\":[" + Song(1, "One") + "]}"));
        Assert.Single(await new AppleCatalogClient(new HttpClient(lone)).TopSongsAsync(14, "us"));
    }

    [Theory]
    [InlineData("Hard Rock", "Rock")]
    [InlineData("Indie Pop", "Alternative")]
    [InlineData("K-Pop", "K-Pop")]
    [InlineData("Pop", "Pop")]
    [InlineData("Spoken Word", null)]
    public void SpecificGenresMapToBrowsableOnes(string catalogGenre, string? expected) =>
        Assert.Equal(expected, MusicGenre.Matching(catalogGenre)?.Name);

    [Fact]
    public void AutoplayPlaysTwoSimilarSongsForEachByTheArtist()
    {
        var similar = Enumerable.Range(0, 5).Select(index => new Track($"s{index}", "", "", null, null, null)).ToList();
        var own = Enumerable.Range(0, 2).Select(index => new Track($"a{index}", "", "", null, null, null)).ToList();
        Assert.Equal(["s0", "s1", "a0", "s2", "s3", "a1", "s4"], CatalogBrowser.Interleave(similar, own, 2).Select(track => track.Id));
    }

    [Fact]
    public async Task MatchesAndVersionsAreLookedUpOnce()
    {
        using var temp = new TempStorage();
        var searches = 0;
        var handler = new FakeHttp(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/search"))
            {
                Interlocked.Increment(ref searches);
                return (HttpStatusCode.OK, """{"items":[{"id":{"videoId":"vid00000001"}}]}""");
            }
            return (HttpStatusCode.OK, """{"items":[{"id":"vid00000001","snippet":{"title":"Band - Song (Official Video)","channelTitle":"Band"},"contentDetails":{"duration":"PT3M20S"}}]}""");
        });
        var api = new YouTubeApiClient(new AppConfig("key", "ios", AppConfig.DefaultApplicationId, null, null), new HttpClient(handler));
        var matcher = new YouTubeMatcher(temp.Storage, api);
        var song = new Track("111", "Song", "Band", null, null, 200, AppleCatalogId: "111", NeedsYouTubeMatch: true);

        Assert.Equal("vid00000001", (await matcher.MatchAsync(song)).Id);
        Assert.Equal("vid00000001", (await new YouTubeMatcher(new FileStorage(temp.Directory), api).MatchAsync(song)).Id);
        Assert.Equal(1, searches);

        var versions = new SongVersions(temp.Storage, api);
        var audio = new Track("aud00000001", "Song", "Band", null, null, 200, Kind: VideoKind.Audio);
        var video = await versions.OtherVersionAsync(audio, wantsVideo: true);
        Assert.Equal("vid00000001", video.Id);
        Assert.Equal(2, searches);
        // Remembered both ways round: the video's song version needs no search.
        var error = await Record.ExceptionAsync(() => versions.OtherVersionAsync(video, wantsVideo: false));
        Assert.Equal(2, searches);
        Assert.Null(error is AppError { Failure: PlaybackFailure.NoSongVersion } ? null : error);
    }
}

public class LyricsTests
{
    [Fact]
    public void ParsesLrcWithSeveralTimestampsPerLine()
    {
        var lines = LrcParser.Lines("[00:10.50]First\n[00:05.00][00:20.00]Chorus\r\n[ar:Someone]\nno time");
        Assert.Equal([5.0, 10.5, 20.0], lines.Select(line => line.Time));
        Assert.Equal(["Chorus", "First", "Chorus"], lines.Select(line => line.Text));
        Assert.Equal(10.5, lines[0].End);
        Assert.Null(lines[^1].End);
        Assert.Equal("First", LrcParser.LineAt(lines, 10.2)?.Text);
        Assert.Null(LrcParser.LineAt(lines, 1));
    }

    [Fact]
    public void PrefersSyncedLyricsOfTheClosestLength()
    {
        LyricsService.RecordData Record(double duration, string? synced, string? plain = null) => new(duration, false, plain, synced);
        var lyrics = LyricsService.BestLyrics(
            [Record(500, "[00:01.00]Way off"), Record(215, null, "Plain"), Record(205, "[00:01.00]Close")], 200);
        Assert.Equal("Close", Assert.IsType<SongLyrics.Synced>(lyrics).Lines[0].Text);

        var plain = LyricsService.BestLyrics([Record(201, null, "  Words  ")], 200);
        Assert.Equal("Words", Assert.IsType<SongLyrics.Plain>(plain).Text);
        Assert.IsType<SongLyrics.Instrumental>(LyricsService.BestLyrics([new(200, true, null, null)], 200));
        Assert.Null(LyricsService.BestLyrics([Record(500, "[00:01.00]Way off")], 200));
    }

    [Fact]
    public void OffsetsAreKeptPerVideo()
    {
        using var temp = new TempStorage();
        var service = new LyricsService(temp.Storage, new HttpClient(), "1.0");
        var track = new Track("aaa", "Song", "Artist", null, null, 200);
        service.AdjustOffset(0.5, track);
        service.AdjustOffset(0.5, track);
        Assert.Equal(1.0, service.Offset(track));
        service.SetOffset(0.01, track);
        Assert.Equal(0, service.Offset(track));
    }
}

public class LibraryStoreTests
{
    private static readonly AppConfig Config = new("key", "ios", AppConfig.DefaultApplicationId, null, null);

    [Fact]
    public async Task PlaylistsLoadAndStayInStepWithEdits()
    {
        var handler = new FakeHttp(request => (request.Method.Method, request.RequestUri!.AbsolutePath) switch
        {
            ("GET", var path) when path.EndsWith("/playlists") => (HttpStatusCode.OK,
                """{"items":[{"id":"PL1","snippet":{"title":"Road &amp; Trip","description":"d"},"contentDetails":{"itemCount":3},"status":{"privacyStatus":"unlisted"}}]}"""),
            ("POST", var path) when path.EndsWith("/playlists") => (HttpStatusCode.OK,
                """{"id":"PL2","snippet":{"title":"New"},"status":{"privacyStatus":"private"}}"""),
            _ => (HttpStatusCode.OK, "{}"),
        });
        using var temp = new TempStorage();
        var api = new YouTubeApiClient(Config, new HttpClient(handler), new StaticAccount());
        var library = new LibraryStore(api, new YouTubeMatcher(temp.Storage, api));

        await library.LoadPlaylistsAsync();
        var trip = Assert.Single(library.Playlists.ValueOrDefault!);
        Assert.Equal("Road & Trip", trip.Title);
        Assert.Equal(PlaylistPrivacy.Unlisted, trip.Privacy);
        Assert.Equal("3 songs", trip.CountText);

        await library.CreatePlaylistAsync("New", PlaylistPrivacy.Private);
        await library.AddAsync(new Track("vid00000001", "Song", "Artist", null, null, 200), trip);
        await library.RenameAsync(library.Current(trip), "Renamed");
        Assert.Equal(["New", "Renamed"], library.Playlists.ValueOrDefault!.Select(playlist => playlist.Title));
        Assert.Equal(4, library.Current(trip).ItemCount);

        var create = handler.Requests.First(request => request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.EndsWith("/playlists"));
        Assert.Contains("\"privacyStatus\":\"private\"", handler.Bodies[create]);
        var rename = handler.Requests.Single(request => request.Method == HttpMethod.Put);
        Assert.Contains("\"description\":\"d\"", handler.Bodies[rename]);

        await library.DeleteAsync(library.Current(trip));
        Assert.Equal(["New"], library.Playlists.ValueOrDefault!.Select(playlist => playlist.Title));
    }

    [Fact]
    public async Task PersonalListsNeedAnAccount()
    {
        var handler = new FakeHttp(_ => (HttpStatusCode.OK, "{}"));
        var api = new YouTubeApiClient(Config, new HttpClient(handler));
        var error = await Assert.ThrowsAsync<AppError>(() => api.LikedMusicAsync());
        Assert.Equal(AppErrorKind.SignInRequired, error.Kind);
        Assert.True(error.OffersAccountConnection);
        Assert.Empty(handler.Requests);
    }
}
