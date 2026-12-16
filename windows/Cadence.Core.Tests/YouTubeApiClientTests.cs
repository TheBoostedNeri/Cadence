using System.Net;
using System.Text;
using Cadence.Core.Config;
using Cadence.Core.Models;
using Cadence.Core.Network;

namespace Cadence.Core.Tests;

public class YouTubeApiClientTests
{
    private sealed class FakeYouTube(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var (status, body) = answer(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static readonly AppConfig Config = new("test-key", "com.example.ios", AppConfig.DefaultApplicationId, null, null);

    /// <summary>A video as the API's /videos returns it. <paramref name="description"/> uses
    /// <c>\n</c> for line breaks, as in JSON.</summary>
    private static string Video(string id, string title, string channel, string description = "", string duration = "PT3M30S") =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            id,
            snippet = new
            {
                title,
                channelTitle = channel,
                description = description.Replace("\\n", "\n"),
                thumbnails = new
                {
                    medium = new { url = $"https://i.ytimg.com/{id}/mq.jpg" },
                    maxres = new { url = $"https://i.ytimg.com/{id}/max.jpg" },
                },
            },
            contentDetails = new { duration },
        });

    [Fact]
    public async Task SearchSendsTheKeyWithTheIosBundleIdAndPutsTheSongFirst()
    {
        var handler = new FakeYouTube(request => request.RequestUri!.AbsolutePath.EndsWith("/search")
            ? (HttpStatusCode.OK, """{"items":[{"id":{"videoId":"mv1"}},{"id":{"videoId":"au1"}},{"id":{"videoId":"other"}}]}""")
            : (HttpStatusCode.OK, "{\"items\":[" + string.Join(",",
                Video("other", "Someone Else - Different Song", "Someone Else"),
                Video("au1", "Song", "Artist - Topic", "Provided to YouTube by Label\\n\\nSong · Artist\\n\\nAlbum"),
                Video("mv1", "Artist - Song (Official Music Video)", "ArtistVEVO")) + "]}"));
        var client = new YouTubeApiClient(Config, new HttpClient(handler));

        var results = await client.SearchAsync("artist song");

        Assert.Equal(["au1", "mv1", "other"], results.Select(track => track.Id));
        var audio = results[0];
        Assert.Equal("Artist", audio.Artist);
        Assert.Equal("Album", audio.AlbumTitle);
        Assert.Equal(210, audio.Duration);
        Assert.Equal(VideoKind.Audio, audio.Kind);
        Assert.Equal("https://i.ytimg.com/au1/mq.jpg", audio.ArtworkUrl);
        Assert.True(results[1].IsMusicVideo);

        var search = handler.Requests[0];
        Assert.Equal("com.example.ios", search.Headers.GetValues("X-Ios-Bundle-Identifier").Single());
        Assert.Contains("key=test-key", search.RequestUri!.Query);
        Assert.Contains("q=artist%20song", search.RequestUri.Query);
        Assert.Contains("videoEmbeddable=true", search.RequestUri.Query);
    }

    [Fact]
    public async Task ASearchForAVideoKeepsYouTubesOrder()
    {
        var handler = new FakeYouTube(request => request.RequestUri!.AbsolutePath.EndsWith("/search")
            ? (HttpStatusCode.OK, """{"items":[{"id":{"videoId":"mv1"}},{"id":{"videoId":"au1"}}]}""")
            : (HttpStatusCode.OK, "{\"items\":[" + Video("au1", "Song", "Artist - Topic") + "," + Video("mv1", "Artist - Song (Official Video)", "Artist") + "]}"));
        var results = await new YouTubeApiClient(Config, new HttpClient(handler)).SearchAsync("artist song music video");
        Assert.Equal(["mv1", "au1"], results.Select(track => track.Id));
    }

    [Theory]
    [InlineData(403, """{"error":{"message":"Quota","errors":[{"reason":"quotaExceeded"}]}}""", AppErrorKind.QuotaExceeded)]
    [InlineData(400, """{"error":{"message":"API key not valid. Please pass a valid API key.","errors":[{"reason":"badRequest"}]}}""", AppErrorKind.InvalidApiKey)]
    [InlineData(403, """{"error":{"message":"Requests from this iOS client application <empty> are blocked.","errors":[{"reason":"forbidden"}]}}""", AppErrorKind.Forbidden)]
    [InlineData(500, "oops", AppErrorKind.Server)]
    public async Task MapsYouTubesErrors(int status, string body, AppErrorKind kind)
    {
        var handler = new FakeYouTube(_ => ((HttpStatusCode)status, body));
        var error = await Assert.ThrowsAsync<AppError>(() => new YouTubeApiClient(Config, new HttpClient(handler)).TrendingMusicAsync());
        Assert.Equal(kind, error.Kind);
    }

    [Fact]
    public async Task WithoutAKeyOrAccountItAsksForOne()
    {
        var handler = new FakeYouTube(_ => (HttpStatusCode.OK, "{}"));
        var client = new YouTubeApiClient(Config with { YouTubeApiKey = null }, new HttpClient(handler));
        var error = await Assert.ThrowsAsync<AppError>(() => client.TrendingMusicAsync());
        Assert.Equal(AppErrorKind.MissingApiKey, error.Kind);
        Assert.Empty(handler.Requests);
    }
}
