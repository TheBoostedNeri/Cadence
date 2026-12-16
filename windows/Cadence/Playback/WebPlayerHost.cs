using System.Text;
using Cadence.Core.Config;
using Cadence.Core.Playback;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Cadence.Playback;

/// <summary>
/// Hosts YouTube's IFrame player in a WebView2. The page is served from
/// https://com.nerijus.cadence/player.html, the origin the Android and iPhone apps use, so YouTube
/// sees the same embedding site; requests for that host never reach the network.
/// </summary>
public sealed class WebPlayerHost(AppConfig config) : IPlayerPage
{
    private WebView2? _view;
    private CoreWebView2Environment? _environment;
    private bool _isLoadRequested;

    /// <summary>A message the page posted, on the UI thread.</summary>
    public event Action<PlayerMessage>? MessageReceived;

    /// <summary>The page's browser process went away.</summary>
    public event Action? PageLost;

    private string PageUrl => $"{config.PlayerOrigin}/{PlayerBridge.PageName}";

    /// <summary>Gives the host its WebView2 and gets Chromium ready.</summary>
    public async Task AttachAsync(WebView2 view, string userDataFolder)
    {
        _view = view;
        var options = new CoreWebView2EnvironmentOptions
        {
            // Songs start without a click in the page, and Windows' media keys reach Cadence's
            // own media controls, not a session Chromium would make for YouTube's frame.
            AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required --disable-features=HardwareMediaKeyHandling",
        };
        _environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, userDataFolder, options);
        await view.EnsureCoreWebView2Async(_environment);
        var core = view.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.AddWebResourceRequestedFilter($"{config.PlayerOrigin}/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnWebResourceRequested;
        core.WebMessageReceived += OnWebMessageReceived;
        core.ProcessFailed += (_, _) => PageLost?.Invoke();
        // YouTube's links (the logo, "Watch on YouTube") open in the browser, not in the player.
        core.NewWindowRequested += (sender, args) =>
        {
            args.Handled = true;
            if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            {
                _ = Windows.System.Launcher.LaunchUriAsync(uri);
            }
        };
        if (_isLoadRequested) core.Navigate(PageUrl);
    }

    public void LoadPage()
    {
        _isLoadRequested = true;
        _view?.CoreWebView2?.Navigate(PageUrl);
    }

    public void Evaluate(string script)
    {
        _ = _view?.CoreWebView2?.ExecuteScriptAsync(script);
    }

    private void OnWebResourceRequested(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        if (_environment is null) return;
        var path = new Uri(args.Request.Uri).AbsolutePath;
        if (path == $"/{PlayerBridge.PageName}")
        {
            var bytes = Encoding.UTF8.GetBytes(PlayerBridge.Html(config.PlayerOrigin));
            var stream = new MemoryStream(bytes).AsRandomAccessStream();
            args.Response = _environment.CreateWebResourceResponse(stream, 200, "OK", "Content-Type: text/html; charset=utf-8");
        }
        else
        {
            args.Response = _environment.CreateWebResourceResponse(null, 404, "Not Found", "");
        }
    }

    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        // Only the player page may talk to the app.
        if (!args.Source.StartsWith(config.PlayerOrigin + "/", StringComparison.OrdinalIgnoreCase)) return;
        string json;
        try { json = args.TryGetWebMessageAsString(); }
        catch (ArgumentException) { return; }
        if (PlayerBridge.Parse(json) is { } message) MessageReceived?.Invoke(message);
    }
}
