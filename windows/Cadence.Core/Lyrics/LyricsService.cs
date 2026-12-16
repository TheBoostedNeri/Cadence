using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cadence.Core.Config;
using Cadence.Core.Models;
using Cadence.Core.Network;
using Cadence.Core.Storage;
using Cadence.Core.Text;

namespace Cadence.Core.Lyrics;

public sealed record LyricLine(
    /// <summary>Its position in the song, so the distance between IDs is the distance in lines.</summary>
    int Id,
    /// <summary>Seconds from the start of the recording the lyrics were timed against.</summary>
    double Time,
    /// <summary>When the next line starts; null for the last line.</summary>
    double? End,
    string Text)
{
    /// <summary>How long the estimated word sweep takes. LRCLIB has no word timing, so the
    /// highlight spreads over the line's window, capped so instrumental gaps don't stretch it out.</summary>
    public double SweepDuration
    {
        get
        {
            double characters = Math.Max(Text.Length, 1);
            var window = End is { } end ? end - Time : characters * LyricsPolicy.FallbackSecondsPerCharacter;
            var capped = Math.Min(window, characters * LyricsPolicy.MaxSecondsPerCharacter);
            return Math.Max(capped, LyricsPolicy.MinimumSweepDuration);
        }
    }
}

public abstract record SongLyrics
{
    public sealed record Synced(IReadOnlyList<LyricLine> Lines) : SongLyrics;
    public sealed record Plain(string Text) : SongLyrics;
    public sealed record Instrumental : SongLyrics;
}

/// <summary>Parses LRC text such as <c>[01:02.34]Some line</c>. Lines may carry several timestamps.</summary>
public static partial class LrcParser
{
    [GeneratedRegex(@"^\[(\d{1,3}):(\d{1,2}(?:\.\d{1,3})?)\]")]
    private static partial Regex Timestamp();

    public static IReadOnlyList<LyricLine> Lines(string lrc)
    {
        var timed = new List<(double Time, string Text)>();
        foreach (var rawLine in lrc.Split('\n'))
        {
            var remainder = rawLine.TrimEnd('\r');
            var times = new List<double>();
            while (Timestamp().Match(remainder) is { Success: true } match)
            {
                var minutes = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                var seconds = double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                times.Add(minutes * 60 + seconds);
                remainder = remainder[match.Length..];
            }
            var text = remainder.Trim();
            foreach (var time in times) timed.Add((time, text));
        }
        var sorted = timed.Select((line, order) => (line, order)).OrderBy(pair => pair.line.Time).ThenBy(pair => pair.order).Select(pair => pair.line).ToList();
        return sorted.Select((line, index) => new LyricLine(index, line.Time, index + 1 < sorted.Count ? sorted[index + 1].Time : null, line.Text)).ToList();
    }

    /// <summary>The line playing at <paramref name="time"/> (already offset), or null before the first.</summary>
    public static LyricLine? LineAt(IReadOnlyList<LyricLine> lines, double time)
    {
        LyricLine? current = null;
        foreach (var line in lines)
        {
            if (line.Time - LyricsPolicy.HighlightLead > time) break;
            current = line;
        }
        return current;
    }
}

/// <summary>
/// Time-synced lyrics from LRCLIB (https://lrclib.net), a free, community-maintained database.
/// Lyrics there are user-contributed and unlicensed, so this suits personal use only.
/// </summary>
public sealed class LyricsService(IStorage storage, HttpClient http, string appVersion) : Observable
{
    private readonly IKeyValueStore _offsetStore = storage.KeyValueStore("lyrics_offsets");
    /// <summary>Null values remember songs LRCLIB has no lyrics for. The same song can be picked
    /// differently for a recording of another length, so the length is part of the key.</summary>
    private readonly Dictionary<(string, int?), SongLyrics?> _cache = [];

    /// <summary>Lyrics kept with a downloaded song, so they show offline.</summary>
    public Func<string, SongLyrics?>? SavedLyrics { get; set; }

