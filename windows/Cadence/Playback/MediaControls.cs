using System.ComponentModel;
using Cadence.Core.Models;
using Cadence.Core.Playback;
using Microsoft.UI.Dispatching;
using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace Cadence.Playback;

/// <summary>
/// Shows the song in Windows' media controls (the volume flyout, Quick Settings and the lock
/// screen), and sends their buttons and the keyboard's media keys back to the player.
/// A MediaPlayer that plays nothing lends Cadence its System Media Transport Controls.
/// </summary>
public sealed class MediaControls : IDisposable
{
    private readonly PlayerController _player;
    private readonly DispatcherQueue _dispatcher;
    private readonly MediaPlayer _owner = new();
    private readonly SystemMediaTransportControls _controls;
    private string? _shownTrackId;

    public MediaControls(PlayerController player, DispatcherQueue dispatcher)
    {
        _player = player;
        _dispatcher = dispatcher;
        _owner.CommandManager.IsEnabled = false;
        _controls = _owner.SystemMediaTransportControls;
        _controls.IsEnabled = false;
        _controls.IsPlayEnabled = true;
        _controls.IsPauseEnabled = true;
        _controls.ButtonPressed += OnButtonPressed;
        _player.PropertyChanged += OnPlayerChanged;
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(PlayerController.CurrentTrack):
            case nameof(PlayerController.HasNext):
            case nameof(PlayerController.Status):
                Update();
                break;
        }
    }

    private void Update()
    {
        var track = _player.CurrentTrack;
        if (track is null)
        {
            _controls.IsEnabled = false;
            _shownTrackId = null;
            return;
        }
        _controls.IsEnabled = true;
        _controls.IsNextEnabled = _player.HasNext;
        _controls.IsPreviousEnabled = _player.HasPrevious;
        _controls.PlaybackStatus = _player.Status switch
        {
            PlaybackStatus.Playing or PlaybackStatus.Buffering or PlaybackStatus.Loading => MediaPlaybackStatus.Playing,
            PlaybackStatus.Paused => MediaPlaybackStatus.Paused,
            _ => MediaPlaybackStatus.Stopped,
        };
        if (_shownTrackId != track.Id) Show(track);
    }

    private void Show(Track track)
    {
        _shownTrackId = track.Id;
        var updater = _controls.DisplayUpdater;
        updater.ClearAll();
        updater.Type = MediaPlaybackType.Music;
        updater.MusicProperties.Title = track.Title;
        updater.MusicProperties.Artist = track.Artist;
        if (track.AlbumTitle is { } album) updater.MusicProperties.AlbumTitle = album;
        var artwork = track.LargeArtworkUrl ?? track.ArtworkUrl;
        if (artwork is not null && Uri.TryCreate(artwork, UriKind.Absolute, out var uri))
        {
            updater.Thumbnail = RandomAccessStreamReference.CreateFromUri(uri);
        }
        updater.Update();
    }

    private void OnButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        // Windows calls on a thread of its own.
        _dispatcher.TryEnqueue(() =>
        {
            switch (args.Button)
            {
                case SystemMediaTransportControlsButton.Play: _player.Resume(); break;
                case SystemMediaTransportControlsButton.Pause: _player.Pause(); break;
                case SystemMediaTransportControlsButton.Next: _player.Next(); break;
                case SystemMediaTransportControlsButton.Previous: _player.Previous(); break;
            }
        });
    }

    public void Dispose()
    {
        _player.PropertyChanged -= OnPlayerChanged;
        _controls.ButtonPressed -= OnButtonPressed;
        _controls.IsEnabled = false;
        _owner.Dispose();
    }
}
