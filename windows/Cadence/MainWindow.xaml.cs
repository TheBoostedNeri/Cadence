using System.ComponentModel;
using Cadence.Core.Playback;
using Cadence.Core.Text;
using Cadence.Core.Theatre;
using Cadence.Helpers;
using Cadence.Pages;
using Cadence.Playback;
using Cadence.Services;
using Cadence.Theatre;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace Cadence;

public sealed partial class MainWindow : Window
{
    private static readonly TimeSpan ToastDuration = TimeSpan.FromSeconds(3);

    /// <summary>The sidebar's pages, by tag.</summary>
    private static readonly Dictionary<string, Type> TabPages = new()
    {
        ["home"] = typeof(HomePage),
        ["discover"] = typeof(DiscoverPage),
        ["search"] = typeof(SearchPage),
        ["playlists"] = typeof(PlaylistsPage),
        ["recents"] = typeof(RecentsPage),
    };

    private readonly PlayerController _player = AppServices.Player;
    private readonly MediaControls _mediaControls;
    private readonly DispatcherTimer _toastTimer = new() { Interval = ToastDuration };
    /// <summary>The slider is being moved to show the player's position, not by the user.</summary>
    private bool _isShowingPosition;
    /// <summary>The user is dragging the progress slider; the seek happens when they let go.</summary>
    private bool _isScrubbing;
    private string? _shownArtworkTrackId;
    /// <summary>The sidebar is following a navigation, not asking for one.</summary>
    private bool _isSyncingSelection;
    private bool _wasMinimized;
    private bool? _syncedTheatreActive;
    private int _theatreTransitionSerial;
    /// <summary>The window is receding for Theatre Mode, which hasn't been built yet.</summary>
    private bool _isShellReceding;

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets/AppIcon.ico");
        WindowPlacement.Restore(this);

        _mediaControls = new MediaControls(_player, DispatcherQueue);
        _player.PropertyChanged += OnPlayerChanged;
        AppServices.PlayerHost.MessageReceived += _player.Handle;
        AppServices.PlayerHost.PageLost += _player.HandlePageLost;

