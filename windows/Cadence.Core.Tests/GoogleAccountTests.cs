using System.Net;
using System.Security.Cryptography;
using System.Text;
using Cadence.Core.Auth;
using Cadence.Core.Config;
using Cadence.Core.Models;
using Cadence.Core.Network;

namespace Cadence.Core.Tests;

public class GoogleAccountTests
{
    private sealed class MemoryVault(string? json = null) : ITokenVault
    {
        public string? Json { get; private set; } = json;
        public string? Load() => Json;
        public void Save(string json) => Json = json;
        public void Clear() => Json = null;
    }

    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Google's token, revoke and YouTube endpoints, answering from <paramref name="answer"/>.</summary>
    private sealed class FakeGoogle(Func<string, Dictionary<string, string>, (HttpStatusCode, string)> answer, Task? gate = null) : HttpMessageHandler
    {
        public List<(string Url, Dictionary<string, string> Form, string? Authorization)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var form = new Dictionary<string, string>();
            if (request.Content is not null)
            {
                foreach (var pair in (await request.Content.ReadAsStringAsync(cancellationToken)).Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = pair.Split('=', 2);
                    form[WebUtility.UrlDecode(parts[0])] = WebUtility.UrlDecode(parts[1]);
                }
            }
            if (gate is not null) await gate.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            var url = request.RequestUri!.GetLeftPart(UriPartial.Path);
            lock (Requests) Requests.Add((request.RequestUri.ToString(), form, request.Headers.Authorization?.ToString()));
            var (status, body) = answer(url, form);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static readonly OAuthClient Client = new("desktop-id.apps.googleusercontent.com", "desktop-secret");
    private static readonly DateTimeOffset Start = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);

    private static Dictionary<string, string> Query(Uri uri) => uri.Query.TrimStart('?').Split('&')
        .Select(pair => pair.Split('=', 2))
        .ToDictionary(parts => Uri.UnescapeDataString(parts[0]), parts => Uri.UnescapeDataString(parts[1]));

    /// <summary>A browser that comes back to the redirect with <paramref name="parameters"/>,
    /// after asking for a favicon as browsers do.</summary>
    private static Func<Uri, Task<bool>> Browser(Func<Dictionary<string, string>, string> parameters, List<string> pages, List<Uri>? opened = null) => url =>
    {
        opened?.Add(url);
        var query = Query(url);
        _ = Task.Run(async () =>
        {
            using var browser = new HttpClient();
            var favicon = await browser.GetAsync(query["redirect_uri"] + "/favicon.ico");
            pages.Add($"{(int)favicon.StatusCode}");
            var page = await browser.GetAsync(query["redirect_uri"] + "/?" + parameters(query));
            pages.Add($"{(int)page.StatusCode} {await page.Content.ReadAsStringAsync()}");
        });
        return Task.FromResult(true);
    };

    private static (HttpStatusCode, string) Tokens(string accessToken, string? refreshToken = null) =>
        (HttpStatusCode.OK, $$"""{"access_token":"{{accessToken}}","expires_in":3599,"token_type":"Bearer"{{(refreshToken is null ? "" : $",\"refresh_token\":\"{refreshToken}\"")}}}""");