    /// <summary>The best lyrics for <paramref name="track"/> as it plays, <paramref name="duration"/>
    /// seconds long, or null when LRCLIB has none. Pass the length the player reports, which can
    /// differ from the song's.</summary>
    public async Task<SongLyrics?> LyricsAsync(Track track, double? duration, CancellationToken cancellation = default)
    {
        if (SavedLyrics?.Invoke(track.Id) is { } saved) return saved;
        var length = duration is > 0 ? duration : track.Duration;
        var key = (track.Id, length is { } seconds ? (int?)Math.Round(seconds) : null);
        lock (_cache)
        {
            if (_cache.TryGetValue(key, out var known)) return known;
        }
        var query = SongQuery.From(track.Title, track.Artist);
        var lyrics = BestLyrics(await SearchAsync([("artist_name", query.Artist), ("track_name", query.Title)], cancellation), length)
            ?? BestLyrics(await SearchAsync([("q", $"{query.Artist} {query.Title}")], cancellation), length);
        lock (_cache) _cache[key] = lyrics;
        return lyrics;
    }

    // Timing

    /// <summary>Per-video timing correction in seconds; positive values show lyrics later.</summary>
    public double Offset(Track track) => _offsetStore.GetDouble(track.Id) ?? 0;

    public void SetOffset(double offset, Track track)
    {
        var rounded = Math.Round(offset / LyricsPolicy.OffsetPrecision) * LyricsPolicy.OffsetPrecision;
        if (Math.Abs(rounded) < LyricsPolicy.OffsetPrecision / 2) _offsetStore.Remove(track.Id);
        else _offsetStore.PutDouble(track.Id, Math.Round(rounded, 1));
        OnPropertyChanged(nameof(Offset));
    }

    public void AdjustOffset(double delta, Track track) => SetOffset(Offset(track) + delta, track);

    // Matching

    private sealed record Record(double? Duration, bool Instrumental, string? PlainLyrics, string? SyncedLyrics);

    /// <summary>Prefers synced lyrics whose recording length is closest to the video's, which also
    /// picks versions timed to the music video when LRCLIB has them.</summary>
    internal static SongLyrics? BestLyrics(IReadOnlyList<RecordData> records, double? duration)
    {
        double Mismatch(RecordData record) => duration is null || record.Duration is null ? 0 : Math.Abs(record.Duration.Value - duration.Value);
        var candidates = records.Where(record => Mismatch(record) <= LyricsPolicy.MaxDurationMismatch).OrderBy(Mismatch).ToList();
        foreach (var candidate in candidates)
        {
            if (candidate.SyncedLyrics is { } synced && LrcParser.Lines(synced) is { Count: > 0 } lines) return new SongLyrics.Synced(lines);
        }
        foreach (var candidate in candidates)
        {
            if (candidate.PlainLyrics?.Trim() is { Length: > 0 } plain) return new SongLyrics.Plain(plain);
        }
        return candidates.Any(candidate => candidate.Instrumental) ? new SongLyrics.Instrumental() : null;
    }

    /// <summary>One LRCLIB search result.</summary>
    internal sealed record RecordData(double? Duration, bool Instrumental, string? PlainLyrics, string? SyncedLyrics);

    // Transport

    private async Task<IReadOnlyList<RecordData>> SearchAsync((string Name, string Value)[] parameters, CancellationToken cancellation)
    {
        var query = string.Join("&", parameters.OrderBy(pair => pair.Name, StringComparer.Ordinal)
            .Select(pair => $"{pair.Name}={Uri.EscapeDataString(pair.Value)}"));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{LyricsEndpoint.Search}?{query}");
        // LRCLIB asks clients to identify themselves.
        request.Headers.TryAddWithoutValidation("User-Agent", $"Cadence/{appVersion}");
        string body;
        try
        {
            using var response = await http.SendAsync(request, cancellation);
            if (!response.IsSuccessStatusCode) throw new AppError(AppErrorKind.LyricsService, code: (int)response.StatusCode);
            body = await response.Content.ReadAsStringAsync(cancellation);
        }
        catch (Exception error) when (error is not AppError and not OperationCanceledException)
        {
            throw AppError.From(error);
        }
        catch (TaskCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new AppError(AppErrorKind.Network, "The lyrics service took too long to answer.");
        }
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return [];
            return document.RootElement.EnumerateArray().Select(record => new RecordData(
                record.Double("duration"),
                record.TryGetProperty("instrumental", out var instrumental) && instrumental.ValueKind == JsonValueKind.True,
                record.String("plainLyrics"),
                record.String("syncedLyrics"))).ToList();
        }
        catch (JsonException)
        {
            throw new AppError(AppErrorKind.Decoding);
        }
    }
}
