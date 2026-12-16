using System.Text.Json;
using System.Text.Json.Nodes;
using Cadence.Core.Catalog;
using Cadence.Core.Config;
using Cadence.Core.Models;
using Cadence.Core.Network;
using Cadence.Core.Storage;

namespace Cadence.Core.Library;

/// <summary>The user's playlists, shared by Home, the Playlists page and "Add to Playlist".
/// Call it from the UI thread.</summary>
public sealed class LibraryStore(YouTubeApiClient api, YouTubeMatcher matcher) : Observable
{
    public LoadState<IReadOnlyList<Playlist>> Playlists { get; private set => Set(ref field, value); } = new LoadState<IReadOnlyList<Playlist>>.Idle();

    /// <summary>A refresh failure while playlists are already on screen.</summary>
    public AppError? RefreshError { get; set => Set(ref field, value); }

    private IReadOnlyList<Playlist>? LoadedPlaylists => Playlists.ValueOrDefault;

    public async Task LoadPlaylistsAsync(CancellationToken cancellation = default)
    {
        var previous = LoadedPlaylists;
        if (previous is null) Playlists = new LoadState<IReadOnlyList<Playlist>>.Loading();
        try
        {
            Playlists = new LoadState<IReadOnlyList<Playlist>>.Loaded(await api.MyPlaylistsAsync(cancellation));
        }
        catch (OperationCanceledException)
        {
            if (previous is null) Playlists = new LoadState<IReadOnlyList<Playlist>>.Idle();
            throw;
        }
        catch (Exception error)
        {
            if (previous is null) Playlists = new LoadState<IReadOnlyList<Playlist>>.Failed(AppError.From(error));
            else RefreshError = AppError.From(error);
        }
    }

    public async Task<Playlist> CreatePlaylistAsync(string title, PlaylistPrivacy privacy)
    {
        var playlist = await api.CreatePlaylistAsync(title, privacy);
        if (LoadedPlaylists is { } current) Playlists = new LoadState<IReadOnlyList<Playlist>>.Loaded([playlist, .. current]);
        return playlist;
    }

    /// <summary>A catalog song gets its YouTube video first, which costs a YouTube search the first
    /// time. Throws NoYouTubeMatch when YouTube has no video for it.</summary>
    public async Task AddAsync(Track track, Playlist playlist)
    {
        var video = track.NeedsYouTubeMatch ? await matcher.MatchAsync(track) : track;
        await api.AddAsync(video.Id, playlist.Id);
        Update(playlist.Id, current => current with { ItemCount = current.ItemCount + 1 });
    }

    public Task<IReadOnlyList<PlaylistEntry>> EntriesAsync(Playlist playlist, CancellationToken cancellation = default) =>
        api.EntriesAsync(playlist.Id, cancellation);

    public async Task RemoveAsync(PlaylistEntry entry, Playlist playlist)
    {
        await api.RemoveEntryAsync(entry.Id);
        Update(playlist.Id, current => current with { ItemCount = Math.Max(0, current.ItemCount - 1) });
    }

    public async Task RenameAsync(Playlist playlist, string title)
    {
        await api.RenamePlaylistAsync(playlist, title);
        Update(playlist.Id, current => current with { Title = title });
    }

    public async Task DeleteAsync(Playlist playlist)
    {
        await api.DeletePlaylistAsync(playlist.Id);
        if (LoadedPlaylists is { } current)
        {
            Playlists = new LoadState<IReadOnlyList<Playlist>>.Loaded(current.Where(other => other.Id != playlist.Id).ToList());
        }
    }

    /// <summary>The latest copy of <paramref name="playlist"/>, such as after a rename.</summary>
    public Playlist Current(Playlist playlist) => LoadedPlaylists?.FirstOrDefault(other => other.Id == playlist.Id) ?? playlist;

    public void Reset()
    {
        Playlists = new LoadState<IReadOnlyList<Playlist>>.Idle();
        RefreshError = null;
    }

    private void Update(string playlistId, Func<Playlist, Playlist> change)
    {
        if (LoadedPlaylists is not { } current) return;
        Playlists = new LoadState<IReadOnlyList<Playlist>>.Loaded(current.Select(playlist => playlist.Id == playlistId ? change(playlist) : playlist).ToList());
    }
}

