using System.Globalization;

namespace Cadence.Core.Config;

/// <summary>
/// Values from Config/Base.xcconfig and the git-ignored Config/Secrets.xcconfig, shared with the
/// iPhone and Android apps. The build copies both files into the app; <see cref="Parse"/> reads them.
/// </summary>
public sealed record AppConfig(
    string? YouTubeApiKey,
    /// <summary>The iPhone app's bundle ID, which the API key is restricted to.</summary>
    string IosBundleIdentifier,
    string ApplicationId,
    /// <summary>A "Desktop app" OAuth client, for signing in through the browser.</summary>
    string? DesktopGoogleClientId,
    string? DesktopGoogleClientSecret)
{
    /// <summary>The app's ID, as on Android; YouTube sees the player page come from it.</summary>
    public const string DefaultApplicationId = "com.nerijus.cadence";

    private const string FallbackRegionCode = "US";

    /// <summary>The origin the embedded player identifies itself with. YouTube requires embeds to
    /// send a Referer, so the player page is served from a stable URL made from the app's ID.</summary>
    public string PlayerOrigin => $"https://{ApplicationId.ToLowerInvariant()}";

    /// <summary>The host of <see cref="PlayerOrigin"/>.</summary>
    public string PlayerHost => ApplicationId.ToLowerInvariant();

    /// <summary>ISO 3166-1 alpha-2 region used for charts.</summary>
    public static string RegionCode
    {
        get
        {
            var country = RegionInfo.CurrentRegion.TwoLetterISORegionName;
            return country.Length == 2 && country.All(char.IsLetter) ? country.ToUpperInvariant() : FallbackRegionCode;
        }
    }

    public static string RegionName
    {
        get
        {
            try { return new RegionInfo(RegionCode).EnglishName; }
            catch (ArgumentException) { return RegionCode; }
        }
    }

    /// <summary>
    /// Reads <c>KEY = value</c> lines, later files overriding earlier ones, the way Xcode and the
    /// Android build read them. <c>//</c> starts a comment and <c>#include</c> lines are skipped.
    /// </summary>
    public static AppConfig Parse(params string[] files)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            foreach (var rawLine in file.Split('\n'))
            {
                var commentStart = rawLine.IndexOf("//", StringComparison.Ordinal);
                var line = (commentStart >= 0 ? rawLine[..commentStart] : rawLine).Trim();
                if (line.StartsWith('#')) continue;
                var equals = line.IndexOf('=');
                if (equals <= 0) continue;
                values[line[..equals].Trim()] = line[(equals + 1)..].Trim();
            }
        }

        string? Value(string key) => values.TryGetValue(key, out var value) && value.Length > 0 ? value : null;

        return new AppConfig(
            YouTubeApiKey: Value("YOUTUBE_API_KEY"),
            IosBundleIdentifier: Value("CADENCE_BUNDLE_IDENTIFIER") ?? DefaultApplicationId,
            ApplicationId: DefaultApplicationId,
            DesktopGoogleClientId: Value("DESKTOP_GOOGLE_CLIENT_ID"),
            DesktopGoogleClientSecret: Value("DESKTOP_GOOGLE_CLIENT_SECRET"));
    }
}
