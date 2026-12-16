using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cadence.Core.Config;
using Cadence.Core.Models;
using Cadence.Core.Network;

namespace Cadence.Core.Auth;

/// <summary>Where the app keeps the signed-in account's tokens, encrypted: <see cref="OAuthTokens"/> as JSON.</summary>
public interface ITokenVault
{
    string? Load();
    void Save(string json);
    void Clear();
}

/// <summary>An OAuth client the app signs in with. Desktop clients come with a secret, which Google
/// doesn't treat as confidential in installed apps but still asks for.</summary>
public sealed record OAuthClient(string Id, string? Secret = null)
{
    /// <summary>The build's "Desktop app" client, or null when it has none.</summary>
    public static OAuthClient? From(AppConfig config) =>
        config.DesktopGoogleClientId is { } id ? new OAuthClient(id, config.DesktopGoogleClientSecret) : null;
}

/// <summary>
/// Google sign-in in the user's own browser: the OAuth 2.0 authorization code flow for installed
/// apps with PKCE (RFC 7636) and a <see cref="LoopbackRedirect"/>. Keeps the tokens in an
/// <see cref="ITokenVault"/>, refreshes them one at a time and signs out. Ported from
/// android/shared/.../auth/OAuthSession.kt and the desktop app's DesktopGoogleAuth.kt, so the
/// same "Desktop app" client (DESKTOP_GOOGLE_CLIENT_ID and its secret) works for both.
/// </summary>
public sealed class GoogleAccount : IAccessTokenProvider
{
    private readonly OAuthClient? _client;
    private readonly ITokenVault _vault;
    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private readonly TimeSpan _signInTimeout;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private OAuthTokens? _tokens;

    public GoogleAccount(OAuthClient? client, ITokenVault vault, HttpClient http, TimeProvider? time = null, TimeSpan? signInTimeout = null)
    {
        _client = client;
        _vault = vault;
        _http = http;
        _time = time ?? TimeProvider.System;
        _signInTimeout = signInTimeout ?? OAuthPolicy.SignInTimeout;
        try { _tokens = _vault.Load() is { } json ? OAuthTokens.FromJson(json) : null; }
        catch (Exception) { _tokens = null; }
    }

    /// <summary>The account was connected or disconnected. May be raised off the UI thread.</summary>
    public event Action? SignedInChanged;

    public bool IsSignedIn => _tokens is not null;

    /// <summary>False when the build has no client ID, so the app can't sign in.</summary>
    public bool IsConfigured => _client is not null;

    /// <summary>The setting a build needs for <see cref="IsConfigured"/>.</summary>
    public const string ClientIdSetting = "DESKTOP_GOOGLE_CLIENT_ID";

    /// <summary>
    /// Opens Google's consent page with <paramref name="openBrowser"/> and waits for the browser
    /// to come back. Throws <see cref="AppErrorKind.SignInCancelled"/> when the user says no,
    /// <paramref name="cancellation"/> fires, or nobody finishes within the sign-in timeout.
    /// </summary>
    public async Task SignInAsync(Func<Uri, Task<bool>> openBrowser, CancellationToken cancellation = default)
    {
        var client = _client ?? throw new AppError(AppErrorKind.MissingClientId);
        using var redirect = LoopbackRedirect.Start();
        var verifier = Pkce.RandomString();
        var state = Pkce.RandomString();
        var url = GoogleEndpoint.Authorize + "?" + FormEncode(new()
        {
            ["client_id"] = client.Id,
            ["redirect_uri"] = redirect.RedirectUri,
            ["response_type"] = "code",
            ["scope"] = GoogleScope.YouTube,
            ["code_challenge"] = Pkce.Challenge(verifier),
            ["code_challenge_method"] = "S256",
            ["state"] = state,
        });
        if (!await openBrowser(new Uri(url)))
        {
            throw new AppError(AppErrorKind.AuthorizationFailed, "Cadence couldn't open a browser to sign in with.");
        }

        IReadOnlyDictionary<string, string> callback;
        using (var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
        {
            waiting.CancelAfter(_signInTimeout);
            try { callback = await redirect.WaitAsync(waiting.Token); }
            catch (OperationCanceledException) { throw new AppError(AppErrorKind.SignInCancelled); }
        }
        if (callback.TryGetValue("error", out var error))
        {
            throw error == "access_denied"
                ? new AppError(AppErrorKind.SignInCancelled)
                : new AppError(AppErrorKind.AuthorizationFailed, error);
        }
        if (!callback.TryGetValue("state", out var returnedState) || returnedState != state || !callback.TryGetValue("code", out var code))
        {
            throw new AppError(AppErrorKind.AuthorizationFailed, "The sign-in response couldn't be verified.");
        }
        var response = await RequestTokenAsync(client, new()
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirect.RedirectUri,
            ["code_verifier"] = verifier,
        }, cancellation);
        var refreshToken = response.RefreshToken
            ?? throw new AppError(AppErrorKind.AuthorizationFailed, "Google didn't grant offline access.");
        Save(Tokens(response, refreshToken));
    }

