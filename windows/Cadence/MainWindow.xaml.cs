using System.ComponentModel;
using Cadence.Core.Models;
using Cadence.Core.Playback;
using Cadence.Core.Text;
using Cadence.Helpers;
using Cadence.Pages;
using Cadence.Playback;
using Cadence.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace Cadence;

public sealed partial class MainWindow : Window
{
    private const double HiddenVideoOpacity = 0;

    private readonly PlayerController _player = AppServices.Player;
    private readonly MediaControls _mediaControls;
    /// <summary>The slider is being moved to show the player's position, not by the user.</summary>
    private bool _isShowingPosition;
    /// <summary>The user is dragging the progress slider; the seek happens when they let go.</summary>
    private bool _isScrubbing;
    private string? _shownArtworkTrackId;

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets/AppIcon.ico");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 840));

        _mediaControls = new MediaControls(_player, DispatcherQueue);
        _player.PropertyChanged += OnPlayerChanged;
        AppServices.PlayerHost.MessageReceived += _player.Handle;
        AppServices.PlayerHost.PageLost += _player.HandlePageLost;

        ProgressSlider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => _isScrubbing = true), handledEventsToo: true);
        ProgressSlider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => FinishScrubbing()), handledEventsToo: true);
        ProgressSlider.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => FinishScrubbing()), handledEventsToo: true);
        NowPlaying.SizeChanged += (_, _) => PlaceVideo();

        PlayerBar.Loaded += async (_, _) =>
        {
            await AppServices.PlayerHost.AttachAsync(PlayerView, Path.Combine(AppServices.LocalDirectory, "WebView2"));
        };
        Closed += (_, _) =>
        {
            _player.Pause();
            _mediaControls.Dispose();
        };
        ShowPlayer();
    }

    // Navigation

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args) => NavView.IsPaneOpen = !NavView.IsPaneOpen;

    private void TitleBar_BackRequested(TitleBar sender, object args)
    {
        if (NowPlaying.Visibility == Visibility.Visible) ShowNowPlaying(false);
        else if (NavFrame.CanGoBack) NavFrame.GoBack();
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        ShowNowPlaying(false);
        if (args.IsSettingsSelected)
        {
            NavFrame.Navigate(typeof(SettingsPage));
        }
        else if (args.SelectedItem is NavigationViewItem item)
        {
            NavFrame.Navigate(item.Tag switch
            {
                "search" => typeof(SearchPage),
                _ => typeof(HomePage),
            });
        }
    }

    // Keyboard

    private void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var focused = FocusManager.GetFocusedElement(ContentArea.XamlRoot);
        var isTyping = focused is TextBox or AutoSuggestBox or PasswordBox;
        switch (e.Key)
        {
            case VirtualKey.Space when !isTyping && _player.CurrentTrack is not null:
                _player.TogglePlayPause();
                e.Handled = true;
                break;
            case VirtualKey.Escape when NowPlaying.Visibility == Visibility.Visible:
                ShowNowPlaying(false);
                e.Handled = true;
                break;
        }
    }

    // Player bar

    private void PlayPause_Click(object sender, RoutedEventArgs e) => _player.TogglePlayPause();

    private void Previous_Click(object sender, RoutedEventArgs e) => _player.Previous();

    private void Next_Click(object sender, RoutedEventArgs e) => _player.Next();

    private void NowPlayingButton_Click(object sender, RoutedEventArgs e) =>
        ShowNowPlaying(NowPlaying.Visibility != Visibility.Visible);

    private void CloseNowPlaying_Click(object sender, RoutedEventArgs e) => ShowNowPlaying(false);

    private void VolumeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_player is not null) _player.SetVolume((int)Math.Round(e.NewValue));
    }

    private void ProgressSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isShowingPosition) return;
        if (_isScrubbing)
        {
            // Show where the song will pick up, without seeking on every step of the drag.
            ElapsedText.Text = TimeFormatting.Format(e.NewValue);
            return;
        }
        // A click on the track or the arrow keys.
        _player.Seek(e.NewValue);
    }

    private void FinishScrubbing()
    {
        if (!_isScrubbing) return;
        _isScrubbing = false;
        _player.Seek(ProgressSlider.Value);
    }

    // Showing the player's state

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerController.CurrentTime):
            case nameof(PlayerController.Duration):
                ShowPosition();
                break;
            default:
                ShowPlayer();
                break;
        }
    }

    private void ShowPlayer()
    {
        var track = _player.CurrentTrack;
        var hasTrack = track is not null;
        NowPlayingButton.IsEnabled = hasTrack;
        PlayPauseButton.IsEnabled = hasTrack;
        ProgressSlider.IsEnabled = hasTrack;
        PreviousButton.IsEnabled = _player.HasPrevious;
        NextButton.IsEnabled = _player.HasNext;

        BarTitle.Text = track?.Title ?? "Not Playing";
        BarArtist.Text = track?.Artist ?? "";
        NowPlayingTitle.Text = track?.Title ?? "";
        NowPlayingArtist.Text = track?.Artist ?? "";
        if (track?.Id != _shownArtworkTrackId)
        {
            _shownArtworkTrackId = track?.Id;
            BarArtwork.Source = Images.Thumbnail(track?.ArtworkUrl);
            NowPlayingArtwork.Source = Images.From(track?.LargeArtworkUrl ?? track?.ArtworkUrl);
            NoArtworkIcon.Visibility = track?.ArtworkUrl is null ? Visibility.Visible : Visibility.Collapsed;
        }

        var isActive = _player.IsActive;
        PlayPauseIcon.Glyph = isActive ? "" : "";
        PlayPauseIcon.Visibility = _player.IsWaiting ? Visibility.Collapsed : Visibility.Visible;
        WaitingRing.IsActive = _player.IsWaiting;
        var label = isActive ? "Pause" : "Play";
        AutomationProperties.SetName(PlayPauseButton, label);
        ToolTipService.SetToolTip(PlayPauseButton, $"{label} (Space)");

        if (_player.Status == PlaybackStatus.Failed && _player.Error is { } error)
        {
            PlaybackErrorBar.Title = error.Title;
            PlaybackErrorBar.Message = error.Message;
            PlaybackErrorBar.IsOpen = true;
        }
        else
        {
            PlaybackErrorBar.IsOpen = false;
        }
        ShowPosition();
        PlaceVideo();
    }

    private void ShowPosition()
    {
        if (_isScrubbing) return;
        _isShowingPosition = true;
        var duration = Math.Max(_player.Duration, 1);
        ProgressSlider.Maximum = duration;
        ProgressSlider.Value = Math.Min(_player.CurrentTime, duration);
        _isShowingPosition = false;
        ElapsedText.Text = TimeFormatting.Format(_player.CurrentTime);
        RemainingText.Text = _player.Duration > 0 ? "-" + TimeFormatting.Format(_player.Duration - _player.CurrentTime) : "";
    }

    // Now Playing and the video

    private void ShowNowPlaying(bool show)
    {
        if (show && _player.CurrentTrack is null) return;
        NowPlaying.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) CloseNowPlayingButton.Focus(FocusState.Programmatic);
        PlaceVideo();
    }

    /// <summary>Puts YouTube's player over Now Playing's stage for a music video; otherwise it
    /// plays from behind everything, unseen.</summary>
    private void PlaceVideo()
    {
        var showsVideo = NowPlaying.Visibility == Visibility.Visible && _player.CurrentTrack?.ShowsVideo == true;
        ArtworkFrame.Opacity = showsVideo ? 0 : 1;
        if (!showsVideo)
        {
            Canvas.SetZIndex(VideoHost, -1);
            VideoHost.Opacity = HiddenVideoOpacity;
            VideoHost.Margin = new Thickness(0);
            VideoHost.Width = 320;
            VideoHost.Height = 180;
            return;
        }
        // After layout, so the stage has its size.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (StageSlot.ActualWidth <= 0) return;
            var bounds = StageSlot.TransformToVisual(ContentArea).TransformBounds(new Rect(0, 0, StageSlot.ActualWidth, StageSlot.ActualHeight));
            VideoHost.Margin = new Thickness(bounds.X, bounds.Y, 0, 0);
            VideoHost.Width = bounds.Width;
            VideoHost.Height = bounds.Height;
            Canvas.SetZIndex(VideoHost, 10);
            VideoHost.Opacity = 1;
        });
    }
}
