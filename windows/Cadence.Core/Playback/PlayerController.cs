using System.Diagnostics;
using Cadence.Core.Config;
using Cadence.Core.Models;
using Cadence.Core.Text;

namespace Cadence.Core.Playback;

public enum PlaybackStatus
{
    Idle,
    Loading,
    Buffering,
    Playing,
    Paused,
    Ended,
    Failed,
}

public enum RepeatMode
{
    Off,
    /// <summary>Back to the first song after the last.</summary>
    All,
    /// <summary>The current song over and over.</summary>
    One,
}

/// <summary>The web page that hosts YouTube's player. The app gives a WebView2.</summary>
public interface IPlayerPage
{
    /// <summary>(Re)loads the player page; it posts <see cref="PlayerMessage.Ready"/> once YouTube's script is in.</summary>
    void LoadPage();

    /// <summary>Runs <paramref name="script"/> in the page. Only call after the page is ready.</summary>
    void Evaluate(string script);
}

/// <summary>What the local audio player reports about a downloaded song.</summary>
public abstract record AudioFileEvent
{
    public sealed record StatusChanged(PlaybackStatus Status) : AudioFileEvent;
    public sealed record Progress(double Current, double Duration) : AudioFileEvent;
    public sealed record Ended : AudioFileEvent;
}

/// <summary>Plays downloaded songs. They don't go through YouTube's player, so they may play in the
/// background without background play.</summary>
public interface IAudioFilePlayer
{
    event Action<AudioFileEvent>? Event;
    void Load(string path, double startingAt, bool autoplay);
    void Play();
    void Pause();
    void Seek(double seconds);
    void SetVolume(int percent);
    void Stop();
}

/// <summary>
/// Owns the play queue and plays it in the official YouTube IFrame player, and downloaded songs
/// through an <see cref="IAudioFilePlayer"/>. Ported from android/shared/.../playback/PlayerController.kt.
/// Everything runs on the UI thread.
///
/// YouTube's rules: the player must be visible while it plays, so minimizing the app pauses it.
/// The experimental (unofficial) background-play setting lifts that for personal use.
/// </summary>
public sealed class PlayerController : Observable
{
    private readonly IPlayerPage _page;
    private readonly IAudioFilePlayer? _localAudio;
    private readonly Func<bool> _isBackgroundPlayEnabled;
    private readonly Action<bool> _saveAutoplay;
    private bool _isPlayerReady;
    private bool _isPageLoading;
    private string? _pendingVideoId;
    private double _pendingStartTime;
    /// <summary>Where the user last seeked to, until the player confirms it got there.</summary>
    private (double Target, Stopwatch Since)? _pendingSeek;
    private bool _didReportCurrentTrack;
    /// <summary>Finding the current catalog song's YouTube video, before it can load.</summary>
    private CancellationTokenSource? _matchJob;
    private CancellationTokenSource? _autoplayJob;
    /// <summary>The queue in its own order while shuffled, so turning shuffle off can put it back.</summary>
    private List<Track>? _unshuffledQueue;
    /// <summary>Whether the app is off screen: minimized.</summary>
    private bool _isAppInBackground;

    public PlayerController(
        IPlayerPage page,
        IAudioFilePlayer? localAudio = null,
        Func<bool>? isBackgroundPlayEnabled = null,
        bool isAutoplayEnabled = false,
        Action<bool>? saveAutoplay = null)
    {
        _page = page;
        _localAudio = localAudio;
        _isBackgroundPlayEnabled = isBackgroundPlayEnabled ?? (() => false);
        _saveAutoplay = saveAutoplay ?? (_ => { });
        IsAutoplayEnabled = isAutoplayEnabled;
        if (_localAudio is not null) _localAudio.Event += Handle;
    }

    /// <summary>A song started playing, for Recents and the media controls.</summary>
    public event Action<Track>? TrackStarted;

    /// <summary>Finds the YouTube video for a song from Apple's catalog.</summary>
    public Func<Track, CancellationToken, Task<Track>>? MatchYouTubeVideo { get; set; }