/// <summary>Whether the user likes each video, for Now Playing's like button. Likes go to the user's
/// YouTube account, so they also show in YouTube's Liked Music and in Cadence's Home.</summary>
public sealed class YouTubeLikes(YouTubeApiClient api, Func<bool> isSignedIn) : Observable
{
    /// <summary>What YouTube said about each video this session, so the button asks only once.</summary>
    private readonly Dictionary<string, bool> _likes = [];

    /// <summary>Liking needs a connected account and a YouTube video.</summary>
    public bool CanLike(Track track) => isSignedIn() && !track.NeedsYouTubeMatch;

    public bool IsLiked(Track track) => _likes.GetValueOrDefault(track.Id);

    /// <summary>Asks YouTube once whether <paramref name="track"/> is liked. Costs 1 quota unit; a
    /// failure just leaves it unliked.</summary>
    public async Task LoadAsync(Track track)
    {
        if (!CanLike(track) || _likes.ContainsKey(track.Id)) return;
        try
        {
            _likes[track.Id] = await api.IsLikedAsync(track.Id);
            OnPropertyChanged(track.Id);
        }
        catch (AppError)
        {
        }
    }

    /// <summary>Shows the change at once and takes it back if YouTube refuses it. Costs 50 quota units.</summary>
    public async Task ToggleAsync(Track track)
    {
        var wasLiked = IsLiked(track);
        _likes[track.Id] = !wasLiked;
        OnPropertyChanged(track.Id);
        try
        {
            await api.SetLikedAsync(!wasLiked, track.Id);
        }
        catch
        {
            _likes[track.Id] = wasLiked;
            OnPropertyChanged(track.Id);
            throw;
        }
    }

    public void Reset() => _likes.Clear();
}

/// <summary>A song played on this device: one per video, updated on each play.</summary>
public sealed record RecentPlay(Track Track, long LastPlayedAtMillis, int PlayCount)
{
    public override string ToString() => Track.ToString();
}

/// <summary>Play history on this device, newest first, kept in a small JSON file (the same format
/// as the Kotlin apps). Failures to save are ignored on purpose: losing a history entry must never
/// interrupt playback. Call it from the UI thread.</summary>
public sealed class RecentsStore : Observable
{
    private const string FileName = "recent_plays.json";
    private readonly string _path;
    private readonly TimeProvider _time;
    /// <summary>One write at a time, in order, so an older snapshot never lands after a newer one.</summary>
    private Task _writing = Task.CompletedTask;

    public RecentsStore(IStorage storage, TimeProvider? time = null)
    {
        _path = Path.Combine(storage.FilesDirectory, FileName);
        _time = time ?? TimeProvider.System;
        Plays = Load(_path);
    }

    public IReadOnlyList<RecentPlay> Plays { get; private set => Set(ref field, value); }

    public void Record(Track track)
    {
        var existing = Plays.FirstOrDefault(play => play.Track.Id == track.Id);
        var play = new RecentPlay(track, _time.GetUtcNow().ToUnixTimeMilliseconds(), (existing?.PlayCount ?? 0) + 1);
        Plays = new[] { play }.Concat(Plays.Where(other => other.Track.Id != track.Id)).Take(RecentsPolicy.MaxEntries).ToList();
        Save();
    }

    public void Remove(Track track)
    {
        Plays = Plays.Where(play => play.Track.Id != track.Id).ToList();
        Save();
    }

    public void Clear()
    {
        Plays = [];
        Save();
    }

    /// <summary>Waits for the saves started so far, for tests.</summary>
    public Task FlushAsync() => _writing;