        Navigator.NavigateHandler = (page, parameter) => NavFrame.Navigate(page, parameter);
        Navigator.CloseNowPlayingHandler = () => ShowNowPlaying(false);
        Toast.Handler = ShowToast;
        AppServices.Downloads.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(Core.Downloads.DownloadStore.Failure) || AppServices.Downloads.Failure is not { } failure) return;
            AppServices.Downloads.Failure = null;
            _ = Navigator.ShowErrorAsync(failure);
        };
        ToastBar.IsOpen = false;
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBar.IsOpen = false;
        };

        NowPlaying.CloseRequested += () => ShowNowPlaying(false);
        NowPlaying.StageChanged += PlaceVideo;
        NowPlaying.SizeChanged += (_, _) => PlaceVideo();

        Theatre.ActiveChanged += SyncTheatreMode;
        Theatre.StageChanged += PlaceVideo;
        Theatre.SizeChanged += (_, _) => PlaceVideo();
        Theatre.ExitAndShowOnboardingRequested += () => _ = Onboarding.ShowAsync();

        ProgressSlider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => _isScrubbing = true), handledEventsToo: true);
        ProgressSlider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => FinishScrubbing()), handledEventsToo: true);
        ProgressSlider.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => FinishScrubbing()), handledEventsToo: true);

        // YouTube's rules: its player must be on screen while it plays. Minimizing pauses it,
        // unless background play is on.
        AppWindow.Changed += (_, args) =>
        {
            if (!args.DidPresenterChange && !args.DidSizeChange) return;
            var isMinimized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
            if (isMinimized == _wasMinimized) return;
            _wasMinimized = isMinimized;
            if (isMinimized) _player.HandleAppBackgrounded(); else _player.HandleAppForegrounded();
        };

        PlayerBar.Loaded += async (_, _) =>
        {
            await AppServices.PlayerHost.AttachAsync(PlayerView, Path.Combine(AppServices.LocalDirectory, "WebView2"));
            // An installer left from the last update has done its job.
            AppServices.Updates.RemoveOldDownloads();
            _ = AppServices.Updates.CheckQuietlyAsync();
            if (!AppServices.Settings.HasCompletedOnboarding) await Onboarding.ShowAsync();
        };
        Closed += (_, _) =>
        {
            WindowPlacement.Save(this);
            _player.Pause();
            _mediaControls.Dispose();
        };
        NavFrame.Navigate(typeof(HomePage));
        ShowPlayer();
    }

    // Navigation

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args) => NavView.IsPaneOpen = !NavView.IsPaneOpen;

    private void TitleBar_BackRequested(TitleBar sender, object args) => GoBack();

    private void GoBack()
    {
        if (NowPlaying.Visibility == Visibility.Visible) ShowNowPlaying(false);
        else if (NavFrame.CanGoBack) NavFrame.GoBack();
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_isSyncingSelection) return;
        ShowNowPlaying(false);
        if (args.IsSettingsSelected)
        {
            if (NavFrame.CurrentSourcePageType != typeof(SettingsPage)) NavFrame.Navigate(typeof(SettingsPage));
        }
        else if (args.SelectedItem is NavigationViewItem { Tag: string tag } && TabPages.TryGetValue(tag, out var page))
        {
            if (NavFrame.CurrentSourcePageType != page) NavFrame.Navigate(page);
        }
    }

    /// <summary>The sidebar shows the tab a page belongs to, including after Back.</summary>
    private void NavFrame_Navigated(object sender, NavigationEventArgs e)
    {
        AppTitleBar.IsBackButtonEnabled = NavFrame.CanGoBack || NowPlaying.Visibility == Visibility.Visible;
        _isSyncingSelection = true;
        try
        {
            if (e.SourcePageType == typeof(SettingsPage))
            {
                NavView.SelectedItem = NavView.SettingsItem;
            }
            else if (TabPages.FirstOrDefault(pair => pair.Value == e.SourcePageType).Key is { } tag)
            {
                NavView.SelectedItem = NavView.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(item => (string)item.Tag == tag);
            }
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    // Keyboard

    private static bool IsModifierDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var focused = FocusManager.GetFocusedElement(Root.XamlRoot);
        var isTyping = focused is TextBox or AutoSuggestBox or PasswordBox;
        var isCtrl = IsModifierDown(VirtualKey.Control);
        var isAlt = IsModifierDown(VirtualKey.Menu);
        var isShift = IsModifierDown(VirtualKey.Shift);

        if (isCtrl)
        {
            switch (e.Key)
            {
                case VirtualKey.T:
                    if (Theatre.Session.Router.IsActive) Theatre.Session.Router.Exit(); else EnterTheatre();
                    e.Handled = true;
                    return;
                case VirtualKey.Number1:
                    SelectSectionOrTab("home", TheatreScreen.Home);
                    e.Handled = true;
                    return;
                case VirtualKey.Number2:
                    SelectSectionOrTab("discover", TheatreScreen.Discover);
                    e.Handled = true;
                    return;
                case VirtualKey.Number3:
                    SelectSectionOrTab("playlists", TheatreScreen.Playlists);
                    e.Handled = true;
                    return;
                case VirtualKey.Number4:
                    SelectSectionOrTab("recents", TheatreScreen.Recents);
                    e.Handled = true;
                    return;
                case VirtualKey.F:
                    SelectSectionOrTab("search", TheatreScreen.Search);
                    e.Handled = true;
                    return;
                case VirtualKey.L when Theatre.Session.Router.IsActive && _player.CurrentTrack is not null:
                    Theatre.Session.Router.Screen = TheatreScreen.Stage;
                    e.Handled = true;
                    return;
                case (VirtualKey)188: // Comma
                    if (Theatre.Session.Router.IsActive) Theatre.Session.Router.ShowSettings();
                    else if (NavFrame.CurrentSourcePageType != typeof(SettingsPage)) NavFrame.Navigate(typeof(SettingsPage));
                    e.Handled = true;
                    return;
                case VirtualKey.Right:
                    _player.Next();
                    e.Handled = true;
                    return;
                case VirtualKey.Left:
                    _player.Previous();
                    e.Handled = true;
                    return;
            }
        }

        if (Theatre.Session.Router.IsActive)
        {
            if (e.Key == VirtualKey.Space && !isTyping && _player.CurrentTrack is not null)
            {
                _player.TogglePlayPause();
                e.Handled = true;
                return;
            }
            if (!isTyping && Theatre.HandleKey(e.Key, isCtrl, isAlt, isShift))
            {
                e.Handled = true;
                return;
            }
            if (isTyping && e.Key == VirtualKey.Escape)
            {
                if (Theatre.HandleKey(e.Key, isCtrl, isAlt, isShift)) e.Handled = true;
                return;
            }
        }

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

    private void Theatre_Click(object sender, RoutedEventArgs e) => EnterTheatre();

    /// <summary>
    /// Enters Theatre Mode. Building its pages keeps the UI thread busy for a moment, so the window
    /// starts receding first, on the compositor, and Theatre Mode builds once that's under way:
    /// the click answers at once instead of after the build.
    /// </summary>
    private async void EnterTheatre()
    {
        if (Theatre.Session.Router.IsActive || _isShellReceding) return;
        var tag = CurrentTabTag();
        RecedeShell();
        await TheatreAnimations.NextRenderedFrameAsync();
        if (!_isShellReceding || Theatre.Session.Router.IsActive) return;
        Theatre.Enter(tag);
    }

    private void RecedeShell()
    {
        _isShellReceding = true;
        foreach (FrameworkElement shell in new FrameworkElement[] { AppTitleBar, ContentArea, PlayerBar })
        {
            shell.IsHitTestVisible = false;
            TheatreAnimations.AnimateScreenScaleTransition(
                shell,
                1f,
                0f,
                1f,
                (float)TheatreTokens.RecedeScale,
                dampingRatio: 0.88f,
                periodSeconds: 0.70,
                fadeDurationMs: 420);
        }
    }

    private string? CurrentTabTag() =>
        NavView.SelectedItem is NavigationViewItem { Tag: string tag } ? tag : null;

    private void SelectSectionOrTab(string tag, TheatreScreen screen)
    {
        if (Theatre.Session.Router.IsActive)
        {
            Theatre.Session.Router.Select(screen);
        }
        else if (TabPages.TryGetValue(tag, out var page) && NavFrame.CurrentSourcePageType != page)
        {
            ShowNowPlaying(false);
            NavFrame.Navigate(page);
        }
    }

    private async void SyncTheatreMode()
    {
        var active = Theatre.Session.Router.IsActive;
        SetTitleBar(active ? Theatre.DragElement : AppTitleBar);
        if (active) DispatcherQueue.TryEnqueue(() => Theatre.Focus(FocusState.Programmatic));
        PlaceVideo();

        if (_syncedTheatreActive == active) return;
        _syncedTheatreActive = active;
        var serial = ++_theatreTransitionSerial;

        if (active)
        {
            Theatre.Visibility = Visibility.Visible;
            Theatre.IsHitTestVisible = true;
            if (!_isShellReceding)
            {
                // In step with Theatre Mode's arrival, which waits for its pages' first frame.
                await TheatreAnimations.NextRenderedFrameAsync();
                if (_theatreTransitionSerial != serial) return;
                RecedeShell();
            }
            _isShellReceding = false;

            await Task.Delay(460);
            if (_theatreTransitionSerial == serial && Theatre.Session.Router.IsActive)
            {
                AppTitleBar.Visibility = Visibility.Collapsed;
                ContentArea.Visibility = Visibility.Collapsed;
                PlayerBar.Visibility = Visibility.Collapsed;
                TheatreAnimations.ResetScaleAndOpacity(AppTitleBar);
                TheatreAnimations.ResetScaleAndOpacity(ContentArea);
                TheatreAnimations.ResetScaleAndOpacity(PlayerBar);
            }
        }
        else
        {
            AppTitleBar.Visibility = Visibility.Visible;
            ContentArea.Visibility = Visibility.Visible;
            PlayerBar.Visibility = Visibility.Visible;
            Theatre.IsHitTestVisible = false;
            // Keyboard focus goes back to the page, not whatever control comes first.
            if (NavFrame.Content is not Control page || !page.Focus(FocusState.Pointer)) NavView.Focus(FocusState.Pointer);
            await TheatreAnimations.NextRenderedFrameAsync();
            if (_theatreTransitionSerial != serial) return;
            foreach (FrameworkElement shell in new FrameworkElement[] { AppTitleBar, ContentArea, PlayerBar })
            {
                shell.IsHitTestVisible = true;
                TheatreAnimations.AnimateScreenScaleTransition(
                    shell,
                    0f,
                    1f,
                    (float)TheatreTokens.RecedeScale,
                    1f,
                    dampingRatio: 0.88f,
                    periodSeconds: 0.70,
                    fadeDurationMs: 360);
            }

            Theatre.IsHitTestVisible = false;
            await Task.Delay(380);
            if (_theatreTransitionSerial == serial && !Theatre.Session.Router.IsActive)
            {
                Theatre.Visibility = Visibility.Collapsed;
                TheatreAnimations.ResetScaleAndOpacity(Theatre);
            }
            await Task.Delay(380);
            if (_theatreTransitionSerial == serial && !Theatre.Session.Router.IsActive)
            {
                TheatreAnimations.ResetScaleAndOpacity(AppTitleBar);
                TheatreAnimations.ResetScaleAndOpacity(ContentArea);
                TheatreAnimations.ResetScaleAndOpacity(PlayerBar);
            }
        }
    }

    // Player bar

    private void PlayPause_Click(object sender, RoutedEventArgs e) => _player.TogglePlayPause();

    private void Previous_Click(object sender, RoutedEventArgs e) => _player.Previous();

    private void Next_Click(object sender, RoutedEventArgs e) => _player.Next();

    private void Shuffle_Click(object sender, RoutedEventArgs e) => _player.ToggleShuffle();

    private void Repeat_Click(object sender, RoutedEventArgs e) => _player.CycleRepeatMode();

    private void NowPlayingButton_Click(object sender, RoutedEventArgs e) =>
        ShowNowPlaying(NowPlaying.Visibility != Visibility.Visible);

    private void Lyrics_Click(object sender, RoutedEventArgs e)
    {
        NowPlaying.ShowLyricsPanel();
        ShowNowPlaying(true);
    }

    private void UpNext_Click(object sender, RoutedEventArgs e)
    {
        NowPlaying.ShowUpNextPanel();
        ShowNowPlaying(true);
    }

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
            case nameof(PlayerController.Upcoming):
            case nameof(PlayerController.AutoplayUpcoming):
            case nameof(PlayerController.UpcomingCount):
            case nameof(PlayerController.SeekCount):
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
        LyricsButton.IsEnabled = hasTrack;
        UpNextButton.IsEnabled = hasTrack;
        ShuffleButton.IsEnabled = hasTrack;
        RepeatButton.IsEnabled = hasTrack;
        PreviousButton.IsEnabled = _player.HasPrevious;
        NextButton.IsEnabled = _player.HasNext;
        if (!hasTrack && NowPlaying.Visibility == Visibility.Visible) ShowNowPlaying(false);

        ShuffleButton.IsChecked = _player.IsShuffled;
        RepeatButton.IsChecked = _player.RepeatMode != RepeatMode.Off;
        RepeatIcon.Glyph = _player.RepeatMode == RepeatMode.One ? "" : "";
        var repeatLabel = _player.RepeatMode switch { RepeatMode.All => "Repeat All", RepeatMode.One => "Repeat One", _ => "Repeat" };
        AutomationProperties.SetName(RepeatButton, repeatLabel);
        ToolTipService.SetToolTip(RepeatButton, repeatLabel);

        BarTitle.Text = track?.Title ?? "Not Playing";
        BarArtist.Text = track?.Artist ?? "";
        if (track?.Id != _shownArtworkTrackId)
        {
            _shownArtworkTrackId = track?.Id;
            BarArtwork.Source = Images.Thumbnail(track?.ArtworkUrl);
            NoArtworkIcon.Visibility = track?.ArtworkUrl is null ? Visibility.Visible : Visibility.Collapsed;
        }

        var isActive = _player.IsActive;
        PlayPauseIcon.Glyph = isActive ? "" : "";
        PlayPauseIcon.Visibility = _player.IsWaiting ? Visibility.Collapsed : Visibility.Visible;
        WaitingRing.IsActive = _player.IsWaiting;
        var label = isActive ? "Pause" : "Play";
        AutomationProperties.SetName(PlayPauseButton, label);
        ToolTipService.SetToolTip(PlayPauseButton, $"{label} (Space)");

        ShowPosition();
        if (Math.Abs(VolumeSlider.Value - _player.Volume) >= 1)
        {
            VolumeSlider.Value = _player.Volume;
        }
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

    private void ShowToast(string message)
    {
        ToastBar.Message = message;
        ToastBar.IsOpen = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    // Now Playing and the video

    private void ShowNowPlaying(bool show)
    {
        if (show && _player.CurrentTrack is null) return;
        var isShown = NowPlaying.Visibility == Visibility.Visible;
        if (show == isShown) return;
        NowPlaying.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        NowPlaying.IsShown = show;
        AppTitleBar.IsBackButtonEnabled = NavFrame.CanGoBack || show;
        PlaceVideo();
    }

    /// <summary>Puts YouTube's player over Now Playing's or Theatre Stage's video spot for a music
    /// video; otherwise it plays from behind everything, unseen.</summary>
    private void PlaceVideo()
    {
        var inTheatre = Theatre.Session.Router.IsActive;
        var hasVideo = _player.CurrentTrack?.ShowsVideo == true && !_player.IsPlayingDownload;
        var inTheatreStage = inTheatre && Theatre.IsStageVisible && hasVideo;
        var inNowPlaying = !inTheatre && NowPlaying.Visibility == Visibility.Visible && hasVideo;

        NowPlaying.IsVideoShown = inNowPlaying;
        Theatre.IsVideoShown = inTheatreStage;

        if (!inTheatreStage && !inNowPlaying)
        {
            Canvas.SetZIndex(VideoHost, -1);
            VideoHost.Opacity = 0;
            VideoHost.Margin = new Thickness(0);
            VideoHost.Width = 320;
            VideoHost.Height = 180;
            return;
        }
        var targetStage = inTheatreStage ? Theatre.StageElement : NowPlaying.Stage;
        // After layout, so the stage has its size.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (targetStage.ActualWidth <= 0) return;
            var bounds = targetStage.TransformToVisual(Root).TransformBounds(new Rect(0, 0, targetStage.ActualWidth, targetStage.ActualHeight));
            VideoHost.Margin = new Thickness(bounds.X, bounds.Y, 0, 0);
            VideoHost.Width = bounds.Width;
            VideoHost.Height = bounds.Height;
            Canvas.SetZIndex(VideoHost, 10);
            VideoHost.Opacity = 1;
        });
    }
}