    /// <summary>Finds a song's music video (wantsVideo), or a music video's audio.</summary>
    public Func<Track, bool, CancellationToken, Task<Track>>? FindOtherVersion { get; set; }

    /// <summary>Finds catalog songs to play after a song once the queue runs out.</summary>
    public Func<Track, CancellationToken, Task<IReadOnlyList<Track>>>? FindAutoplayTracks { get; set; }

    /// <summary>A video's downloaded audio file, when it has one and downloads are on.</summary>
    public Func<string, string?>? DownloadedAudio { get; set; }

    /// <summary>The video a catalog song was downloaded as, so it plays offline without matching.</summary>
    public Func<Track, Track?>? DownloadedTrack { get; set; }

    public IReadOnlyList<Track> Queue
    {
        get;
        private set => Set(ref field, value, [nameof(CurrentTrack), nameof(HasNext), nameof(Upcoming), nameof(AutoplayUpcoming), nameof(UpcomingCount)]);
    } = [];

    public int? CurrentIndex
    {
        get;
        private set => Set(ref field, value, [nameof(CurrentTrack), nameof(HasNext), nameof(HasPrevious), nameof(Upcoming), nameof(AutoplayUpcoming), nameof(UpcomingCount)]);
    }

    public PlaybackStatus Status { get; private set => Set(ref field, value, [nameof(IsActive), nameof(IsWaiting)]); } = PlaybackStatus.Idle;

    public AppError? Error { get; private set => Set(ref field, value); }

    /// <summary>In seconds.</summary>
    public double CurrentTime { get; private set => Set(ref field, value); }

    /// <summary>In seconds; 0 until the player knows.</summary>
    public double Duration { get; private set => Set(ref field, value); }

    /// <summary>0 to 100.</summary>
    public int Volume { get; private set => Set(ref field, value); } = 100;

    public bool IsShuffled { get; private set => Set(ref field, value); }

    public RepeatMode RepeatMode { get; private set => Set(ref field, value, [nameof(HasNext)]); }

    /// <summary>Like Apple Music's Autoplay: when the queue runs out, similar songs follow.</summary>
    public bool IsAutoplayEnabled { get; private set => Set(ref field, value); }

    /// <summary>How many songs at the end of the queue Autoplay added. They wait after everything
    /// the user queued, and Up Next lists them in a section of their own.</summary>
    public int AutoplayCount { get; private set => Set(ref field, value, [nameof(Upcoming), nameof(AutoplayUpcoming), nameof(UpcomingCount)]); }

    public bool IsFindingAutoplayTracks { get; private set => Set(ref field, value); }

    /// <summary>True while the Song and Video switch looks for the other version.</summary>
    public bool IsSwitchingVersion { get; private set => Set(ref field, value); }

    /// <summary>Whether the current song plays from its downloaded file rather than YouTube's player.</summary>
    public bool IsPlayingDownload { get; private set => Set(ref field, value); }

    /// <summary>Bumped on every seek, so the system's media controls can show the new position.</summary>
    public int SeekCount { get; private set => Set(ref field, value); }

    public Track? CurrentTrack => CurrentIndex is { } index && index < Queue.Count ? Queue[index] : null;

    public bool HasNext => CurrentIndex is { } index && (index + 1 < Queue.Count || RepeatMode == RepeatMode.All);

    public bool HasPrevious => CurrentIndex is not null;

    /// <summary>Playing or about to: the button shows Pause.</summary>
    public bool IsActive => Status is PlaybackStatus.Loading or PlaybackStatus.Buffering or PlaybackStatus.Playing;

    /// <summary>Waiting on YouTube.</summary>
    public bool IsWaiting => Status is PlaybackStatus.Loading or PlaybackStatus.Buffering;

    /// <summary>YouTube plays while the app is on screen, and in the background only under background play.</summary>
    private bool IsPlaybackAllowed => !_isAppInBackground || _isBackgroundPlayEnabled();

    // Up Next

