using System.ComponentModel;
using System.Numerics;
using Cadence.Core.Models;
using Cadence.Core.Playback;
using Cadence.Core.Text;
using Cadence.Core.Theatre;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Cadence.Theatre;

/// <summary>
/// Theatre Mode's animated full-screen Now Playing stage: artwork/video transitions,
/// paused scale spring, budding Lyrics/Up Next panels, staggered dock wave swell, and gliding Sheen lenses.
/// </summary>
public sealed partial class TheatreStageView : UserControl
{
    private readonly PlayerController _player = AppServices.Player;
    private readonly TheatreLensOverlay _dockLens = new(TheatreLensMaterial.Sheen);
    private readonly TheatreLensOverlay _queueLens = new(TheatreLensMaterial.Sheen);
    private readonly Dictionary<StageControl, Border> _dockButtons = [];
    private TheatreSession? _session;
    private string? _shownTrackId;
    private string? _nextUpTrackId;
    private bool _isShowingPosition;
    private bool _isScrubbing;
    private bool _isSyncingVolume;
    private bool _isQueueDirty = true;
    private bool _isQuiet;
    private int _coverSwapSerial;
    private int _panelSerial;
    private StagePanel? _shownPanel;
    private TheatreScrollEdgeFade? _queueEdgeFade;
    private TheatreScrollLookahead? _queueLookahead;

