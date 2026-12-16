using System.Reflection;
using Cadence.Core.Auth;
using Cadence.Core.Catalog;
using Cadence.Core.Config;
using Cadence.Core.Downloads;
using Cadence.Core.Library;
using Cadence.Core.Lyrics;
using Cadence.Core.Network;
using Cadence.Core.Playback;
using Cadence.Core.Storage;
using Cadence.Core.Updates;
using Cadence.Playback;

namespace Cadence.Services;

/// <summary>The app's long-lived objects, made once at launch, like the Kotlin apps' AppContainer.</summary>
public static class AppServices
{
    public static AppConfig Config { get; } = LoadConfig();

    public static HttpClient Http { get; } = new() { Timeout = NetworkPolicy.Timeout };

    /// <summary>Where the app keeps its files: %LOCALAPPDATA%\Cadence.</summary>
    public static string LocalDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cadence");

    public static IStorage Storage { get; } = new FileStorage(LocalDirectory);

    public static AppSettings Settings { get; } = new(Storage);

    /// <summary>The connected YouTube account, signed in through the browser with the build's
    /// "Desktop app" OAuth client.</summary>
    public static GoogleAccount Account { get; } = new(
        OAuthClient.From(Config),
        new DpapiTokenVault(Path.Combine(LocalDirectory, "GoogleAccount.dat")),
        Http);

    public static YouTubeApiClient YouTube { get; } = new(Config, Http, Account);

    public static CatalogBrowser Catalog { get; } = new(new AppleCatalogClient(Http));

    public static YouTubeMatcher Matcher { get; } = new(Storage, YouTube);

    public static SongVersions Versions { get; } = new(Storage, YouTube);

    public static LibraryStore Library { get; } = new(YouTube, Matcher);

    public static YouTubeLikes Likes { get; } = new(YouTube, () => Account.IsSignedIn);

    public static RecentsStore Recents { get; } = new(Storage);

    public static string Version { get; } =
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "dev";

    public static LyricsService Lyrics { get; } = MakeLyrics();

    /// <summary>Experimental, unofficial downloads of YouTube songs for offline listening.</summary>
    public static DownloadStore Downloads { get; } = MakeDownloads();

    private static DownloadStore MakeDownloads()
    {
        // Downloads take minutes; the app's timeout is for API calls.
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        return new DownloadStore(Storage, http, () => Settings.IsDownloadsEnabled, new YouTubeAudioResolver(http))
        {
            MatchYouTubeVideo = track => Matcher.MatchAsync(track),
            FindLyrics = track => Lyrics.LyricsAsync(track, track.Duration),
        };
    }

    private static LyricsService MakeLyrics() => new(Storage, Http, Version)
    {
        // Lyrics saved with a download show offline.
        SavedLyrics = videoId => Settings.IsDownloadsEnabled ? Downloads.SavedLyrics(videoId) : null,
    };

    /// <summary>Where the installer puts the app, per user: %LOCALAPPDATA%\Programs\Cadence. Apart
    /// from <see cref="LocalDirectory"/>, so updating the app never touches its data.</summary>
    public static string InstallDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Cadence");

    public static WindowsUpdater Updates { get; } = MakeUpdates();

    private static WindowsUpdater MakeUpdates()
    {
        var directory = Path.Combine(LocalDirectory, "Updates");
        var executable = Environment.ProcessPath;
        return new WindowsUpdater(Version, new HttpClient { Timeout = TimeSpan.FromMinutes(30) }, directory,
            WindowsUpdater.IsInstalledCopy(executable, InstallDirectory))
        {
            StartInstaller = installer => WindowsUpdater.RunPowerShell(WindowsUpdater.InstallerScript(
                Environment.ProcessId, installer, Path.Combine(directory, "install.log"), executable!)),
            Restart = () => App.MainWindow?.DispatcherQueue.TryEnqueue(() => App.MainWindow?.Close()),
            OpenPage = url => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(url)),
        };
    }

    /// <summary>The page that hosts YouTube's player. Its WebView2 is set by the main window.</summary>
    public static WebPlayerHost PlayerHost { get; } = new(Config);

    public static PlayerController Player { get; } = MakePlayer();

    private static PlayerController MakePlayer()
    {
        var player = new PlayerController(
            PlayerHost,
            new AudioFilePlayer(Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()),
            isBackgroundPlayEnabled: () => Settings.IsBackgroundPlayEnabled,
            isAutoplayEnabled: Settings.IsAutoplayEnabled,
            saveAutoplay: enabled => Settings.IsAutoplayEnabled = enabled)
        {
            MatchYouTubeVideo = Matcher.MatchAsync,
            FindOtherVersion = Versions.OtherVersionAsync,
            FindAutoplayTracks = Catalog.AutoplayTracksAsync,
            DownloadedAudio = Downloads.AudioFile,
            DownloadedTrack = Downloads.DownloadedTrack,
        };
        player.TrackStarted += Recents.Record;
        return player;
    }

    /// <summary>Signing out forgets what belonged to the old account.</summary>
    static AppServices()
    {
        Account.SignedInChanged += () =>
        {
            if (Account.IsSignedIn) return;
            App.MainWindow?.DispatcherQueue.TryEnqueue(() =>
            {
                Library.Reset();
                Likes.Reset();
            });
        };
    }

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