    private void Save()
    {
        var json = new JsonArray(Plays.Select(ToJson).ToArray<JsonNode?>()).ToJsonString();
        var path = _path;
        _writing = _writing.ContinueWith(_ =>
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path + ".part", json);
                File.Move(path + ".part", path, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
        }, TaskScheduler.Default);
    }

    private static List<RecentPlay> Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return [];
            var array = JsonNode.Parse(File.ReadAllText(path)) as JsonArray;
            return array?.OfType<JsonObject>().Select(FromJson).OfType<RecentPlay>().ToList() ?? [];
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static JsonObject ToJson(RecentPlay play) => new()
    {
        ["videoId"] = play.Track.Id,
        ["title"] = play.Track.Title,
        ["artist"] = play.Track.Artist,
        ["artworkUrl"] = play.Track.ArtworkUrl,
        ["largeArtworkUrl"] = play.Track.LargeArtworkUrl,
        ["duration"] = play.Track.Duration,
        ["albumTitle"] = play.Track.AlbumTitle,
        ["appleCatalogId"] = play.Track.AppleCatalogId,
        ["videoKind"] = play.Track.Kind?.ToString(),
        ["lastPlayedAt"] = play.LastPlayedAtMillis,
        ["playCount"] = play.PlayCount,
    };

    private static RecentPlay? FromJson(JsonObject json)
    {
        string? Text(string name) => json[name] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0 ? text : null;
        if (Text("videoId") is not { } id) return null;
        double? duration = json["duration"] is JsonValue d && d.TryGetValue<double>(out var seconds) ? seconds : null;
        long lastPlayed = json["lastPlayedAt"] is JsonValue l && l.TryGetValue<long>(out var millis) ? millis : 0;
        int playCount = json["playCount"] is JsonValue c && c.TryGetValue<int>(out var count) ? count : 1;
        VideoKind? kind = Enum.TryParse<VideoKind>(Text("videoKind"), out var parsed) ? parsed : null;
        return new RecentPlay(
            new Track(id, Text("title") ?? "", Text("artist") ?? "", Text("artworkUrl"), Text("largeArtworkUrl"), duration,
                AlbumTitle: Text("albumTitle"), Kind: kind, AppleCatalogId: Text("appleCatalogId")),
            lastPlayed,
            playCount);
    }
}

/// <summary>The user's settings, kept in the "settings" store.</summary>
public sealed class AppSettings(IStorage storage) : Observable
{
    private const string BackgroundPlayKey = "experimental.youtubeBackgroundPlay";
    private const string DownloadsKey = "experimental.downloads";
    private const string AutoplayKey = "autoplay";
    private const string WordSweepKey = "experimental.wordByWordLyrics";
    private const string OnboardingKey = "hasCompletedOnboarding";

    private readonly IKeyValueStore _store = storage.KeyValueStore("settings");

    /// <summary>Keeps YouTube playing while Cadence is minimized. Unofficial: YouTube's rules say
    /// its player must be visible, so this is off by default and for personal use.</summary>
    public bool IsBackgroundPlayEnabled
    {
        get => _store.GetBoolean(BackgroundPlayKey, false);
        set { _store.PutBoolean(BackgroundPlayKey, value); OnPropertyChanged(nameof(IsBackgroundPlayEnabled)); }
    }

    /// <summary>Saving songs for offline listening, an experimental feature.</summary>
    public bool IsDownloadsEnabled
    {
        get => _store.GetBoolean(DownloadsKey, false);
        set { _store.PutBoolean(DownloadsKey, value); OnPropertyChanged(nameof(IsDownloadsEnabled)); }
    }

    public bool HasCompletedOnboarding
    {
        get => _store.GetBoolean(OnboardingKey, false);
        set { _store.PutBoolean(OnboardingKey, value); OnPropertyChanged(nameof(HasCompletedOnboarding)); }
    }

    public bool IsAutoplayEnabled
    {
        get => _store.GetBoolean(AutoplayKey, false);
        set { _store.PutBoolean(AutoplayKey, value); OnPropertyChanged(nameof(IsAutoplayEnabled)); }
    }

    /// <summary>Lights up synced lyrics word by word. LRCLIB only times whole lines, so the pace
    /// within a line is estimated. Off by default, as in the iPhone app.</summary>
    public bool IsWordSweepEnabled
    {
        get => _store.GetBoolean(WordSweepKey, false);
        set { _store.PutBoolean(WordSweepKey, value); OnPropertyChanged(nameof(IsWordSweepEnabled)); }
    }
}
