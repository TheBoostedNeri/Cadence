using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Cadence.Core.Config;
using Cadence.Core.Models;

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

/// <summary>The web page that hosts YouTube's player. The app gives a WebView2.</summary>
public interface IPlayerPage
{
    /// <summary>(Re)loads the player page; it posts <see cref="PlayerMessage.Ready"/> once YouTube's script is in.</summary>
    void LoadPage();

    /// <summary>Runs <paramref name="script"/> in the page. Only call after the page is ready.</summary>
    void Evaluate(string script);
}

/// <summary>
/// The play queue and the YouTube player's state, ported from the Android app's PlayerController
/// (without downloads, catalog songs, shuffle and Autoplay yet). Everything runs on the UI thread.
/// </summary>
public sealed class PlayerController : INotifyPropertyChanged
{
    private readonly IPlayerPage _page;
    private bool _isPlayerReady;
    private bool _isPageLoading;
    private string? _pendingVideoId;
    private double _pendingStartTime;
    /// <summary>Where the user last seeked to, until the player confirms it got there.</summary>
    private (double Target, Stopwatch Since)? _pendingSeek;

    public PlayerController(IPlayerPage page)
    {
        _page = page;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>A song started playing, for Recents and the media controls.</summary>
    public event Action<Track>? TrackStarted;

    public IReadOnlyList<Track> Queue { get; private set; } = [];

    public int? CurrentIndex { get; private set => Set(ref field, value, [nameof(CurrentTrack), nameof(HasNext), nameof(HasPrevious)]); }

    public PlaybackStatus Status { get; private set => Set(ref field, value, [nameof(IsActive), nameof(IsWaiting)]); } = PlaybackStatus.Idle;

    public AppError? Error { get; private set => Set(ref field, value); }

    /// <summary>In seconds.</summary>
    public double CurrentTime { get; private set => Set(ref field, value); }

    /// <summary>In seconds; 0 until the player knows.</summary>
    public double Duration { get; private set => Set(ref field, value); }

    /// <summary>0 to 100.</summary>
    public int Volume { get; private set => Set(ref field, value); } = 100;

    public Track? CurrentTrack => CurrentIndex is { } index && index < Queue.Count ? Queue[index] : null;

    public bool HasNext => CurrentIndex is { } index && index + 1 < Queue.Count;

    public bool HasPrevious => CurrentIndex is not null;

    /// <summary>Playing or about to: the button shows Pause.</summary>
    public bool IsActive => Status is PlaybackStatus.Loading or PlaybackStatus.Buffering or PlaybackStatus.Playing;

    /// <summary>Waiting on YouTube.</summary>
    public bool IsWaiting => Status is PlaybackStatus.Loading or PlaybackStatus.Buffering;

    private bool _didReportCurrentTrack;

    // Queue

    /// <summary>Plays <paramref name="tracks"/> from <paramref name="index"/>, replacing the queue.</summary>
    public void Play(IReadOnlyList<Track> tracks, int index)
    {
        if (index < 0 || index >= tracks.Count) return;
        Queue = tracks.ToList();
        OnPropertyChanged(nameof(Queue));
        Load(index);
    }

    // Transport

    public void SkipTo(int index)
    {
        if (index >= 0 && index < Queue.Count) Load(index);
    }

    public void Next()
    {
        if (CurrentIndex is { } index && HasNext) Load(index + 1);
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
        else Evaluate(PlayerBridge.Play);
    }

    public void Pause()
    {
        if (IsActive) Evaluate(PlayerBridge.Pause);
    }

    public void Seek(double seconds)
    {
        var target = Duration > 0 ? Math.Clamp(seconds, 0, Duration) : Math.Max(0, seconds);
        CurrentTime = target;
        _pendingSeek = (target, Stopwatch.StartNew());
        Evaluate(PlayerBridge.Seek(target));
    }

    public void SetVolume(int percent)
    {
        Volume = Math.Clamp(percent, 0, 100);
        Evaluate(PlayerBridge.SetVolume(Volume));
    }

    private void Load(int index, double startingAt = 0)
    {
        var track = Queue[index];
        CurrentIndex = index;
        _didReportCurrentTrack = false;
        Error = null;
        CurrentTime = startingAt;
        Duration = track.Duration ?? 0;
        _pendingSeek = startingAt > 0 ? (startingAt, Stopwatch.StartNew()) : null;
        if (!PlayerBridge.IsValidVideoId(track.Id))
        {
            Fail(AppError.Playback(PlaybackFailure.InvalidVideo));
            return;
        }
        Status = PlaybackStatus.Loading;
        if (_isPlayerReady)
        {
            _page.Evaluate(PlayerBridge.Load(track.Id, autoplay: true, startingAt));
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

    private void Evaluate(string script)
    {
        if (_isPlayerReady) _page.Evaluate(script);
    }

    // Player events

    /// <summary>Handles a message the page posted.</summary>
    public void Handle(PlayerMessage message)
    {
        switch (message)
        {
            case PlayerMessage.Ready:
                _isPlayerReady = true;
                _isPageLoading = false;
                _page.Evaluate(PlayerBridge.SetVolume(Volume));
                if (_pendingVideoId is { } videoId)
                {
                    _pendingVideoId = null;
                    _page.Evaluate(PlayerBridge.Load(videoId, autoplay: true, _pendingStartTime));
                    _pendingStartTime = 0;
                }
                break;
            case PlayerMessage.StateChange change:
                Handle(change.State);
                break;
            case PlayerMessage.Progress progress:
                ApplyReportedPosition(progress.Current, progress.Duration);
                break;
            case PlayerMessage.Error error:
                Fail(AppError.Playback(AppError.FailureFromYouTubeCode(error.Code)));
                break;
            case PlayerMessage.ApiLoadFailed:
                // The page or YouTube's script didn't load. The next play request loads it again.
                _isPlayerReady = false;
                _isPageLoading = false;
                if (CurrentIndex is not null)
                {
                    _pendingVideoId = null;
                    Fail(new AppError(AppErrorKind.Offline));
                }
                break;
        }
    }

    /// <summary>The page went away (WebView2 crashed or was reloaded); it has to load again.</summary>
    public void HandlePageLost()
    {
        _isPlayerReady = false;
        _isPageLoading = false;
        if (IsActive) Status = PlaybackStatus.Paused;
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
                Status = PlaybackStatus.Playing;
                if (!_didReportCurrentTrack && CurrentTrack is { } track)
                {
                    _didReportCurrentTrack = true;
                    TrackStarted?.Invoke(track);
                }
                break;
            case PlayerState.Paused:
            case PlayerState.Cued:
                Status = PlaybackStatus.Paused;
                break;
            case PlayerState.Ended:
                Status = PlaybackStatus.Ended;
                Next();
                break;
        }
    }

    private void Fail(AppError error)
    {
        Error = error;
        Status = PlaybackStatus.Failed;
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

    private void Set<T>(ref T field, T value, string[]? alsoChanged = null, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnPropertyChanged(name);
        foreach (var other in alsoChanged ?? []) OnPropertyChanged(other);
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
