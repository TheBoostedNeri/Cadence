using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using Cadence.Core.Config;
using Cadence.Core.Lyrics;
using Cadence.Core.Models;
using Cadence.Core.Storage;

namespace Cadence.Core.Downloads;

public abstract record DownloadState
{
    public sealed record None : DownloadState;
    public sealed record Queued : DownloadState;
    /// <summary>0 to 1.</summary>
    public sealed record Downloading(double Progress) : DownloadState;
    public sealed record Downloaded : DownloadState;
    public sealed record Failed(AppError Error) : DownloadState;
}

/// <summary>A song saved for offline listening: its YouTube video, files and lyrics.</summary>
public sealed record DownloadedSong(
    /// <summary>The YouTube video, matched already for catalog songs.</summary>
    Track Track,
    string AudioFileName,
    string? ArtworkFileName,
    long Bytes,
    long DownloadedAtMillis,
    SongLyrics? Lyrics);

/// <summary>A video's audio on YouTube's servers, and the file extension its container uses.</summary>
public sealed record AudioStream(string Url, string Extension);

/// <summary>Finds a video's audio. Unofficial: it stops working whenever YouTube changes its
/// player, until the library behind it is updated.</summary>
public interface IAudioStreamResolver
{
    Task<AudioStream> AudioStreamAsync(string videoId, CancellationToken cancellation);
}

/// <summary>
/// Experimental, unofficial downloads of YouTube songs for offline listening, as in the Kotlin
/// apps. Songs download one at a time; each keeps its audio, artwork and lyrics in the app's
/// files, listed in a small JSON file in the same format as the Kotlin apps'. Downloaded songs
/// keep playing even when YouTube can no longer be read.
/// </summary>
public sealed class DownloadStore : Observable
{
    private readonly string _directory;
    private readonly string _listFile;
    private readonly HttpClient _http;
    private readonly Func<bool> _isEnabled;
    private readonly IAudioStreamResolver _resolver;
    /// <summary>Songs waiting or downloading, and failures, by the ID the song had when queued.</summary>
    private readonly ConcurrentDictionary<string, DownloadState> _activity = new();
    private readonly LinkedList<Track> _queue = new();
    private Task? _worker;
    private (string Id, CancellationTokenSource Cancellation)? _current;
    /// <summary>One write at a time, in order, so an older snapshot never lands after a newer one.</summary>
    private Task _writes = Task.CompletedTask;

    public DownloadStore(IStorage storage, HttpClient http, Func<bool> isEnabled, IAudioStreamResolver resolver)
    {
        _directory = Path.Combine(storage.FilesDirectory, DownloadPolicy.Directory);
        _listFile = Path.Combine(storage.FilesDirectory, DownloadPolicy.ListFile);
        _http = http;
        _isEnabled = isEnabled;
        _resolver = resolver;
        Songs = Load();
    }

    /// <summary>Every downloaded song, newest first.</summary>
    public IReadOnlyList<DownloadedSong> Songs { get; private set => Set(ref field, value, [nameof(TotalBytes)]); }

    /// <summary>The latest failure, for an error message.</summary>
    public AppError? Failure { get; set => Set(ref field, value); }

    /// <summary>A song's state changed; the argument is its ID.</summary>
    public event Action<string>? StateChanged;

    /// <summary>Finds the YouTube video for a song from Apple's catalog.</summary>
    public Func<Track, Task<Track>>? MatchYouTubeVideo { get; set; }
    /// <summary>Finds a song's lyrics, to keep with the download.</summary>
    public Func<Track, Task<SongLyrics?>>? FindLyrics { get; set; }

    public bool IsEnabled => _isEnabled();

    public long TotalBytes => Songs.Sum(song => song.Bytes);

    public string Directory => _directory;

    // Lookups

    /// <summary>Whether a song can be downloaded: any YouTube or catalog song, not a live stream.</summary>
    public bool CanDownload(Track track) => IsEnabled && track.Duration is not null;

    public DownloadState State(Track track) =>
        _activity.TryGetValue(track.Id, out var state) ? state
            : DownloadedSongFor(track) is not null ? new DownloadState.Downloaded() : new DownloadState.None();

    /// <summary>The downloaded copy of a song, whether it's the video or a catalog song matched to it.</summary>
    public DownloadedSong? DownloadedSongFor(Track track) => Songs.FirstOrDefault(song =>
        song.Track.Id == track.Id || (track.AppleCatalogId is not null && song.Track.AppleCatalogId == track.AppleCatalogId));

