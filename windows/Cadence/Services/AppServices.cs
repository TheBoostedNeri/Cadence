using System.Reflection;
using Cadence.Core.Auth;
using Cadence.Core.Config;
using Cadence.Core.Network;
using Cadence.Core.Playback;
using Cadence.Playback;

namespace Cadence.Services;

/// <summary>The app's long-lived objects, made once at launch.</summary>
public static class AppServices
{
    public static AppConfig Config { get; } = LoadConfig();

    public static HttpClient Http { get; } = new() { Timeout = NetworkPolicy.Timeout };

    /// <summary>Where the app keeps its files: %LOCALAPPDATA%\Cadence.</summary>
    public static string LocalDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cadence");

    /// <summary>The connected YouTube account, signed in through the browser with the build's
    /// "Desktop app" OAuth client.</summary>
    public static GoogleAccount Account { get; } = new(
        OAuthClient.From(Config),
        new DpapiTokenVault(Path.Combine(LocalDirectory, "GoogleAccount.dat")),
        Http);

    public static YouTubeApiClient YouTube { get; } = new(Config, Http, Account);

    /// <summary>The page that hosts YouTube's player. Its WebView2 is set by the main window.</summary>
    public static WebPlayerHost PlayerHost { get; } = new(Config);

    public static PlayerController Player { get; } = new(PlayerHost);

    public static string Version { get; } =
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "dev";

    /// <summary>The build embeds Config/Base.xcconfig and, when present, Config/Secrets.xcconfig.</summary>
    private static AppConfig LoadConfig()
    {
        var assembly = Assembly.GetExecutingAssembly();
        string Read(string name)
        {
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null) return "";
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        return AppConfig.Parse(Read("Base.xcconfig"), Read("Secrets.xcconfig"));
    }
}