    [Fact]
    public async Task SignInSendsTheBrowserToGoogleAndTradesTheCodeWithPkce()
    {
        var google = new FakeGoogle((_, form) => form["grant_type"] == "authorization_code" ? Tokens("access-1", "refresh-1") : (HttpStatusCode.BadRequest, "{}"));
        var vault = new MemoryVault();
        var time = new ManualTime(Start);
        var account = new GoogleAccount(Client, vault, new HttpClient(google), time);
        var changes = 0;
        account.SignedInChanged += () => changes += 1;
        var pages = new List<string>();
        var opened = new List<Uri>();

        await account.SignInAsync(Browser(query => $"state={Uri.EscapeDataString(query["state"])}&code=4%2Fcode&scope=youtube", pages, opened));

        var authorize = Query(opened.Single());
        Assert.StartsWith(GoogleEndpoint.Authorize + "?", opened[0].ToString());
        Assert.Equal(Client.Id, authorize["client_id"]);
        Assert.Matches(@"^http://127\.0\.0\.1:\d+$", authorize["redirect_uri"]);
        Assert.Equal("code", authorize["response_type"]);
        Assert.Equal(GoogleScope.YouTube, authorize["scope"]);
        Assert.Equal("S256", authorize["code_challenge_method"]);

        var exchange = google.Requests.Single();
        Assert.Equal(GoogleEndpoint.Token, exchange.Url);
        Assert.Equal("4/code", exchange.Form["code"]);
        Assert.Equal(authorize["redirect_uri"], exchange.Form["redirect_uri"]);
        Assert.Equal(Client.Id, exchange.Form["client_id"]);
        Assert.Equal("desktop-secret", exchange.Form["client_secret"]);
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(exchange.Form["code_verifier"])))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(authorize["code_challenge"], challenge);

        Assert.True(account.IsSignedIn);
        Assert.Equal(1, changes);
        Assert.Equal("access-1", await account.ValidAccessTokenAsync(default));
        var stored = OAuthTokens.FromJson(vault.Json!);
        Assert.Equal(new OAuthTokens("access-1", "refresh-1", (Start + TimeSpan.FromSeconds(3599) - OAuthPolicy.ExpiryLeeway).ToUnixTimeMilliseconds()), stored);

        await WaitFor(() => pages.Count == 2);
        Assert.Equal("404", pages[0]);
        Assert.StartsWith("200 ", pages[1]);
        Assert.Contains("Cadence is connected to your YouTube account", pages[1]);
    }

    [Fact]
    public async Task ARedirectWithAnotherStateIsRefused()
    {
        var google = new FakeGoogle((_, _) => Tokens("access-1", "refresh-1"));
        var account = new GoogleAccount(Client, new MemoryVault(), new HttpClient(google));
        var error = await Assert.ThrowsAsync<AppError>(() => account.SignInAsync(Browser(_ => "state=forged&code=abc", [])));
        Assert.Equal(AppErrorKind.AuthorizationFailed, error.Kind);
        Assert.Equal("The sign-in response couldn't be verified.", error.Message);
        Assert.Empty(google.Requests);
        Assert.False(account.IsSignedIn);
    }

    [Fact]
    public async Task SayingNoCancelsAndOtherErrorsFail()
    {
        var google = new FakeGoogle((_, _) => Tokens("access-1", "refresh-1"));
        var account = new GoogleAccount(Client, new MemoryVault(), new HttpClient(google));
        var pages = new List<string>();

        var denied = await Assert.ThrowsAsync<AppError>(() => account.SignInAsync(Browser(_ => "error=access_denied", pages)));
        Assert.Equal(AppErrorKind.SignInCancelled, denied.Kind);
        await WaitFor(() => pages.Count == 2);
        Assert.Contains("wasn't connected", pages[1]);

        var failed = await Assert.ThrowsAsync<AppError>(() => account.SignInAsync(Browser(_ => "error=invalid_scope", [])));
        Assert.Equal(AppErrorKind.AuthorizationFailed, failed.Kind);
        Assert.Equal("invalid_scope", failed.Message);
    }

    [Fact]
    public async Task ASignInNobodyFinishesGivesUp()
    {
        var account = new GoogleAccount(Client, new MemoryVault(), new HttpClient(new FakeGoogle((_, _) => Tokens("a", "r"))),
            signInTimeout: TimeSpan.FromMilliseconds(300));
        var error = await Assert.ThrowsAsync<AppError>(() => account.SignInAsync(_ => Task.FromResult(true)));
        Assert.Equal(AppErrorKind.SignInCancelled, error.Kind);

        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var cancelled = await Assert.ThrowsAsync<AppError>(() =>
            new GoogleAccount(Client, new MemoryVault(), new HttpClient()).SignInAsync(_ => Task.FromResult(true), cancel.Token));
        Assert.Equal(AppErrorKind.SignInCancelled, cancelled.Kind);
    }

    [Fact]
    public async Task WithoutABrowserOrAClientItSaysWhy()
    {
        var noBrowser = await Assert.ThrowsAsync<AppError>(() =>
            new GoogleAccount(Client, new MemoryVault(), new HttpClient()).SignInAsync(_ => Task.FromResult(false)));
        Assert.Equal("Cadence couldn't open a browser to sign in with.", noBrowser.Message);

        var account = new GoogleAccount(null, new MemoryVault(), new HttpClient());
        Assert.False(account.IsConfigured);
        var noClient = await Assert.ThrowsAsync<AppError>(() => account.SignInAsync(_ => Task.FromResult(true)));
        Assert.Equal(AppErrorKind.MissingClientId, noClient.Kind);
        Assert.Equal("Account Connection Not Set Up", noClient.Title);
        Assert.Equal(OAuthClient.From(new AppConfig(null, "b", "a", "id", "secret")), new OAuthClient("id", "secret"));
        Assert.Null(OAuthClient.From(new AppConfig(null, "b", "a", null, "secret")));
    }

    [Fact]
    public async Task AnExpiredTokenIsRefreshedOnceForEveryoneWaiting()
    {
        var time = new ManualTime(Start);
        var vault = new MemoryVault(new OAuthTokens("old", "refresh-1", Start.AddMinutes(-1).ToUnixTimeMilliseconds()).ToJson());
        var release = new TaskCompletionSource();
        var google = new FakeGoogle((_, form) =>
            form["grant_type"] == "refresh_token" && form["refresh_token"] == "refresh-1" ? Tokens("access-2") : (HttpStatusCode.BadRequest, "{}"),
            release.Task);
        var account = new GoogleAccount(Client, vault, new HttpClient(google), time);
        Assert.True(account.IsSignedIn);

        var first = account.ValidAccessTokenAsync(default);
        var second = account.ValidAccessTokenAsync(default);
        release.SetResult();
        Assert.All(await Task.WhenAll(first, second), token => Assert.Equal("access-2", token));
        Assert.Single(google.Requests);
        // Google didn't send a new refresh token, so the old one stays.
        Assert.Equal("refresh-1", OAuthTokens.FromJson(vault.Json!)!.RefreshToken);
        Assert.Equal("access-2", await account.ValidAccessTokenAsync(default));
        Assert.Single(google.Requests);
    }

    [Fact]
    public async Task ARevokedRefreshTokenSignsOut()
    {
        var vault = new MemoryVault(new OAuthTokens("old", "refresh-1", Start.AddMinutes(-1).ToUnixTimeMilliseconds()).ToJson());
        var google = new FakeGoogle((_, _) => (HttpStatusCode.BadRequest, """{"error":"invalid_grant","error_description":"Token has been expired or revoked."}"""));
        var account = new GoogleAccount(Client, vault, new HttpClient(google), new ManualTime(Start));
        var changes = 0;
        account.SignedInChanged += () => changes += 1;

        var error = await Assert.ThrowsAsync<AppError>(() => account.ValidAccessTokenAsync(default));
        Assert.Equal(AppErrorKind.SessionExpired, error.Kind);
        Assert.False(account.IsSignedIn);
        Assert.Null(vault.Json);
        Assert.Equal(1, changes);
        Assert.Null(await account.ValidAccessTokenAsync(default));
    }

    [Fact]
    public async Task SigningOutForgetsTheTokensAndRevokesThem()
    {
        var vault = new MemoryVault(new OAuthTokens("access-1", "refresh-1", Start.AddHours(1).ToUnixTimeMilliseconds()).ToJson());
        var google = new FakeGoogle((_, _) => (HttpStatusCode.OK, "{}"));
        var account = new GoogleAccount(Client, vault, new HttpClient(google), new ManualTime(Start));

        await account.SignOutAsync();

        Assert.False(account.IsSignedIn);
        Assert.Null(vault.Json);
        var revoke = google.Requests.Single();
        Assert.Equal(GoogleEndpoint.Revoke, revoke.Url);
        Assert.Equal("refresh-1", revoke.Form["token"]);
    }

    [Fact]
    public void ReadsTokensTheKotlinAppsStoredAndIgnoresJunk()
    {
        var tokens = OAuthTokens.FromJson("""{"accessToken":"a","refreshToken":"r","expiresAtMillis":1797411600000}""");
        Assert.Equal(new OAuthTokens("a", "r", 1797411600000), tokens);
        Assert.Null(OAuthTokens.FromJson("not json"));
        Assert.Null(OAuthTokens.FromJson("""{"accessToken":"a"}"""));
        Assert.False(new GoogleAccount(Client, new MemoryVault("garbage"), new HttpClient()).IsSignedIn);
    }

    [Theory]
    [InlineData("/?code=4%2Fabc&state=x+y", "4/abc", "x y")]
    [InlineData("/?error=access_denied", null, null)]
    public void ParsesTheRedirect(string target, string? code, string? state)
    {
        var parameters = LoopbackRedirect.Parse(target)!;
        Assert.Equal(code, parameters.GetValueOrDefault("code"));
        Assert.Equal(state, parameters.GetValueOrDefault("state"));
        Assert.Null(LoopbackRedirect.Parse("/favicon.ico"));
    }

    [Fact]
    public async Task ASignedInAccountsRequestsUseItsTokenNotTheKey()
    {
        var vault = new MemoryVault(new OAuthTokens("access-1", "refresh-1", Start.AddHours(1).ToUnixTimeMilliseconds()).ToJson());
        var google = new FakeGoogle((_, _) => (HttpStatusCode.OK, """
            {"items":[{"snippet":{"title":"Ada Lovelace &amp; Co","thumbnails":{"default":{"url":"https://yt3.example/d.jpg"},"medium":{"url":"https://yt3.example/m.jpg"}}}}]}
            """));
        var http = new HttpClient(google);
        var account = new GoogleAccount(Client, vault, http, new ManualTime(Start));
        var youtube = new YouTubeApiClient(new AppConfig("key", "com.example.ios", "app", Client.Id, null), http, account);

        var channel = await youtube.MyChannelAsync();

        Assert.Equal(new ChannelProfile("Ada Lovelace & Co", "https://yt3.example/m.jpg"), channel);
        Assert.Equal("Ada", await youtube.ProfileFirstNameAsync());
        var request = google.Requests[0];
        Assert.Equal("Bearer access-1", request.Authorization);
        Assert.DoesNotContain("key=", request.Url);
        Assert.Contains("mine=true", request.Url);

        await account.SignOutAsync();
        var signedOut = await Assert.ThrowsAsync<AppError>(() => youtube.MyChannelAsync());
        Assert.Equal(AppErrorKind.SignInRequired, signedOut.Kind);
        Assert.Null(await youtube.ProfileFirstNameAsync());
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