    /// <summary>The audio file for a video, while downloads are on.</summary>
    public string? AudioFile(string videoId)
    {
        if (!IsEnabled) return null;
        var song = Songs.FirstOrDefault(song => song.Track.Id == videoId);
        if (song is null) return null;
        var path = Path.Combine(_directory, song.AudioFileName);
        return File.Exists(path) ? path : null;
    }

    /// <summary>The video a catalog song was downloaded as, so it plays offline without matching again.</summary>
    public Track? DownloadedTrack(Track track) => IsEnabled ? DownloadedSongFor(track)?.Track : null;

    public SongLyrics? SavedLyrics(string videoId) => Songs.FirstOrDefault(song => song.Track.Id == videoId)?.Lyrics;

    /// <summary>The saved artwork for an artwork URL, so it shows offline.</summary>
    public string? ArtworkFile(string url)
    {
        foreach (var song in Songs)
        {
            if (song.ArtworkFileName is null || (song.Track.ArtworkUrl != url && song.Track.LargeArtworkUrl != url)) continue;
            var path = Path.Combine(_directory, song.ArtworkFileName);
            return File.Exists(path) ? path : null;
        }
        return null;
    }

    // Downloading

    public void Download(IEnumerable<Track> tracks)
    {
        foreach (var track in tracks)
        {
            if (!CanDownload(track) || State(track) is not (DownloadState.None or DownloadState.Failed)) continue;
            SetState(track.Id, new DownloadState.Queued());
            _queue.AddLast(track);
        }
        if (_worker is null || _worker.IsCompleted) _worker = WorkAsync();
    }

    public void Download(Track track) => Download([track]);

    public void Cancel(Track track)
    {
        for (var node = _queue.First; node is not null;)
        {
            var next = node.Next;
            if (node.Value.Id == track.Id) _queue.Remove(node);
            node = next;
        }
        ClearState(track.Id);
        if (_current is { } current && current.Id == track.Id) current.Cancellation.Cancel();
    }

    public void Remove(IReadOnlyList<Track> tracks)
    {
        foreach (var track in tracks) Cancel(track);
        var removed = tracks.Select(DownloadedSongFor).OfType<DownloadedSong>().ToHashSet();
        if (removed.Count == 0) return;
        Songs = Songs.Where(song => !removed.Contains(song)).ToList();
        Save();
        foreach (var song in removed) Changed(song.Track);
        Enqueue(() =>
        {
            foreach (var song in removed)
            {
                TryDelete(Path.Combine(_directory, song.AudioFileName));
                if (song.ArtworkFileName is { } artwork) TryDelete(Path.Combine(_directory, artwork));
            }
        });
    }

    public void Remove(Track track) => Remove([track]);

    public void RemoveAll()
    {
        foreach (var track in _queue.ToList()) Cancel(track);
        _current?.Cancellation.Cancel();
        var removed = Songs;
        Songs = [];
        foreach (var id in _activity.Keys) ClearState(id);
        Save();
        foreach (var song in removed) Changed(song.Track);
        Enqueue(() =>
        {
            if (System.IO.Directory.Exists(_directory)) System.IO.Directory.Delete(_directory, recursive: true);
        });
    }

    private async Task WorkAsync()
    {
        while (_queue.First is { } node)
        {
            _queue.RemoveFirst();
            var track = node.Value;
            using var cancellation = new CancellationTokenSource();
            _current = (track.Id, cancellation);
            try
            {
                await DownloadNowAsync(track, cancellation.Token);
            }
            finally
            {
                _current = null;
            }
        }
    }