    /// <summary>Where Autoplay's songs start: after the user's songs, and never before the next song.</summary>
    private int AutoplayStart => CurrentIndex is { } index ? Math.Max(index + 1, Queue.Count - AutoplayCount) : Queue.Count;

    /// <summary>The songs the user queued after this one.</summary>
    public IReadOnlyList<QueueItem> Upcoming =>
        CurrentIndex is { } index ? QueueItems(index + 1, AutoplayStart, PlaybackPolicy.UpNextPreviewLimit) : [];

    /// <summary>The songs Autoplay will play once the user's run out.</summary>
    public IReadOnlyList<QueueItem> AutoplayUpcoming =>
        CurrentIndex is not null ? QueueItems(AutoplayStart, Queue.Count, PlaybackPolicy.AutoplayPreviewLimit) : [];

    /// <summary>The user's songs after this one, all of them, for Up Next's count.</summary>
    public int UpcomingCount => CurrentIndex is { } index ? Math.Max(0, AutoplayStart - index - 1) : 0;

    private List<QueueItem> QueueItems(int start, int end, int limit)
    {
        var last = Math.Min(end, start + limit);
        if (start >= last) return [];
        // Copies are counted across the whole queue, so the same song in both sections keeps
        // distinct identities.
        var copiesSeen = new Dictionary<string, int>();
        for (var index = 0; index < start && index < Queue.Count; index++)
        {
            copiesSeen[Queue[index].Id] = copiesSeen.GetValueOrDefault(Queue[index].Id) + 1;
        }
        var items = new List<QueueItem>();
        for (var index = start; index < last; index++)
        {
            var track = Queue[index];
            var copy = copiesSeen.GetValueOrDefault(track.Id);
            copiesSeen[track.Id] = copy + 1;
            items.Add(new QueueItem($"{track.Id}#{copy}", index, track));
        }
        return items;
    }

    /// <summary>Autoplay songs that have started playing become ordinary history, so the count covers
    /// only those still ahead. Edits call this first, keeping Autoplay's songs at the end.</summary>
    private void SettleAutoplay()
    {
        if (CurrentIndex is not { } index) return;
        AutoplayCount = Math.Max(0, Math.Min(AutoplayCount, Queue.Count - (index + 1)));
    }

    // Queue

    /// <summary>Plays <paramref name="tracks"/> from <paramref name="index"/>, replacing the queue.</summary>
    public void Play(IReadOnlyList<Track> tracks, int index = 0)
    {
        if (index < 0 || index >= tracks.Count) return;
        AutoplayCount = 0;
        _unshuffledQueue = null;
        var start = index;
        if (IsShuffled)
        {
            // Shuffle carries over, like Apple Music: the chosen song, then the rest in any order.
            _unshuffledQueue = tracks.ToList();
            start = 0;
            Queue = [tracks[index], .. Shuffled(tracks.Take(index).Concat(tracks.Skip(index + 1)))];
        }
        else
        {
            Queue = tracks.ToList();
        }
        Load(start);
    }

    public void PlayNext(Track track)
    {
        if (CurrentIndex is not { } index)
        {
            Play([track]);
            return;
        }
        SettleAutoplay();
        var queue = Queue.ToList();
        queue.Insert(index + 1, track);
        Queue = queue;
        // Turning shuffle off keeps it next.
        if (_unshuffledQueue is { } original && IndexInUnshuffledQueue(Queue[index]) is { } position)
        {
            original.Insert(Math.Min(position + 1, original.Count), track);
        }
    }

    /// <summary>Adds <paramref name="track"/> after everything queued and before Autoplay's songs.</summary>
    public void PlayLast(Track track)
    {
        if (CurrentIndex is null)
        {
            Play([track]);
            return;
        }
        SettleAutoplay();
        var queue = Queue.ToList();
        queue.Insert(queue.Count - AutoplayCount, track);
        Queue = queue;
        _unshuffledQueue?.Insert(Math.Max(0, _unshuffledQueue.Count - AutoplayCount), track);
    }

