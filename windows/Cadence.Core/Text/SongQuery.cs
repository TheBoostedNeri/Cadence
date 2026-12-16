using System.Text.RegularExpressions;

namespace Cadence.Core.Text;

/// <summary>
/// Turns a YouTube video title into an artist and song name, e.g.
/// "LISA - Tarantino (Official Music Video)" → artist "LISA", title "Tarantino".
/// Ported from android/shared/.../lyrics/Lyrics.kt.
/// </summary>
public sealed partial record SongQuery(string Artist, string Title)
{
    private static readonly string[] DashSeparators = [" - ", " – ", " — "];
    private static readonly string[] ChannelSuffixes = ["VEVO", "Official"];
    private static readonly char[] TrimmedCharacters = [' ', '\t', '"', '\'', '“', '”', '‘', '’'];
    private const string VersionSeparator = " - ";

    [GeneratedRegex(@"\s*[(\[【][^)\]】]*[)\]】]")]
    private static partial Regex BracketedText();

    [GeneratedRegex(@"(?i)\s+(ft\.?|feat\.?|featuring|prod\.?)\s+.*$")]
    private static partial Regex Credit();

    /// <summary>Whether two videos carry the same song, such as its music video and its Topic upload.</summary>
    public bool IsSameSong(SongQuery other) =>
        Title.Length > 0 && Title.LooselyContains(other.Title) && other.Title.LooselyContains(Title) &&
        Artist.LooselyMatches(other.Artist);

    /// <summary>Drops "(Official Video)", "[Lyrics]", "(feat. X)" and similar.</summary>
    public static string RemovingBracketedText(string text) => BracketedText().Replace(text, "");

    /// <summary>A title without version details: "Song (feat. X)" and "Song - 2011 Remaster" → "Song".</summary>
    public static string Core(string title)
    {
        var withoutBrackets = RemovingBracketedText(title);
        var separator = withoutBrackets.IndexOf(VersionSeparator, StringComparison.Ordinal);
        var core = (separator >= 0 ? withoutBrackets[..separator] : withoutBrackets).Trim();
        return core.Length > 0 ? core : title;
    }

    public static SongQuery From(string trackTitle, string trackArtist)
    {
        var title = BracketedText().Replace(trackTitle, "");
        var bar = title.IndexOf('|');
        if (bar >= 0) title = title[..bar];
        var artist = CleanChannel(trackArtist);
        var separator = DashSeparators.FirstOrDefault(title.Contains);
        if (separator is not null)
        {
            var at = title.IndexOf(separator, StringComparison.Ordinal);
            artist = title[..at];
            title = title[(at + separator.Length)..];
        }
        return new SongQuery(RemovingCredits(artist), RemovingCredits(title));
    }

    /// <summary>Cuts featured artists and producer credits: "Song ft. X" → "Song".</summary>
    private static string RemovingCredits(string text) => Credit().Replace(text, "").Trim(TrimmedCharacters);

    /// <summary>"LISAOfficialVEVO" → "LISA".</summary>
    private static string CleanChannel(string channel)
    {
        var name = channel;
        var didStrip = true;
        while (didStrip)
        {
            didStrip = false;
            foreach (var suffix in ChannelSuffixes)
            {
                if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal))
                {
                    name = name[..^suffix.Length].Trim();
                    didStrip = true;
                }
            }
        }
        return name;
    }
}