    public TheatreStageView()
    {
        InitializeComponent();
        StageLyrics.EdgeFadeLength = TheatreTokens.EdgeFadeLength;
        TheatreGlassEffects.AttachFrostedGlass(DockGlassBackdrop, TheatreTokens.DockCornerRadius, blurSigma: 13f, saturation: 1.50f);
        TheatreGlassEffects.AttachBandProgressiveBlur(QueueEdgeBlurOverlay, UpNextScroller, 28.0, 28.0, 7.0f);
        DockRoot.Children.Insert(1, _dockLens);
        UpNextHost.Children.Insert(0, _queueLens);
        ElementCompositionPreview.SetIsTranslationEnabled(StageDock, true);

        ProgressSlider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => _isScrubbing = true), handledEventsToo: true);
        ProgressSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => FinishScrubbing()), handledEventsToo: true);
        ProgressSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => FinishScrubbing()), handledEventsToo: true);

        Loaded += (_, _) =>
        {
            _player.PropertyChanged += OnPlayerChanged;
            AppServices.Likes.PropertyChanged += OnLikesChanged;
            AppServices.Account.SignedInChanged += OnSignedInChanged;
            SizeChanged += OnStageSizeChanged;
            UpNextScroller.ViewChanged += (_, _) => _session?.Focus.NoteScroll();
            SyncAll();
        };
        Unloaded += (_, _) =>
        {
            _player.PropertyChanged -= OnPlayerChanged;
            AppServices.Likes.PropertyChanged -= OnLikesChanged;
            AppServices.Account.SignedInChanged -= OnSignedInChanged;
            SizeChanged -= OnStageSizeChanged;
            StageLyrics.IsActive = false;
        };
    }

    public event Action? StageChanged;

    public FrameworkElement Stage => StageSlot;

    public bool IsVideoShown
    {
        set => ArtworkFrame.Opacity = value ? 0 : 1;
    }

    public bool IsQuiet
    {
        set
        {
            if (_isQuiet == value) return;
            _isQuiet = value;
            StageDock.IsHitTestVisible = !value;
            TheatreAnimations.AnimateOpacity(StageDock, value ? 0.0f : 1.0f, 320);
            var visual = ElementCompositionPreview.GetElementVisual(StageDock);
            var anim = visual.Compositor.CreateScalarKeyFrameAnimation();
            anim.Duration = TimeSpan.FromMilliseconds(360);
            anim.InsertKeyFrame(1.0f, value ? 28f : 0f);
            visual.StartAnimation("Translation.Y", anim);
        }
    }

    /// <summary>The track details and then the dock rise into place after the stage appears.</summary>
    public void AnimateArrival(int delayMs)
    {
        TheatreAnimations.AnimateCascade(TrackInfoPanel, 1, delayMs);
        if (NextUpCard.Visibility == Visibility.Visible) TheatreAnimations.AnimateCascade(NextUpCard, 2, delayMs);
        TheatreAnimations.AnimateCascade(StageDock, 3, delayMs);
    }

    internal void Bind(TheatreSession session)
    {
        if (_session is not null)
        {
            _session.StagePanelChanged -= OnStagePanelChanged;
            _session.Focus.Changed -= OnFocusChanged;
            _session.Router.Changed -= OnRouterChanged;
            _session.PressTriggered -= OnPressTriggered;
        }
        _session = session;
        session.StagePanelChanged += OnStagePanelChanged;
        session.Focus.Changed += OnFocusChanged;
        session.Router.Changed += OnRouterChanged;
        session.PressTriggered += OnPressTriggered;

        TheatreItemWiring.Attach(
            ProgressSlider,
            session,
            new TheatreFocusId.Progress(),
            _ => _player.TogglePlayPause(),
            _ => { },
            cornerRadius: 10,
            outset: 4);

        TheatreItemWiring.Attach(
            VolumeContainer,
            session,
            new TheatreFocusId.Volume(),
            _ => { },
            focused =>
            {
                VolumeContainer.BorderBrush = focused ? TheatreTokens.FocusRingBrush : new SolidColorBrush(Colors.Transparent);
                TheatreAnimations.AnimateSpringScale(VolumeContainer, focused ? 1.05f : 1.0f, 0.5, 0.5, 0.72f, 0.24);
            },
            cornerRadius: 18);

        SyncAll();
    }

    private void OnStageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateCoverBoxConstraints();
        UpdateLenses();
        StageChanged?.Invoke();
    }

    private void UpdateCoverBoxConstraints()
    {
        var panelOpen = _session?.StagePanel is not null;
        var w = ActualWidth > 0 ? ActualWidth : 1280;
        var h = ActualHeight > 0 ? ActualHeight : 800;
        var showsVideo = _player.CurrentTrack?.ShowsVideo == true && !_player.IsPlayingDownload;
        CoverBox.MaxWidth = showsVideo ? w * TheatreTokens.StageVideoWidthFraction : w * TheatreTokens.StageArtworkWidthFraction;
        CoverBox.MaxHeight = h * (panelOpen ? TheatreTokens.StageArtworkPanelHeightFraction : 0.68);
    }

    private void OnRouterChanged() => SyncLyricsActive();

    private void OnStagePanelChanged()
    {
        _isQueueDirty = true;
        SyncPanel(animate: true);
        BuildDockButtons();
        RebuildFocusRows();
        StageChanged?.Invoke();
    }

    private void OnFocusChanged()
    {
        if (_session is null) return;
        var progressFocused = _session.Focus.IsFocused(new TheatreFocusId.Progress());
        ProgressSlider.BorderBrush = progressFocused ? TheatreTokens.FocusRingBrush : new SolidColorBrush(Colors.Transparent);
        UpdateLenses();
    }

    private void OnPressTriggered(int serial)
    {
        if (_session?.Focus.Focus is TheatreFocusId.Control or TheatreFocusId.Progress or TheatreFocusId.Volume)
        {
            _dockLens.TriggerPress(serial);
        }
        else if (_session?.Focus.Focus is TheatreFocusId.Item { Row: "queue" })
        {
            _queueLens.TriggerPress(serial);
        }
    }

    private void UpdateLenses()
    {
        if (_session is null || _session.Router.Screen != TheatreScreen.Stage)
        {
            _dockLens.SetTarget(null);
            _queueLens.SetTarget(null);
            return;
        }
        var id = _session.Focus.Focus;
        if (_session.Focus.IsFocusHidden || id is null)
        {
            _dockLens.SetTarget(null);
            _queueLens.SetTarget(null);
            return;
        }
        if (id is TheatreFocusId.Control or TheatreFocusId.Progress or TheatreFocusId.Volume)
        {
            _dockLens.SetTarget(_session.ResolveLensTarget(_dockLens, id));
            _queueLens.SetTarget(null);
        }
        else if (id is TheatreFocusId.Item { Row: "queue" } or TheatreFocusId.Action { Name: "queue-clear" or "queue-autoplay" })
        {
            _dockLens.SetTarget(null);
            _queueLens.SetTarget(id is TheatreFocusId.Item ? _session.ResolveLensTarget(_queueLens, id) : null);
        }
        else
        {
            _dockLens.SetTarget(null);
            _queueLens.SetTarget(null);
        }
    }

    private void OnLikesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == _player.CurrentTrack?.Id)
        {
            BuildDockButtons();
            RebuildFocusRows();
        }
    }

    private void OnSignedInChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        BuildDockButtons();
        RebuildFocusRows();
    });

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerController.CurrentTime):
            case nameof(PlayerController.Duration):
                ShowPosition();
                break;
            case nameof(PlayerController.Volume):
                ShowVolume();
                break;
            case nameof(PlayerController.Queue):
            case nameof(PlayerController.AutoplayCount):
            case nameof(PlayerController.CurrentIndex):
            case nameof(PlayerController.IsAutoplayEnabled):
            case nameof(PlayerController.IsFindingAutoplayTracks):
                _isQueueDirty = true;
                SyncPanel(animate: false);
                BuildDockButtons();
                RebuildFocusRows();
                break;
            default:
                SyncAll();
                break;
        }
    }

    public void SyncAll()
    {
        if (_session is null) return;
        var track = _player.CurrentTrack;
        var hasTrack = track is not null;
        EmptyState.Visibility = hasTrack ? Visibility.Collapsed : Visibility.Visible;
        StageScene.Visibility = hasTrack ? Visibility.Visible : Visibility.Collapsed;
        StageDock.Visibility = hasTrack ? Visibility.Visible : Visibility.Collapsed;

        if (!hasTrack)
        {
            StageLyrics.IsActive = false;
            if (_session.Router.Screen == TheatreScreen.Stage)
            {
                _session.Focus.SetPageRows(new TheatrePageKey.Section(TheatreScreen.Stage), []);
            }
            return;
        }

        var trackChanged = ShowTrack(track!);
        ShowStatus();
        ShowPosition();
        ShowVolume();
        SyncPanel(animate: false);
        BuildDockButtons();
        if (trackChanged) TriggerTransportWave();
        RebuildFocusRows();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, UpdateLenses);
    }

    private bool ShowTrack(Track track)
    {
        TrackEyebrow.Text = string.IsNullOrWhiteSpace(track.AlbumTitle)
            ? "NOW PLAYING"
            : $"NOW PLAYING · {track.AlbumTitle.ToUpperInvariant()}";
        TrackTitle.Text = track.Title;
        TrackArtist.Text = track.Artist;

        var showsVideo = track.ShowsVideo && !_player.IsPlayingDownload;
        var targetWidth = showsVideo ? 1280 : 720;
        if (StageSlot.Width != targetWidth)
        {
            StageSlot.Width = targetWidth;
            StageSlot.Height = 720;
            StageChanged?.Invoke();
        }
        UpdateCoverBoxConstraints();

        var trackChanged = _shownTrackId != track.Id;
        if (trackChanged)
        {
            var wasSet = _shownTrackId is not null;
            _shownTrackId = track.Id;
            var prevSource = CoverArtwork.Source;
            CoverArtwork.Source = Images.From(track.LargeArtworkUrl ?? track.ArtworkUrl);
            _ = AppServices.Likes.LoadAsync(track);
            if (wasSet)
            {
                _ = AnimateCoverCrossSwapAsync(prevSource);
                TheatreAnimations.AnimateHeroPreview(TrackInfoPanel, fromY: 16f);
            }
        }

        var isPaused = !showsVideo && _player.Status is PlaybackStatus.Paused or PlaybackStatus.Ended;
        TheatreAnimations.AnimateSpringScale(StageSlot, isPaused ? (float)TheatreTokens.PausedArtworkScale : 1.0f, 0.5, 0.5, 0.72f, 0.30);
        return trackChanged;
    }

    private async Task AnimateCoverCrossSwapAsync(ImageSource? previousSource)
    {
        var serial = ++_coverSwapSerial;
        if (previousSource is not null)
        {
            OutgoingCoverArtwork.Source = previousSource;
            OutgoingCoverArtwork.Visibility = Visibility.Visible;
            TheatreAnimations.ResetScaleAndOpacity(OutgoingCoverArtwork);
            TheatreAnimations.AnimateTrackSlideOut(OutgoingCoverArtwork, offsetX: -(float)TheatreTokens.TrackChangeOffset, toScale: (float)TheatreTokens.TrackChangeScale);
        }

        TheatreAnimations.AnimateTrackSlideIn(CoverArtwork, offsetX: (float)TheatreTokens.TrackChangeOffset, fromScale: (float)TheatreTokens.TrackChangeScale);

        await Task.Delay(380);
        if (_coverSwapSerial == serial)
        {
            OutgoingCoverArtwork.Visibility = Visibility.Collapsed;
            OutgoingCoverArtwork.Source = null;
        }
    }

    private void TriggerTransportWave()
    {
        StageControl[] wave =
        [
            StageControl.Shuffle,
            StageControl.Previous,
            StageControl.PlayPause,
            StageControl.Next,
            StageControl.Repeat,
        ];
        for (var i = 0; i < wave.Length; i++)
        {
            if (_dockButtons.TryGetValue(wave[i], out var btn))
            {
                TheatreAnimations.AnimateWaveSwell(btn, delayMs: i * 60);
            }
        }
    }

    private void ShowStatus()
    {
        var waiting = _player.Status is PlaybackStatus.Loading or PlaybackStatus.Buffering;
        LoadingOverlay.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
        LoadingRing.IsActive = waiting;

        if (_player.Status == PlaybackStatus.Failed && _player.Error is { } error && _session is not null)
        {
            ErrorOverlay.Visibility = Visibility.Visible;
            ErrorText.Text = error.Message;
            ErrorButtons.Children.Clear();
            if (error.IsRetryable)
            {
                ErrorButtons.Children.Add(TheatreComponents.CreateActionButton(_session,
                    new TheatreButtonSpec(new TheatreFocusId.Action("stage-retry"), "Try Again", _ => _player.Resume(), "\uE72C", IsProminent: true)));
            }
            if (_player.HasNext)
            {
                ErrorButtons.Children.Add(TheatreComponents.CreateActionButton(_session,
                    new TheatreButtonSpec(new TheatreFocusId.Action("stage-skip"), "Skip", _ => _player.Next(), "\uE893")));
            }
            if (_player.CurrentTrack is { } track)
            {
                ErrorButtons.Children.Add(TheatreComponents.CreateActionButton(_session,
                    new TheatreButtonSpec(new TheatreFocusId.Action("stage-open"), "Open in YouTube", _ => { _player.Pause(); SongActions.Open(track.ExternalUrl); }, "\uE8A7")));
            }
        }
        else
        {
            ErrorOverlay.Visibility = Visibility.Collapsed;
        }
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
        RemainingText.Text = _player.Duration > 0 ? "-" + TimeFormatting.Format(_player.Duration - _player.CurrentTime) : "0:00";
    }

    private void ShowVolume()
    {
        _isSyncingVolume = true;
        VolumeSlider.Value = _player.Volume;
        _isSyncingVolume = false;
        VolumeIcon.Glyph = _player.Volume == 0 ? "\uE74F" : "\uE767";
    }

    private async void SyncPanel(bool animate)
    {
        if (_session is null) return;
        var panel = _session.StagePanel;
        var prevPanel = _shownPanel;
        var panelChanged = panel != prevPanel;
        _shownPanel = panel;
        var serial = ++_panelSerial;

        InfoColumn.VerticalAlignment = panel is null ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        SidePanelRow.Height = panel is null ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        SyncLyricsActive();
        UpdateCoverBoxConstraints();

        if (panel is null)
        {
            NextUpCard.Visibility = Visibility.Visible;
            var next = _player.Upcoming.FirstOrDefault() ?? _player.AutoplayUpcoming.FirstOrDefault();
            if (next is null)
            {
                NextUpCard.Visibility = Visibility.Collapsed;
                _nextUpTrackId = null;
            }
            else
            {
                NextUpTitle.Text = next.Track.Title;
                NextUpArtist.Text = next.Track.Artist;
                if (_nextUpTrackId != next.Track.Id)
                {
                    _nextUpTrackId = next.Track.Id;
                    NextUpArtwork.Source = Images.Thumbnail(next.Track.ArtworkUrl);
                    TheatreAnimations.AnimateHeroPreview(NextUpCard, fromY: 20f);
                }
                else if (animate || panelChanged)
                {
                    TheatreAnimations.AnimateHeroPreview(NextUpCard, fromY: 20f);
                }
            }
        }
        else
        {
            NextUpCard.Visibility = Visibility.Collapsed;
            if (panel == StagePanel.Lyrics)
            {
                StageLyrics.Visibility = Visibility.Visible;
                StageLyrics.IsHitTestVisible = true;
                if (animate) TheatreAnimations.AnimateBudIn(StageLyrics, anchorX: 0.5, anchorY: 1.0, startScale: (float)TheatreTokens.BudMinScale);
            }
            else if (panel == StagePanel.UpNext)
            {
                if (_isQueueDirty)
                {
                    _isQueueDirty = false;
                    BuildUpNextList();
                }
                UpNextPanel.Visibility = Visibility.Visible;
                UpNextPanel.IsHitTestVisible = true;
                if (animate) TheatreAnimations.AnimateBudIn(UpNextPanel, anchorX: 0.5, anchorY: 1.0, startScale: (float)TheatreTokens.BudMinScale);
            }
        }

        FrameworkElement? outgoing = panelChanged
            ? prevPanel switch
            {
                StagePanel.Lyrics when panel != StagePanel.Lyrics => StageLyrics,
                StagePanel.UpNext when panel != StagePanel.UpNext => UpNextPanel,
                _ => null,
            }
            : null;

        if (animate && outgoing is not null)
        {
            outgoing.Visibility = Visibility.Visible;
            outgoing.IsHitTestVisible = false;
            TheatreAnimations.AnimateBudOut(outgoing, anchorX: 0.5, anchorY: 1.0, endScale: (float)TheatreTokens.BudMinScale);
            await Task.Delay(340);
            if (_panelSerial == serial && _shownPanel != prevPanel)
            {
                outgoing.Visibility = Visibility.Collapsed;
                TheatreAnimations.ResetScaleAndOpacity(outgoing);
            }
        }
        else
        {
            if (panel != StagePanel.Lyrics)
            {
                StageLyrics.Visibility = Visibility.Collapsed;
                TheatreAnimations.ResetScaleAndOpacity(StageLyrics);
            }
            if (panel != StagePanel.UpNext)
            {
                UpNextPanel.Visibility = Visibility.Collapsed;
                TheatreAnimations.ResetScaleAndOpacity(UpNextPanel);
            }
        }
    }

    private void SyncLyricsActive()
    {
        StageLyrics.IsActive = _session is { Router.IsActive: true, Router.Screen: TheatreScreen.Stage, StagePanel: StagePanel.Lyrics };
    }

    private void BuildUpNextList()
    {
        if (_session is null) return;
        var upcoming = _player.Upcoming;
        var autoplay = _player.AutoplayUpcoming;

        QueueHeaderButtons.Children.Clear();
        if (upcoming.Count > 0)
        {
            QueueHeaderButtons.Children.Add(TheatreComponents.CreateActionButton(_session,
                new TheatreButtonSpec(new TheatreFocusId.Action("queue-clear"), "Clear", _ => _player.ClearUpNext())));
        }
        QueueHeaderButtons.Children.Add(TheatreComponents.CreateActionButton(_session,
            new TheatreButtonSpec(
                new TheatreFocusId.Action("queue-autoplay"),
                _player.IsAutoplayEnabled ? "Autoplay On" : "Autoplay Off",
                _ => _player.ToggleAutoplay(),
                "\uE945",
                IsProminent: _player.IsAutoplayEnabled)));

        UpNextRows.Children.Clear();
        _queueEdgeFade?.Detach();
        _queueLookahead?.Detach();
        _queueEdgeFade = TheatreScrollEdgeFade.ForBand(UpNextScroller, reach: TheatreTokens.EdgeFadeLength * 0.5);
        _queueLookahead = new TheatreScrollLookahead(UpNextScroller, _session, isHorizontal: false, 24, 24);

        var all = upcoming.Concat(autoplay).ToList();
        UpNextEmptyText.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpNextScroller.Visibility = all.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        for (var i = 0; i < all.Count; i++)
        {
            var item = all[i];
            var isAutoplay = i >= upcoming.Count;
            if (i == upcoming.Count && autoplay.Count > 0)
            {
                UpNextRows.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Margin = new Thickness(16, 12, 0, 4),
                    Children =
                    {
                        new FontIcon { FontSize = 14, Glyph = "\uE945", Foreground = TheatreTokens.SecondaryTextBrush },
                        new TextBlock { Text = "AUTOPLAY", CharacterSpacing = 120, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = TheatreTokens.SecondaryTextBrush },
                    },
                });
            }
            var rowId = new TheatreFocusId.Item("queue", i);
            var row = TheatreComponents.CreateSongRow(_session, new TheatreSongRowSpec(
                rowId,
                item.Track.Title,
                kind =>
                {
                    if (kind == TheatreActionKind.More) _session.ShowQueueItemMenu(item);
                    else _player.SkipTo(item.Index);
                },
                item.Track.Artist,
                item.Track.ArtworkUrl,
                Detail: item.Track.Duration > 0 ? item.Track.DurationText : null,
                Dimmed: isAutoplay));
            _queueEdgeFade.RegisterItem(row, isAutoplay ? 0.72 : 1.0);
            _queueLookahead.RegisterItem(rowId, row);
            UpNextRows.Children.Add(row);
        }
    }

    private void BuildDockButtons()
    {
        if (_session is null || _player.CurrentTrack is not { } track) return;
        _dockButtons.Clear();
        LeadingControls.Children.Clear();
        CenterControls.Children.Clear();
        TrailingMoreHost.Children.Clear();

        if (AppServices.Likes.CanLike(track))
        {
            var liked = AppServices.Likes.IsLiked(track);
            LeadingControls.Children.Add(DockButton(
                StageControl.Like,
                liked ? "\uEB52" : "\uEB51",
                liked ? "Unlike" : "Like",
                isActive: liked,
                onPress: () => _ = ToggleLikeAsync(track)));
        }
        if (track.HasOtherVersions)
        {
            LeadingControls.Children.Add(DockButton(
                StageControl.Version,
                track.ShowsVideo ? "\uE8B2" : "\uEC4F",
                track.ShowsVideo ? "Switch to Song" : "Switch to Video",
                isActive: track.ShowsVideo,
                enabled: !_player.IsSwitchingVersion,
                onPress: () => _ = SwitchVersionAsync(!track.ShowsVideo)));
        }
        LeadingControls.Children.Add(DockButton(
            StageControl.Lyrics,
            "\uE8D2",
            "Lyrics",
            isActive: _session.StagePanel == StagePanel.Lyrics,
            onPress: () => _session.StagePanel = _session.StagePanel == StagePanel.Lyrics ? null : StagePanel.Lyrics));
        LeadingControls.Children.Add(DockButton(
            StageControl.Queue,
            "\uE90B",
            "Up Next",
            isActive: _session.StagePanel == StagePanel.UpNext,
            onPress: () => _session.StagePanel = _session.StagePanel == StagePanel.UpNext ? null : StagePanel.UpNext));

        CenterControls.Children.Add(DockButton(
            StageControl.Shuffle,
            "\uE8B1",
            "Shuffle",
            isActive: _player.IsShuffled,
            onPress: _player.ToggleShuffle));
        CenterControls.Children.Add(DockButton(
            StageControl.Previous,
            "\uE892",
            "Previous",
            enabled: _player.HasPrevious,
            onPress: _player.Previous));
        CenterControls.Children.Add(DockButton(
            StageControl.PlayPause,
            _player.IsActive ? "\uE769" : "\uE768",
            _player.IsActive ? "Pause" : "Play",
            isPrimary: true,
            onPress: _player.TogglePlayPause));
        CenterControls.Children.Add(DockButton(
            StageControl.Next,
            "\uE893",
            "Next",
            enabled: _player.HasNext,
            onPress: _player.Next));
        CenterControls.Children.Add(DockButton(
            StageControl.Repeat,
            _player.RepeatMode == RepeatMode.One ? "\uE8ED" : "\uE8EE",
            "Repeat",
            isActive: _player.RepeatMode != RepeatMode.Off,
            onPress: _player.CycleRepeatMode));

        TrailingMoreHost.Children.Add(DockButton(
            StageControl.More,
            "\uE712",
            "More",
            onPress: () => _session.ShowTrackMenu(track, includeLyricsTiming: true, onLyricsTimingChanged: () => StageLyrics.RefreshTiming())));
    }

    private Border DockButton(
        StageControl control,
        string glyph,
        string label,
        bool isActive = false,
        bool isPrimary = false,
        bool enabled = true,
        Action? onPress = null)
    {
        var side = isPrimary ? 60 : 46;
        var icon = new FontIcon
        {
            FontSize = isPrimary ? 22 : 17,
            Glyph = glyph,
            Foreground = new SolidColorBrush(isPrimary || isActive ? Colors.Black : Colors.White),
        };
        var border = new Border
        {
            Width = side,
            Height = side,
            CornerRadius = new CornerRadius(side / 2.0),
            BorderThickness = new Thickness(1.5),
            Opacity = enabled ? 1.0 : 0.35,
            Child = icon,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(border, label);
        ToolTipService.SetToolTip(border, label);
        _dockButtons[control] = border;

        var id = new TheatreFocusId.Control(control);
        void ApplyVisual(bool focused)
        {
            if (isPrimary || isActive)
            {
                border.Background = new SolidColorBrush(Colors.White);
                border.BorderBrush = focused ? new SolidColorBrush(Colors.White) : new SolidColorBrush(Colors.Transparent);
            }
            else
            {
                border.Background = focused ? TheatreTokens.GlassSurfaceBrush(0.28) : TheatreTokens.GlassSurfaceBrush(0.14);
                border.BorderBrush = focused ? TheatreTokens.FocusRingBrush : new SolidColorBrush(Colors.Transparent);
            }
            TheatreAnimations.AnimateSpringScale(border, focused ? (float)TheatreTokens.FocusedControlScale : 1.0f, 0.5, 0.5, 0.72f, 0.24);
        }

        ApplyVisual(false);
        if (_session is not null)
        {
            TheatreItemWiring.Attach(
                border,
                _session,
                id,
                _ =>
                {
                    if (!enabled) return;
                    TheatreAnimations.AnimatePressBounce(border, _session.Focus.IsFocused(id) ? (float)TheatreTokens.FocusedControlScale : 1.0f);
                    onPress?.Invoke();
                },
                ApplyVisual,
                cornerRadius: side / 2.0,
                outset: 4);
        }
        return border;
    }

    private void RebuildFocusRows()
    {
        if (_session is null || _session.Router.Screen != TheatreScreen.Stage || _player.CurrentTrack is not { } track) return;
        var rows = new List<TheatreFocusRow>();

        if (_session.StagePanel == StagePanel.UpNext)
        {
            var headerItems = new List<TheatreFocusId>();
            if (_player.Upcoming.Count > 0) headerItems.Add(new TheatreFocusId.Action("queue-clear"));
            headerItems.Add(new TheatreFocusId.Action("queue-autoplay"));
            rows.Add(new TheatreFocusRow("queue-header", headerItems));

            var totalQueue = _player.Upcoming.Count + _player.AutoplayUpcoming.Count;
            for (var i = 0; i < totalQueue; i++)
            {
                rows.Add(new TheatreFocusRow($"queue-{i}", [new TheatreFocusId.Item("queue", i)]));
            }
        }

        rows.Add(new TheatreFocusRow("stage-progress", [new TheatreFocusId.Progress()], Adjusts: true));
        var dockRow = new List<TheatreFocusId>();
        if (AppServices.Likes.CanLike(track)) dockRow.Add(new TheatreFocusId.Control(StageControl.Like));
        if (track.HasOtherVersions) dockRow.Add(new TheatreFocusId.Control(StageControl.Version));
        dockRow.Add(new TheatreFocusId.Control(StageControl.Lyrics));
        dockRow.Add(new TheatreFocusId.Control(StageControl.Queue));
        dockRow.Add(new TheatreFocusId.Control(StageControl.Shuffle));
        dockRow.Add(new TheatreFocusId.Control(StageControl.Previous));
        dockRow.Add(new TheatreFocusId.Control(StageControl.PlayPause));
        dockRow.Add(new TheatreFocusId.Control(StageControl.Next));
        dockRow.Add(new TheatreFocusId.Control(StageControl.Repeat));
        dockRow.Add(new TheatreFocusId.Control(StageControl.More));
        dockRow.Add(new TheatreFocusId.Volume());
        rows.Add(new TheatreFocusRow("stage-dock", dockRow, Entry: new TheatreFocusId.Control(StageControl.PlayPause)));

        _session.Focus.SetPageRows(
            new TheatrePageKey.Section(TheatreScreen.Stage),
            rows,
            track.LargeArtworkUrl ?? track.ArtworkUrl);
    }

    private async Task ToggleLikeAsync(Track track)
    {
        try { await AppServices.Likes.ToggleAsync(track); }
        catch (Exception error) { _session?.Notice(AppError.From(error)); }
    }

    private async Task SwitchVersionAsync(bool toVideo)
    {
        try { await _player.SwitchVersionAsync(toVideo); }
        catch (Exception error) { _session?.Notice(AppError.From(error)); }
    }

    private void ProgressSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isShowingPosition) return;
        if (_isScrubbing)
        {
            ElapsedText.Text = TimeFormatting.Format(e.NewValue);
            return;
        }
        _player.Seek(e.NewValue);
    }

    private void FinishScrubbing()
    {
        if (!_isScrubbing) return;
        _isScrubbing = false;
        _player.Seek(ProgressSlider.Value);
    }

    private void VolumeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isSyncingVolume || _player is null) return;
        _player.SetVolume((int)Math.Round(e.NewValue));
    }
}