    /// <summary>Moves one of the user's songs in Up Next. Positions count from the song after this
    /// one, as <see cref="Upcoming"/> lists them.</summary>
    public void MoveUpNext(int from, int to)
    {
        if (CurrentIndex is not { } index) return;
        SettleAutoplay();
        var first = index + 1;
        var lastUserSong = AutoplayStart - 1;
        var source = first + from;
        var destination = Math.Clamp(first + to, first, Math.Max(first, lastUserSong));
        if (source < first || source > lastUserSong || source == destination) return;
        var queue = Queue.ToList();
        var moved = queue[source];
        queue.RemoveAt(source);
        queue.Insert(destination, moved);
        Queue = queue;
    }

    /// <summary>Takes a song out of Up Next, by its place in the queue.</summary>
    public void RemoveQueued(int queueIndex)
    {
        if (CurrentIndex is not { } index || queueIndex <= index || queueIndex >= Queue.Count) return;
        SettleAutoplay();
        if (queueIndex >= AutoplayStart) AutoplayCount -= 1;
        var removed = Queue[queueIndex];
        var queue = Queue.ToList();
        queue.RemoveAt(queueIndex);
        Queue = queue;
        if (IndexInUnshuffledQueue(removed) is { } position) _unshuffledQueue!.RemoveAt(position);
    }

    /// <summary>Moves a queued song up to play right after this one. An Autoplay song becomes one of the user's.</summary>
    public void PlayNext(int queuedAt)
    {
        if (CurrentIndex is not { } index || queuedAt <= index || queuedAt >= Queue.Count) return;
        SettleAutoplay();
        if (queuedAt >= AutoplayStart) AutoplayCount -= 1;
        var queue = Queue.ToList();
        var moved = queue[queuedAt];
        queue.RemoveAt(queuedAt);
        queue.Insert(index + 1, moved);
        Queue = queue;
    }

    /// <summary>Empties the user's part of Up Next; the current song plays on, and Autoplay after it.</summary>
    public void ClearUpNext()
    {
        if (CurrentIndex is not { } index) return;
        SettleAutoplay();
        var start = AutoplayStart;
        var cleared = Queue.Skip(index + 1).Take(start - index - 1).ToList();
        Queue = [.. Queue.Take(index + 1), .. Queue.Skip(start)];
        foreach (var track in cleared)
        {
            if (IndexInUnshuffledQueue(track) is { } position) _unshuffledQueue!.RemoveAt(position);
        }
    }

    /// <summary>Shuffles the songs after this one, or puts them back in order, carrying on with this song.</summary>
    public void ToggleShuffle()
    {
        if (CurrentIndex is not { } index) return;
        var current = Queue[index];
        if (_unshuffledQueue is { } original)
        {
            _unshuffledQueue = null;
            IsShuffled = false;
            if (IndexInUnshuffledQueue(current, original) is not { } position) return;
            // The song may have found its YouTube video since the order was saved.
            original[position] = current;
            Queue = original;
            CurrentIndex = position;
        }
        else
        {
            SettleAutoplay();
            _unshuffledQueue = Queue.ToList();
            IsShuffled = true;
            var start = AutoplayStart;
            // Autoplay's songs stay after the user's, in their own order, like Apple Music.
            Queue = [.. Queue.Take(index + 1), .. Shuffled(Queue.Skip(index + 1).Take(start - index - 1)), .. Queue.Skip(start)];
        }
    }

    /// <summary>Off, then the whole queue, then just this song, like Apple Music.</summary>
    public void CycleRepeatMode()
    {
        if (CurrentTrack is null) return;
        RepeatMode = RepeatMode switch
        {
            RepeatMode.Off => RepeatMode.All,
            RepeatMode.All => RepeatMode.One,
            _ => RepeatMode.Off,
        };
        // Back to playing through once: Autoplay can carry on from the end again.
        if (RepeatMode == RepeatMode.Off) ExtendQueueForAutoplayIfNeeded();
    }

    public void ToggleAutoplay()
    {
        IsAutoplayEnabled = !IsAutoplayEnabled;
        _saveAutoplay(IsAutoplayEnabled);
        if (IsAutoplayEnabled) ExtendQueueForAutoplayIfNeeded(); else RemoveAutoplayTracks();
    }

