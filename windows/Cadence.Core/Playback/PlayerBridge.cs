using System.Globalization;
using System.Text.Json;
using Cadence.Core.Config;

namespace Cadence.Core.Playback;

/// <summary><c>YT.PlayerState</c> values.</summary>
public enum PlayerState
{
    Unstarted = -1,
    Ended = 0,
    Playing = 1,
    Paused = 2,
    Buffering = 3,
    Cued = 5,
}

/// <summary>A message the player page sends back.</summary>
public abstract record PlayerMessage
{
    public sealed record Ready : PlayerMessage;
    public sealed record StateChange(PlayerState State) : PlayerMessage;
    public sealed record Progress(double Current, double Duration) : PlayerMessage;
    public sealed record Error(int Code) : PlayerMessage;
    public sealed record ApiLoadFailed : PlayerMessage;
}

/// <summary>
/// The JavaScript side of the embedded YouTube IFrame player and the messages it sends back: the
/// same page as the iPhone and Android apps' PlayerBridge. Here it posts through WebView2's
/// <c>chrome.webview.postMessage</c>.
/// </summary>
public static class PlayerBridge
{
    /// <summary>The page the player is served as, under <see cref="AppConfig.PlayerOrigin"/>.</summary>
    public const string PageName = "player.html";

    public const string Play = "player.playVideo();";
    public const string Pause = "player.pauseVideo();";

    public static string Seek(double seconds) =>
        string.Create(CultureInfo.InvariantCulture, $"player.seekTo({seconds}, true);");

    public static string SetVolume(int percent) =>
        string.Create(CultureInfo.InvariantCulture, $"player.setVolume({Math.Clamp(percent, 0, 100)});");

    /// <summary><paramref name="videoId"/> must pass <see cref="IsValidVideoId"/> first; it is inserted into JavaScript.</summary>
    public static string Load(string videoId, bool autoplay, double startingAt = 0)
    {
        if (!IsValidVideoId(videoId)) throw new ArgumentException("Not a YouTube video ID.", nameof(videoId));
        var function = autoplay ? "loadVideoById" : "cueVideoById";
        return string.Create(CultureInfo.InvariantCulture, $"player.{function}({{ videoId: '{videoId}', startSeconds: {startingAt} }});");
    }

    public static bool IsValidVideoId(string videoId) =>
        videoId.Length > 0 && videoId.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    public static PlayerMessage? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var body = document.RootElement;
            if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("event", out var eventName)) return null;
            body.TryGetProperty("data", out var data);
            return eventName.GetString() switch
            {
                "ready" => new PlayerMessage.Ready(),
                "state" when data.ValueKind == JsonValueKind.Number && Enum.IsDefined(typeof(PlayerState), data.GetInt32()) =>
                    new PlayerMessage.StateChange((PlayerState)data.GetInt32()),
                "progress" when data.ValueKind == JsonValueKind.Object => new PlayerMessage.Progress(
                    Number(data, "current"), Number(data, "duration")),
                "error" when data.ValueKind == JsonValueKind.Number => new PlayerMessage.Error(data.GetInt32()),
                "apiLoadFailed" => new PlayerMessage.ApiLoadFailed(),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static double Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;

    /// <summary>Hosts the official player with YouTube's own controls and captions hidden; the
    /// app draws native ones.</summary>
    public static string Html(string origin)
    {
        var progressInterval = (int)(PlaybackPolicy.ProgressInterval * 1_000);
        return $$"""
            <!DOCTYPE html>
            <html>
            <head>
            <meta name="viewport" content="width=device-width, initial-scale=1, maximum-scale=1, user-scalable=no">
            <style>
              html, body { margin: 0; padding: 0; width: 100%; height: 100%; background: #000; overflow: hidden; }
              #player { position: absolute; top: 0; left: 0; width: 100%; height: 100%; }
            </style>
            </head>
            <body>
            <div id="player"></div>
            <script>
              var player = null;
              var progressTimer = null;

              function post(event, data) {
                window.chrome.webview.postMessage(JSON.stringify({ event: event, data: data }));
              }

              function postProgress() {
                if (!player || !player.getCurrentTime) { return; }
                post('progress', {
                  current: player.getCurrentTime() || 0,
                  duration: player.getDuration() || 0
                });
              }

              function setProgressUpdates(enabled) {
                if (progressTimer) { clearInterval(progressTimer); progressTimer = null; }
                if (enabled) { progressTimer = setInterval(postProgress, {{progressInterval}}); }
              }

              function onYouTubeIframeAPIReady() {
                player = new YT.Player('player', {
                  width: '100%',
                  height: '100%',
                  playerVars: {
                    playsinline: 1,
                    controls: 0,
                    rel: 0,
                    fs: 0,
                    cc_load_policy: 0,
                    iv_load_policy: 3, // hide video annotations
                    origin: '{{origin}}',
                    widget_referrer: '{{origin}}'
                  },
                  events: {
                    onReady: function () { post('ready', null); },
                    onStateChange: function (event) {
                      setProgressUpdates(event.data === YT.PlayerState.PLAYING);
                      // Captions YouTube turns on by itself; the app has its own lyrics.
                      if (event.data === YT.PlayerState.PLAYING && player.unloadModule) {
                        try { player.unloadModule('captions'); player.unloadModule('cc'); } catch (e) {}
                      }
                      postProgress();
                      post('state', event.data);
                    },
                    onError: function (event) { post('error', event.data); }
                  }
                });
              }
            </script>
            <script src="{{GoogleEndpoint.IframeApi}}"
                    onerror="post('apiLoadFailed', null)"></script>
            </body>
            </html>
            """;
    }
}