    public async Task SignOutAsync()
    {
        var refreshToken = _tokens?.RefreshToken;
        ClearSession();
        if (refreshToken is null) return;
        // Best effort: revoking also removes the app from the user's Google account permissions.
        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = refreshToken });
            using var _ = await _http.PostAsync(GoogleEndpoint.Revoke, content);
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
        }
    }

    // Tokens

    /// <summary>A current access token, refreshing it if needed, or null when no account is connected.</summary>
    public async Task<string?> ValidAccessTokenAsync(CancellationToken cancellation)
    {
        var current = _tokens;
        if (current is null) return null;
        if (current.ExpiresAt > _time.GetUtcNow()) return current.AccessToken;
        return (await RefreshedTokensAsync(current, cancellation)).AccessToken;
    }

    public async Task RefreshAccessTokenAsync(CancellationToken cancellation)
    {
        if (_tokens is { } current) await RefreshedTokensAsync(current, cancellation);
    }

    /// <summary>One refresh at a time; requests that waited use the token it got.</summary>
    private async Task<OAuthTokens> RefreshedTokensAsync(OAuthTokens stale, CancellationToken cancellation)
    {
        await _refreshLock.WaitAsync(cancellation);
        try
        {
            var current = _tokens ?? throw new AppError(AppErrorKind.SignInRequired);
            if (!ReferenceEquals(current, stale) && current.ExpiresAt > _time.GetUtcNow()) return current;
            var client = _client ?? throw new AppError(AppErrorKind.SignInRequired);
            try
            {
                var response = await RequestTokenAsync(client, new()
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = current.RefreshToken,
                }, cancellation);
                var refreshed = Tokens(response, response.RefreshToken ?? current.RefreshToken);
                Save(refreshed);
                return refreshed;
            }
            catch (AppError error) when (error.Kind == AppErrorKind.SessionExpired)
            {
                ClearSession();
                throw;
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<TokenResponse> RequestTokenAsync(OAuthClient client, Dictionary<string, string> parameters, CancellationToken cancellation)
    {
        parameters["client_id"] = client.Id;
        if (client.Secret is { } secret) parameters["client_secret"] = secret;
        string body;
        HttpStatusCode status;
        try
        {
            using var content = new FormUrlEncodedContent(parameters);
            using var response = await _http.PostAsync(GoogleEndpoint.Token, content, cancellation);
            status = response.StatusCode;
            body = await response.Content.ReadAsStringAsync(cancellation);
        }
        catch (HttpRequestException error)
        {
            throw new AppError(error.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
                ? AppErrorKind.Offline : AppErrorKind.Network, error.Message);
        }
        catch (TaskCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new AppError(AppErrorKind.Network, "Google took too long to answer.");
        }

        TokenResponse? json = null;
        try { json = JsonSerializer.Deserialize(body, AuthJson.Default.TokenResponse); }
        catch (JsonException) { }
        if ((int)status is < 200 or > 299)
        {
            if (json?.Error == "invalid_grant") throw new AppError(AppErrorKind.SessionExpired);
            throw new AppError(AppErrorKind.AuthorizationFailed,
                NonEmpty(json?.ErrorDescription) ?? NonEmpty(json?.Error) ?? $"Google returned status {(int)status}.");
        }
        if (json?.AccessToken is null) throw new AppError(AppErrorKind.Decoding);
        return json;
    }

    private OAuthTokens Tokens(TokenResponse response, string refreshToken) => new(
        response.AccessToken!,
        refreshToken,
        (_time.GetUtcNow() + TimeSpan.FromSeconds(response.ExpiresIn) - OAuthPolicy.ExpiryLeeway).ToUnixTimeMilliseconds());

    private void Save(OAuthTokens tokens)
    {
        var wasSignedIn = IsSignedIn;
        _tokens = tokens;
        // If storing fails the session still works until the app quits.
        try { _vault.Save(tokens.ToJson()); }
        catch (Exception) { }
        if (!wasSignedIn) SignedInChanged?.Invoke();
    }

    private void ClearSession()
    {
        var wasSignedIn = IsSignedIn;
        _tokens = null;
        try { _vault.Clear(); }
        catch (Exception) { }
        if (wasSignedIn) SignedInChanged?.Invoke();
    }

    private static string? NonEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static string FormEncode(Dictionary<string, string> parameters) =>
        string.Join("&", parameters.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));

    internal sealed class TokenResponse
    {
        [JsonPropertyName("access_token")] public string? AccessToken { get; init; }
        [JsonPropertyName("refresh_token")] public string? RefreshToken { get; init; }
        [JsonPropertyName("expires_in")] public long ExpiresIn { get; init; }
        [JsonPropertyName("error")] public string? Error { get; init; }
        [JsonPropertyName("error_description")] public string? ErrorDescription { get; init; }
    }
}

/// <summary>The signed-in account's tokens, as the vault keeps them: the same JSON as the Kotlin apps.</summary>
public sealed record OAuthTokens(
    [property: JsonPropertyName("accessToken")] string AccessToken,
    [property: JsonPropertyName("refreshToken")] string RefreshToken,
    [property: JsonPropertyName("expiresAtMillis")] long ExpiresAtMillis)
{
    [JsonIgnore]
    public DateTimeOffset ExpiresAt => DateTimeOffset.FromUnixTimeMilliseconds(ExpiresAtMillis);

    public string ToJson() => JsonSerializer.Serialize(this, AuthJson.Default.OAuthTokens);

    public static OAuthTokens? FromJson(string json)
    {
        try
        {
            var tokens = JsonSerializer.Deserialize(json, AuthJson.Default.OAuthTokens);
            return tokens is { AccessToken.Length: > 0, RefreshToken.Length: > 0 } ? tokens : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>The account's JSON, generated at build time so trimming the published app keeps it working.</summary>
[JsonSerializable(typeof(OAuthTokens))]
[JsonSerializable(typeof(GoogleAccount.TokenResponse))]
internal sealed partial class AuthJson : JsonSerializerContext;

/// <summary>Proof Key for Code Exchange (RFC 7636).</summary>
internal static class Pkce
{
    public static string RandomString() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
