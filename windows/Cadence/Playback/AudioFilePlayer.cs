using Cadence.Core.Playback;
using Microsoft.UI.Dispatching;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace Cadence.Playback;

/// <summary>
/// Plays downloaded songs from their files with Windows' own player. Its media-control commands
/// are off, so the app's <see cref="MediaControls"/> stay the one entry in Windows' media flyout.
/// Events arrive on the UI thread, as the player controller expects.
/// </summary>
public sealed class AudioFilePlayer : IAudioFilePlayer, IDisposable
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);

    private readonly MediaPlayer _player = new() { AutoPlay = false };
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _progress;
    private double? _startingAt;

    public AudioFilePlayer(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        _player.CommandManager.IsEnabled = false;
        _player.AudioCategory = MediaPlayerAudioCategory.Media;
        _player.PlaybackSession.PlaybackStateChanged += (session, _) => Post(() => ReportState(session.PlaybackState));
        _player.MediaOpened += (_, _) => Post(() =>
        {
            if (_startingAt is { } start and > 0) _player.PlaybackSession.Position = TimeSpan.FromSeconds(start);
            _startingAt = null;
            ReportProgress();
        });
        _player.MediaEnded += (_, _) => Post(() => Event?.Invoke(new AudioFileEvent.Ended()));
        _player.MediaFailed += (_, _) => Post(() => Event?.Invoke(new AudioFileEvent.StatusChanged(PlaybackStatus.Failed)));
        _progress = dispatcher.CreateTimer();
        _progress.Interval = ProgressInterval;
        _progress.Tick += (_, _) => ReportProgress();
    }

    public event Action<AudioFileEvent>? Event;

    public void Load(string path, double startingAt, bool autoplay)
    {
        _startingAt = startingAt;
        _player.AutoPlay = autoplay;
        _player.Source = MediaSource.CreateFromUri(new Uri(path));
        Event?.Invoke(new AudioFileEvent.StatusChanged(PlaybackStatus.Loading));
    }

    public void Play() => _player.Play();

    public void Pause() => _player.Pause();

    public void Seek(double seconds)
    {
        _player.PlaybackSession.Position = TimeSpan.FromSeconds(Math.Max(seconds, 0));
        ReportProgress();
    }

    public void SetVolume(int volume) => _player.Volume = Math.Clamp(volume, 0, 100) / 100.0;

    public void Stop()
    {
        _progress.Stop();
        _player.Pause();
        _player.Source = null;
    }

    public void Dispose()
    {
        _progress.Stop();
        _player.Dispose();
    }

    private void ReportState(MediaPlaybackState state)
    {
        if (_player.Source is null) return;
        var status = state switch
        {
            MediaPlaybackState.Playing => PlaybackStatus.Playing,
            MediaPlaybackState.Paused => PlaybackStatus.Paused,
            MediaPlaybackState.Buffering => PlaybackStatus.Buffering,
            MediaPlaybackState.Opening => PlaybackStatus.Loading,
            _ => (PlaybackStatus?)null,
        };
        if (status is null) return;
        if (status == PlaybackStatus.Playing) _progress.Start(); else _progress.Stop();
        Event?.Invoke(new AudioFileEvent.StatusChanged(status.Value));
        ReportProgress();
    }

    private void ReportProgress()
    {
        if (_player.Source is null) return;
        var session = _player.PlaybackSession;
        Event?.Invoke(new AudioFileEvent.Progress(session.Position.TotalSeconds, session.NaturalDuration.TotalSeconds));
    }

    private void Post(Action action) => _dispatcher.TryEnqueue(() => action());
}