    /// <summary>Keeps a few Autoplay songs waiting after the user's, so Up Next shows what plays once
    /// they run out, and tops them up as they're played. Repeating the queue already keeps it going.</summary>
    private void ExtendQueueForAutoplayIfNeeded()
    {
        if (FindAutoplayTracks is not { } find || Queue.Count == 0) return;
        var seed = Queue[^1];
        if (!IsAutoplayEnabled || RepeatMode != RepeatMode.Off || _autoplayJob is not null || CurrentIndex is null) return;
        SettleAutoplay();
        if (AutoplayCount >= PlaybackPolicy.AutoplayRefillThreshold) return;
        IsFindingAutoplayTracks = true;
        var job = new CancellationTokenSource();
        _autoplayJob = job;
        _ = FindAutoplayAsync(find, seed, job);
    }

    private async Task FindAutoplayAsync(Func<Track, CancellationToken, Task<IReadOnlyList<Track>>> find, Track seed, CancellationTokenSource job)
    {
        try
        {
            var candidates = await find(seed, job.Token);
            if (!job.IsCancellationRequested) AppendAutoplayTracks(candidates, seed);
        }
        catch (Exception)
        {
            // Autoplay is a nicety: when nothing can be found the queue just ends.
        }
        finally
        {
            if (_autoplayJob == job)
            {
                _autoplayJob = null;
                IsFindingAutoplayTracks = false;
            }
            job.Dispose();
        }
    }

    /// <summary>Turning Autoplay off takes out the songs it added that haven't played yet.</summary>
    private void RemoveAutoplayTracks()
    {
        _autoplayJob?.Cancel();
        _autoplayJob = null;
        IsFindingAutoplayTracks = false;
        SettleAutoplay();
        if (AutoplayCount == 0) return;
        Queue = Queue.Take(Queue.Count - AutoplayCount).ToList();
        if (_unshuffledQueue is { } original) _unshuffledQueue = original.Take(Math.Max(0, original.Count - AutoplayCount)).ToList();
        AutoplayCount = 0;
    }

    private void AppendAutoplayTracks(IReadOnlyList<Track> candidates, Track seed)
    {
        // Something else was queued meanwhile, so the queue no longer ends here.
        if (Queue.Count == 0 || Queue[^1] != seed) return;
        var queuedIds = Queue.Select(track => track.AppleCatalogId).OfType<string>().ToHashSet();
        var queuedSongs = Queue.Select(SongKey).ToHashSet();
        var fresh = candidates
            .Where(track => (track.AppleCatalogId is null || !queuedIds.Contains(track.AppleCatalogId)) && !queuedSongs.Contains(SongKey(track)))
            .Take(PlaybackPolicy.AutoplayBatchSize)
            .ToList();
        if (fresh.Count == 0) return;
        SettleAutoplay();
        Queue = [.. Queue, .. fresh];
        _unshuffledQueue?.AddRange(fresh);
        AutoplayCount += fresh.Count;
    }

    /// <summary>The song's name without "(feat. X)" or "(Official Video)", to spot one already
    /// queued, whether it's a catalog song or a YouTube video.</summary>
    private static string SongKey(Track track)
    {
        var title = track.AppleCatalogId is null ? SongQuery.From(track.Title, track.Artist).Title : track.Title;
        return SongQuery.RemovingBracketedText(title).Trim().ToLowerInvariant();
    }

    /// <summary>Where <paramref name="track"/> sits in the unshuffled order; a catalog song counts once it has its video.</summary>
    private int? IndexInUnshuffledQueue(Track track, List<Track>? original = null)
    {
        original ??= _unshuffledQueue;
        if (original is null) return null;
        var index = original.FindIndex(other => other.IsSameSong(track));
        return index >= 0 ? index : null;
    }

