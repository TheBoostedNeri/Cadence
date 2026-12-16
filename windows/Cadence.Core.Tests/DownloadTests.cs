using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Cadence.Core.Config;
using Cadence.Core.Downloads;
using Cadence.Core.Lyrics;
using Cadence.Core.Models;

namespace Cadence.Core.Tests;

/// <summary>Serves a file in byte ranges, as YouTube's servers do, and artwork.</summary>
internal sealed class RangeServer(byte[] file) : HttpMessageHandler
{
    public List<RangeHeaderValue?> Ranges { get; } = [];
    public HttpStatusCode? Refuse { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.AbsolutePath.EndsWith(".jpg")) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
        if (Refuse is { } status) return Task.FromResult(new HttpResponseMessage(status));
        Ranges.Add(request.Headers.Range);
        var range = request.Headers.Range!.Ranges.Single();
        var start = (int)range.From!.Value;
        var end = (int)Math.Min(range.To!.Value, file.Length - 1);
        var content = new ByteArrayContent(file[start..(end + 1)]);
        content.Headers.ContentRange = new ContentRangeHeaderValue(start, end, file.Length);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content });
    }
}

internal sealed class FakeResolver : IAudioStreamResolver
{
    public List<string> Resolved { get; } = [];
    public Exception? Failure { get; set; }

    public Task<AudioStream> AudioStreamAsync(string videoId, CancellationToken cancellation)
    {
        Resolved.Add(videoId);
        if (Failure is { } failure) throw failure;
        return Task.FromResult(new AudioStream($"https://media.example/{videoId}", "m4a"));
    }
}

public class DownloadTests
{
    private static readonly Track Song = new("video1", "Song", "Artist", "https://img.example/small.jpg", "https://img.example/large.jpg", 200, AlbumTitle: "Album", Kind: VideoKind.Audio, ReleaseYear: 2020);
    private static readonly Track CatalogSong = new("12345", "Catalog Song", "Artist", null, null, 180, AppleCatalogId: "12345", NeedsYouTubeMatch: true);

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++) await Task.Delay(10);
        Assert.True(condition());
    }

    [Fact]
    public async Task DownloadsInRangesAndKeepsTheSongAfterARestart()
    {
        using var temp = new TempStorage();
        var file = Enumerable.Range(0, 5000).Select(index => (byte)index).ToArray();
        var server = new RangeServer(file);
        var http = new HttpClient(server);
        var store = new DownloadStore(temp.Storage, http, () => true, new FakeResolver())
        {
            FindLyrics = _ => Task.FromResult<SongLyrics?>(new SongLyrics.Synced([new LyricLine(0, 1.5, 3, "Hello"), new LyricLine(1, 3, null, "World")])),
        };

        store.Download(Song);
        await WaitUntil(() => store.State(Song) is DownloadState.Downloaded);
        await store.FlushAsync();

        Assert.Equal(file, File.ReadAllBytes(store.AudioFile("video1")!));
        Assert.Equal(5000, store.TotalBytes);
        Assert.Equal(0, server.Ranges[0]!.Ranges.Single().From);
        Assert.NotNull(store.ArtworkFile("https://img.example/large.jpg"));
        Assert.False(Directory.EnumerateFiles(store.Directory, "*.part").Any());

        // The list uses the Kotlin apps' field names.
        var json = (JsonArray)JsonNode.Parse(File.ReadAllText(Path.Combine(temp.Directory, DownloadPolicy.ListFile)))!;
        Assert.Equal("video1", (string?)json[0]!["videoId"]);
        Assert.Equal("Audio", (string?)json[0]!["videoKind"]);
        Assert.Equal("synced", (string?)json[0]!["lyrics"]!["kind"]);

        var reopened = new DownloadStore(temp.Storage, http, () => true, new FakeResolver());
        var song = Assert.Single(reopened.Songs);
        Assert.Equal(Song with { }, song.Track with { });
        var lyrics = Assert.IsType<SongLyrics.Synced>(reopened.SavedLyrics("video1"));
        Assert.Equal("World", lyrics.Lines[1].Text);
        Assert.Null(lyrics.Lines[1].End);
        Assert.IsType<DownloadState.Downloaded>(reopened.State(Song));
    }

    [Fact]
    public async Task CatalogSongsAreMatchedAndPlayOfflineAsTheirVideo()
    {
        using var temp = new TempStorage();
        var resolver = new FakeResolver();
        var store = new DownloadStore(temp.Storage, new HttpClient(new RangeServer([1, 2, 3])), () => true, resolver)
        {
            MatchYouTubeVideo = track => Task.FromResult(track.Matched("matched1")),
        };

        store.Download(CatalogSong);
        await WaitUntil(() => store.Songs.Count == 1);

        Assert.Equal(["matched1"], resolver.Resolved);
        Assert.IsType<DownloadState.Downloaded>(store.State(CatalogSong));
        Assert.Equal("matched1", store.DownloadedTrack(CatalogSong)?.Id);
        Assert.NotNull(store.AudioFile("matched1"));
    }

    [Fact]
    public async Task FailuresAreReportedAndCanBeRetried()
    {
        using var temp = new TempStorage();
        var server = new RangeServer([1, 2, 3]) { Refuse = HttpStatusCode.Forbidden };
        var store = new DownloadStore(temp.Storage, new HttpClient(server), () => true, new FakeResolver());

        store.Download(Song);
        await WaitUntil(() => store.State(Song) is DownloadState.Failed);
        Assert.Equal(AppErrorKind.Download, store.Failure?.Kind);

        server.Refuse = null;
        store.Download(Song);
        await WaitUntil(() => store.State(Song) is DownloadState.Downloaded);
    }

    [Fact]
    public async Task RemovingDeletesTheFiles()
    {
        using var temp = new TempStorage();
        var store = new DownloadStore(temp.Storage, new HttpClient(new RangeServer([1, 2, 3])), () => true, new FakeResolver());
        store.Download(Song);
        await WaitUntil(() => store.State(Song) is DownloadState.Downloaded);
        var audio = store.AudioFile("video1")!;

        store.Remove(Song);
        await store.FlushAsync();

        Assert.Empty(store.Songs);
        Assert.False(File.Exists(audio));
        Assert.IsType<DownloadState.None>(store.State(Song));
    }

    [Fact]
    public async Task NothingDownloadsOrPlaysWhileDownloadsAreOff()
    {
        using var temp = new TempStorage();
        var isEnabled = true;
        var store = new DownloadStore(temp.Storage, new HttpClient(new RangeServer([1, 2, 3])), () => isEnabled, new FakeResolver());
        store.Download(Song);
        await WaitUntil(() => store.State(Song) is DownloadState.Downloaded);

        isEnabled = false;

        Assert.False(store.CanDownload(Song));
        Assert.Null(store.AudioFile("video1"));
        Assert.Null(store.DownloadedTrack(Song));
        // Live streams can't be downloaded.
        isEnabled = true;
        Assert.False(store.CanDownload(Song with { Duration = null }));
    }
}