    private async Task DownloadNowAsync(Track track, CancellationToken cancellation)
    {
        try
        {
            var video = track;
            if (track.NeedsYouTubeMatch)
            {
                var match = MatchYouTubeVideo ?? throw AppError.Playback(PlaybackFailure.NoYouTubeMatch);
                video = await match(track);
            }
            cancellation.ThrowIfCancellationRequested();
            SetState(track.Id, new DownloadState.Downloading(0));
            System.IO.Directory.CreateDirectory(_directory);
            var stream = await _resolver.AudioStreamAsync(video.Id, cancellation);
            var partial = Path.Combine(_directory, $"{video.Id}.{DownloadPolicy.PartialExtension}");
            var progress = new Progress<double>(fraction =>
            {
                if (_activity.ContainsKey(track.Id)) SetState(track.Id, new DownloadState.Downloading(fraction));
            });
            var bytes = await AudioFetcher.FetchAsync(_http, stream.Url, partial, progress, cancellation);
            var audio = Path.Combine(_directory, $"{video.Id}.{stream.Extension}");
            try
            {
                File.Move(partial, audio, overwrite: true);
            }
            catch (IOException)
            {
                throw AppError.Download("Cadence couldn't save the song.");
            }
            var artwork = await SaveArtworkAsync(video, cancellation);
            SongLyrics? lyrics = null;
            try
            {
                if (FindLyrics is { } find) lyrics = await find(video);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // A song saves without its lyrics.
            }
            var song = new DownloadedSong(video, Path.GetFileName(audio), artwork is null ? null : Path.GetFileName(artwork),
                bytes, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), lyrics);
            Songs = [song, .. Songs.Where(existing => existing.Track.Id != video.Id)];
            Save();
            ClearState(track.Id);
            if (video.Id != track.Id) Changed(video);
        }
        catch (OperationCanceledException)
        {
            ClearState(track.Id);
            Enqueue(() =>
            {
                if (!System.IO.Directory.Exists(_directory)) return;
                foreach (var file in System.IO.Directory.GetFiles(_directory, "*." + DownloadPolicy.PartialExtension)) TryDelete(file);
            });
        }
        catch (Exception error)
        {
            var appError = error as AppError ?? AppError.From(error);
            SetState(track.Id, new DownloadState.Failed(appError));
            Failure = appError;
        }
    }

    /// <summary>The song's large artwork, so it shows offline. Optional: a song saves without it.</summary>
    private async Task<string?> SaveArtworkAsync(Track track, CancellationToken cancellation)
    {
        var url = track.LargeArtworkUrl ?? track.ArtworkUrl;
        if (url is null) return null;
        try
        {
            using var response = await _http.GetAsync(url, cancellation);
            if (!response.IsSuccessStatusCode) return null;
            var file = Path.Combine(_directory, $"{track.Id}.{DownloadPolicy.ArtworkExtension}");
            await using var output = File.Create(file);
            await response.Content.CopyToAsync(output, cancellation);
            return file;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return null;
        }
    }

    private void SetState(string id, DownloadState state)
    {
        _activity[id] = state;
        StateChanged?.Invoke(id);
    }

    private void ClearState(string id)
    {
        if (_activity.TryRemove(id, out _)) StateChanged?.Invoke(id);
    }

    private void Changed(Track track)
    {
        StateChanged?.Invoke(track.Id);
        if (track.AppleCatalogId is { } catalogId) StateChanged?.Invoke(catalogId);
    }

    // Saving

    private void Save()
    {
        var snapshot = Songs;
        Enqueue(() =>
        {
            CreateFolderFor(_listFile);
            var array = new JsonArray(snapshot.Select(song => (JsonNode)DownloadsJson.Song(song)).ToArray());
            var partial = _listFile + "." + DownloadPolicy.PartialExtension;
            File.WriteAllText(partial, array.ToJsonString());
            File.Move(partial, _listFile, overwrite: true);
        });
    }

    private static void CreateFolderFor(string file)
    {
        if (Path.GetDirectoryName(file) is { } folder) System.IO.Directory.CreateDirectory(folder);
    }

    private void Enqueue(Action write)
    {
        _writes = _writes.ContinueWith(_ =>
        {
            try
            {
                write();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The list is rewritten in full on the next change.
            }
        }, TaskScheduler.Default);
    }

    /// <summary>Waits for pending writes, for tests and for closing the app.</summary>
    public Task FlushAsync() => _writes;

    private IReadOnlyList<DownloadedSong> Load()
    {
        try
        {
            if (!File.Exists(_listFile)) return [];
            if (JsonNode.Parse(File.ReadAllText(_listFile)) is not JsonArray array) return [];
            return array.OfType<JsonObject>().Select(DownloadsJson.Song).OfType<DownloadedSong>().ToList();
        }
        catch (Exception error) when (error is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Fetches a file in ranges. YouTube slows long single requests to playback speed.</summary>
public static class AudioFetcher
{
    /// <summary>Fetches <paramref name="url"/> into <paramref name="destination"/>, reporting 0 to 1 once
    /// the size is known. Returns the number of bytes written.</summary>
    public static async Task<long> FetchAsync(HttpClient http, string url, string destination, IProgress<double>? progress, CancellationToken cancellation)
    {
        long written = 0;
        long? total = null;
        await using (var output = File.Create(destination))
        {
            while (total is null || written < total)
            {
                cancellation.ThrowIfCancellationRequested();
                var end = written + DownloadPolicy.ChunkBytes - 1;
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("User-Agent", DownloadPolicy.UserAgent);
                request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(written, end);
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw AppError.Download($"YouTube refused the download (error {(int)response.StatusCode}). Try again later.");
                }
                // A server that ignores the range sends the whole file at once.
                var isWholeFile = response.StatusCode != HttpStatusCode.PartialContent;
                if (isWholeFile && written > 0) throw AppError.Download("YouTube stopped the download partway. Try again.");
                var chunkTotal = isWholeFile ? response.Content.Headers.ContentLength : response.Content.Headers.ContentRange?.Length;
                if (chunkTotal is > 0) total = chunkTotal;
                var before = output.Position;
                await response.Content.CopyToAsync(output, cancellation).ConfigureAwait(false);
                var bytes = output.Position - before;
                written += bytes;
                if (total is > 0) progress?.Report((double)written / total.Value);
                // Without a total, a short range means the file has ended.
                if (isWholeFile || bytes == 0 || (chunkTotal is null && bytes < DownloadPolicy.ChunkBytes)) break;
            }
        }
        if (written == 0) throw AppError.Download("YouTube sent an empty file. Try again later.");
        return written;
    }
}

/// <summary>The download list's JSON, compatible with the Kotlin apps'.</summary>
internal static class DownloadsJson
{
    public static JsonObject Song(DownloadedSong song) => new()
    {
        ["videoId"] = song.Track.Id,
        ["title"] = song.Track.Title,
        ["artist"] = song.Track.Artist,
        ["artworkUrl"] = song.Track.ArtworkUrl,
        ["largeArtworkUrl"] = song.Track.LargeArtworkUrl,
        ["duration"] = song.Track.Duration,
        ["albumTitle"] = song.Track.AlbumTitle,
        ["releaseYear"] = song.Track.ReleaseYear,
        ["appleCatalogId"] = song.Track.AppleCatalogId,
        ["videoKind"] = song.Track.Kind?.ToString(),
        ["audioFileName"] = song.AudioFileName,
        ["artworkFileName"] = song.ArtworkFileName,
        ["bytes"] = song.Bytes,
        ["downloadedAt"] = song.DownloadedAtMillis,
        ["lyrics"] = song.Lyrics is { } lyrics ? Lyrics(lyrics) : null,
    };

    public static DownloadedSong? Song(JsonObject json)
    {
        string? Text(string name) => json[name] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0 ? text : null;
        double? Number(string name) => json[name] is JsonValue value && value.TryGetValue<double>(out var number) ? number : null;
        var id = Text("videoId");
        var audioFileName = Text("audioFileName");
        if (id is null || audioFileName is null) return null;
        var track = new Track(
            id,
            Text("title") ?? "",
            Text("artist") ?? "",
            Text("artworkUrl"),
            Text("largeArtworkUrl"),
            Number("duration"),
            AlbumTitle: Text("albumTitle"),
            Kind: Enum.TryParse<VideoKind>(Text("videoKind"), out var kind) ? kind : null,
            ReleaseYear: Number("releaseYear") is { } year ? (int)year : null,
            AppleCatalogId: Text("appleCatalogId"));
        return new DownloadedSong(
            track,
            audioFileName,
            Text("artworkFileName"),
            (long)(Number("bytes") ?? 0),
            (long)(Number("downloadedAt") ?? 0),
            json["lyrics"] is JsonObject lyrics ? Lyrics(lyrics) : null);
    }

    private static JsonObject Lyrics(SongLyrics lyrics) => lyrics switch
    {
        SongLyrics.Synced synced => new JsonObject
        {
            ["kind"] = "synced",
            ["lines"] = new JsonArray(synced.Lines.Select(line => (JsonNode)new JsonObject
            {
                ["time"] = line.Time,
                ["end"] = line.End,
                ["text"] = line.Text,
            }).ToArray()),
        },
        SongLyrics.Plain plain => new JsonObject { ["kind"] = "plain", ["text"] = plain.Text },
        _ => new JsonObject { ["kind"] = "instrumental" },
    };

    private static SongLyrics? Lyrics(JsonObject json)
    {
        switch ((string?)json["kind"])
        {
            case "synced":
                var lines = (json["lines"] as JsonArray ?? []).OfType<JsonObject>().Select((line, index) => new LyricLine(
                    index,
                    line["time"] is JsonValue time && time.TryGetValue<double>(out var seconds) ? seconds : 0,
                    line["end"] is JsonValue end && end.TryGetValue<double>(out var endSeconds) ? endSeconds : null,
                    (string?)line["text"] ?? "")).ToList();
                return new SongLyrics.Synced(lines);
            case "plain":
                return new SongLyrics.Plain((string?)json["text"] ?? "");
            case "instrumental":
                return new SongLyrics.Instrumental();
            default:
                return null;
        }
    }
}