    private static List<Track> Shuffled(IEnumerable<Track> tracks)
    {
        var list = tracks.ToList();
        Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list));
        return list;
    }

    // Transport

    public void SkipTo(int index)
    {
        if (index >= 0 && index < Queue.Count) Load(index);
    }

    public void Next()
    {
        // Past the last song only when repeating the queue.
        if (CurrentIndex is { } index && HasNext) Load(index + 1 < Queue.Count ? index + 1 : 0);
    }

    /// <summary>Restarts the song once it's a few seconds in, like Apple Music; otherwise goes back one.</summary>
    public void Previous()
    {
        if (CurrentIndex is not { } index) return;
        if (CurrentTime > PlaybackPolicy.RestartThreshold || index == 0) Seek(0); else Load(index - 1);
    }

    public void TogglePlayPause()
    {
        if (IsActive) Pause(); else Resume();
    }

    /// <summary>Resumes, replays or retries the current song.</summary>
    public void Resume()
    {
        if (CurrentIndex is not { } index) return;
        if (Status is PlaybackStatus.Ended or PlaybackStatus.Idle or PlaybackStatus.Failed) Load(index);
        else if (IsPlayingDownload) _localAudio?.Play();
        else Evaluate(PlayerBridge.Play);
    }

    public void Pause()
    {
        if (!IsActive) return;
        if (IsPlayingDownload) _localAudio?.Pause(); else Evaluate(PlayerBridge.Pause);
    }

    /// <summary>Stops playback and clears the queue.</summary>
    public void Stop()
    {
        _matchJob?.Cancel();
        _matchJob = null;
        _autoplayJob?.Cancel();
        _autoplayJob = null;
        StopDownloadPlayback();
        Evaluate(PlayerBridge.Pause);
        Queue = [];
        _unshuffledQueue = null;
        CurrentIndex = null;
        AutoplayCount = 0;
        Status = PlaybackStatus.Idle;
        Error = null;
        CurrentTime = 0;
        Duration = 0;
    }

    public void Seek(double seconds)
    {
        var target = Duration > 0 ? Math.Clamp(seconds, 0, Duration) : Math.Max(0, seconds);
        CurrentTime = target;
        _pendingSeek = (target, Stopwatch.StartNew());
        SeekCount += 1;
        if (IsPlayingDownload) _localAudio?.Seek(target); else Evaluate(PlayerBridge.Seek(target));
    }

    public void SetVolume(int percent)
    {
        Volume = Math.Clamp(percent, 0, 100);
        Evaluate(PlayerBridge.SetVolume(Volume));
        _localAudio?.SetVolume(Volume);
    }

    /// <summary>Swaps the song for its music video, or the video for the song, like YouTube Music's
    /// Song and Video switch. It takes the song's place in the queue and carries on from the same
    /// moment. Throws NoMusicVideo or NoSongVersion when YouTube has no such version.</summary>
    public async Task SwitchVersionAsync(bool toVideo)
    {
        if (CurrentIndex is not { } index || CurrentTrack is not { } track || FindOtherVersion is not { } find) return;
        if (!track.HasOtherVersions || IsSwitchingVersion) return;
        IsSwitchingVersion = true;
        Track version;
        try
        {
            version = await find(track, toVideo, CancellationToken.None);
        }
        finally
        {
            IsSwitchingVersion = false;
        }
        // Another song may have started while it was found.
        if (CurrentIndex != index || index >= Queue.Count || Queue[index] != track) return;
        var position = Math.Min(CurrentTime, version.Duration ?? CurrentTime);
        var queue = Queue.ToList();
        queue[index] = version;
        Queue = queue;
        if (IndexInUnshuffledQueue(track) is { } original) _unshuffledQueue![original] = version;
        Load(index, position);
        // The same play carries on, so history keeps just the version the user picked.
        _didReportCurrentTrack = true;
    }

    // The app's visibility

    /// <summary>Called when the app is minimized. Without background play, YouTube stops.</summary>
    public void HandleAppBackgrounded()
    {
        _isAppInBackground = true;
        if (!_isBackgroundPlayEnabled() && !IsPlayingDownload) Pause();
    }

    /// <summary>Called when the app is back on screen.</summary>
    public void HandleAppForegrounded() => _isAppInBackground = false;

    // Loading

    private void Load(int index, double startingAt = 0)
    {
        if (index < 0 || index >= Queue.Count) return;
        var track = Queue[index];
        CurrentIndex = index;
        _didReportCurrentTrack = false;
        Error = null;
        CurrentTime = startingAt;
        Duration = track.Duration ?? 0;
        // Like a seek, so the new video's first reports from zero don't snap the lyrics back.
        _pendingSeek = startingAt > 0 ? (startingAt, Stopwatch.StartNew()) : null;
        _matchJob?.Cancel();
        _matchJob = null;
        Status = PlaybackStatus.Loading;

        // A catalog song that was downloaded plays as the video it was saved as.
        if (track.NeedsYouTubeMatch && DownloadedTrack?.Invoke(track) is { } video)
        {
            Replace(index, video);
            Load(index, startingAt);
            return;
        }
        var file = track.NeedsYouTubeMatch ? null : DownloadedAudio?.Invoke(track.Id);
        if (file is not null && _localAudio is not null)
        {
            // The web player stays paused on its old video while the file plays.
            Evaluate(PlayerBridge.Pause);
            _pendingVideoId = null;
            IsPlayingDownload = true;
            _localAudio.SetVolume(Volume);
            _localAudio.Load(file, startingAt, autoplay: true);
            return;
        }
        StopDownloadPlayback();
        if (track.NeedsYouTubeMatch)
        {
            _pendingVideoId = null;
            var job = new CancellationTokenSource();
            _matchJob = job;
            _ = LoadMatchAsync(track, index, job);
            return;
        }
        if (!PlayerBridge.IsValidVideoId(track.Id))
        {
            Fail(AppError.Playback(PlaybackFailure.InvalidVideo));
            return;
        }
        if (_isPlayerReady)
        {
            _page.Evaluate(PlayerBridge.Load(track.Id, autoplay: IsPlaybackAllowed, startingAt));
        }
        else
        {
            _pendingVideoId = track.Id;
            _pendingStartTime = startingAt;
            if (!_isPageLoading)
            {
                _isPageLoading = true;
                _page.LoadPage();
            }
        }
    }

    /// <summary>Catalog songs come from Apple, so their YouTube video is found first. The match takes
    /// the song's place in the queue, so it's only looked up once.</summary>
    private async Task LoadMatchAsync(Track track, int index, CancellationTokenSource job)
    {
        Track match;
        try
        {
            var matcher = MatchYouTubeVideo ?? throw AppError.Playback(PlaybackFailure.NoYouTubeMatch);
            match = await matcher(track, job.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception error)
        {
            if (_matchJob != job) return;
            _matchJob = null;
            Fail(AppError.From(error));
            return;
        }
        if (_matchJob != job) return;
        _matchJob = null;
        if (CurrentIndex != index || index >= Queue.Count || Queue[index] != track) return;
        Replace(index, match);
        Load(index);
    }

    private void Replace(int index, Track track)
    {
        var old = Queue[index];
        var queue = Queue.ToList();
        queue[index] = track;
        Queue = queue;
        if (IndexInUnshuffledQueue(old) is { } position) _unshuffledQueue![position] = track;
    }

    private void StopDownloadPlayback()
    {
        if (!IsPlayingDownload) return;
        IsPlayingDownload = false;
        _localAudio?.Stop();
    }

    private void Evaluate(string script)
    {
        if (_isPlayerReady) _page.Evaluate(script);
    }

    // Player events

    /// <summary>While the next song's video is being found, the previous video's events are stale.</summary>
    private bool IsFindingVideo => _matchJob is not null;

    /// <summary>Handles a message the page posted.</summary>
    public void Handle(PlayerMessage message)
    {
        // The web player's events are stale while a download plays.
        if (IsPlayingDownload && message is not PlayerMessage.Ready) return;
        switch (message)
        {
            case PlayerMessage.Ready:
                _isPlayerReady = true;
                _isPageLoading = false;
                _page.Evaluate(PlayerBridge.SetVolume(Volume));
                if (_pendingVideoId is { } videoId)
                {
                    _pendingVideoId = null;
                    _page.Evaluate(PlayerBridge.Load(videoId, autoplay: IsPlaybackAllowed, _pendingStartTime));
                    _pendingStartTime = 0;
                }
                break;
            case PlayerMessage.StateChange change when !IsFindingVideo:
                Handle(change.State);
                break;
            case PlayerMessage.Progress progress when !IsFindingVideo:
                ApplyReportedPosition(progress.Current, progress.Duration);
                break;
            case PlayerMessage.Error error when !IsFindingVideo:
                Fail(AppError.Playback(AppError.FailureFromYouTubeCode(error.Code), error.Code));
                break;
            case PlayerMessage.ApiLoadFailed:
                MarkPageFailed();
                break;
        }
    }

    /// <summary>The page went away (WebView2 crashed or was reloaded); it has to load again.</summary>
    public void HandlePageLost()
    {
        _isPlayerReady = false;
        _isPageLoading = false;
        if (IsActive && !IsPlayingDownload) Status = PlaybackStatus.Paused;
    }

    private void Handle(PlayerState state)
    {
        switch (state)
        {
            case PlayerState.Unstarted:
                break;
            case PlayerState.Buffering:
                Status = PlaybackStatus.Buffering;
                break;
            case PlayerState.Playing:
                if (!IsPlaybackAllowed)
                {
                    // Without background play, never keep playing once the app has left the screen.
                    Evaluate(PlayerBridge.Pause);
                    return;
                }
                Status = PlaybackStatus.Playing;
                ReportTrackStartIfNeeded();
                break;
            case PlayerState.Paused:
            case PlayerState.Cued:
                Status = PlaybackStatus.Paused;
                break;
            case PlayerState.Ended:
                TrackDidEnd();
                break;
        }
    }

    private void Handle(AudioFileEvent audioEvent)
    {
        if (!IsPlayingDownload) return;
        switch (audioEvent)
        {
            case AudioFileEvent.StatusChanged changed:
                Status = changed.Status;
                if (changed.Status == PlaybackStatus.Playing) ReportTrackStartIfNeeded();
                break;
            case AudioFileEvent.Progress progress:
                ApplyReportedPosition(progress.Current, progress.Duration);
                break;
            case AudioFileEvent.Ended:
                TrackDidEnd();
                break;
        }
    }

    private void TrackDidEnd()
    {
        Status = PlaybackStatus.Ended;
        if (RepeatMode == RepeatMode.One && CurrentIndex is { } index) Load(index); else Next();
    }

    private void ReportTrackStartIfNeeded()
    {
        if (_didReportCurrentTrack || CurrentTrack is not { } track) return;
        _didReportCurrentTrack = true;
        TrackStarted?.Invoke(track);
        ExtendQueueForAutoplayIfNeeded();
    }

    private void Fail(AppError error)
    {
        Error = error;
        Status = PlaybackStatus.Failed;
    }

    /// <summary>The page or YouTube's script didn't load. The next play request loads it again.</summary>
    private void MarkPageFailed()
    {
        _isPlayerReady = false;
        _isPageLoading = false;
        if (CurrentIndex is not null)
        {
            _pendingVideoId = null;
            Fail(new AppError(AppErrorKind.Offline));
        }
    }

    /// <summary>Players keep reporting the old position for a moment after a seek; accepting those
    /// would snap the scrubber back before it jumps forward.</summary>
    private void ApplyReportedPosition(double current, double reportedDuration)
    {
        if (reportedDuration > 0) Duration = reportedDuration;
        if (_pendingSeek is { } seek)
        {
            var hasLanded = Math.Abs(current - seek.Target) <= PlaybackPolicy.SeekTolerance;
            if (!hasLanded && seek.Since.Elapsed < PlaybackPolicy.SeekSettleTimeout) return;
            _pendingSeek = null;
        }
        CurrentTime = current;
    }
}
