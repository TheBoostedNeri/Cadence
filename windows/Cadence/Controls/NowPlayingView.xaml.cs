using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using Cadence.Core.Config;
using Cadence.Core.Lyrics;
using Cadence.Core.Models;
using Cadence.Core.Playback;
using Cadence.Helpers;
using Cadence.Pages;
using Cadence.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace Cadence.Controls;

/// <summary>
/// Now Playing: the artwork, or the stage the main window puts YouTube's video over, the song with
/// its Song and Video switch, like button and menu, and a panel with Up Next or synced lyrics.
/// </summary>
public sealed partial class NowPlayingView : UserControl
{
    private const double NarrowWidth = 960;
    /// <summary>The current lyric line sits this far down the panel, so the next lines show.</summary>
    private const double LyricLinePlacement = 0.3;

    private readonly PlayerController _player = AppServices.Player;
    private readonly ObservableCollection<QueueItem> _upNext = [];
    private readonly DispatcherTimer _sweepTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private bool _isQueueUpdatePending;
    private string? _shownTrackId;

    // Lyrics
    private SongLyrics? _lyrics;
    private string? _lyricsTrackId;
    private double? _lyricsDuration;
    private CancellationTokenSource? _lyricsLoad;
    private LyricLine? _currentLine;
    /// <summary>The player reports its position four times a second; the sweep moves between reports.</summary>
    private double _reportedTime;
    private readonly Stopwatch _sinceReport = new();

    public NowPlayingView()
    {
        InitializeComponent();
        UpNextList.ItemsSource = _upNext;
        PanelSelector.Loaded += (_, _) => SelectPanel(_showsLyrics);
        ErrorBar.IsOpen = false;
        LyricsNote.IsOpen = false;
        _sweepTimer.Tick += (_, _) => UpdateLyricsPosition(isTick: true);
        Loaded += (_, _) =>
        {
            _player.PropertyChanged += OnPlayerChanged;
            AppServices.Likes.PropertyChanged += OnLikesChanged;
            AppServices.Account.SignedInChanged += OnSignedInChanged;
            ShowAll();
        };
        Unloaded += (_, _) =>
        {
            _player.PropertyChanged -= OnPlayerChanged;
            AppServices.Likes.PropertyChanged -= OnLikesChanged;
            AppServices.Account.SignedInChanged -= OnSignedInChanged;
            _sweepTimer.Stop();
        };
        SizeChanged += (_, args) => ShowPanelForWidth(args.NewSize.Width);
    }

    public event Action? CloseRequested;

    /// <summary>The artwork changed shape, so the video's spot moved.</summary>
    public event Action? StageChanged;

    /// <summary>Where the main window places YouTube's video.</summary>
    public FrameworkElement Stage => StageSlot;

    public bool IsShown
    {
        get;
        set
        {
            field = value;
            if (value)
            {
                ShowAll();
                CloseButton.Focus(FocusState.Programmatic);
            }
            else
            {
                _sweepTimer.Stop();
            }
        }
    }

    /// <summary>Hides the artwork while the video plays over it.</summary>
    public bool IsVideoShown { set => ArtworkFrame.Opacity = value ? 0 : 1; }

    public void ShowLyricsPanel() => SelectPanel(lyrics: true);

    public void ShowUpNextPanel() => SelectPanel(lyrics: false);

    /// <summary>Which panel shows. Kept here because the selector bar drops a selection made
    /// before it has loaded, which is the case the first time Now Playing opens.</summary>
    private bool _showsLyrics;

    private void SelectPanel(bool lyrics)
    {
        _showsLyrics = lyrics;
        UpNextTab.IsSelected = !lyrics;
        LyricsTab.IsSelected = lyrics;
        PanelSelector.SelectedItem = lyrics ? LyricsTab : UpNextTab;
        ShowPanel();
    }

    private void ShowAll()
    {
        ShowTrack();
        ShowModes();
        ScheduleQueueUpdate();
        ShowError();
        ShowPanel();
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerController.CurrentTrack):
                ShowTrack();
                ScheduleQueueUpdate();
                break;
            case nameof(PlayerController.Queue):
            case nameof(PlayerController.AutoplayCount):
            case nameof(PlayerController.CurrentIndex):
                ScheduleQueueUpdate();
                break;
            case nameof(PlayerController.IsShuffled):
            case nameof(PlayerController.RepeatMode):
            case nameof(PlayerController.IsAutoplayEnabled):
            case nameof(PlayerController.IsFindingAutoplayTracks):
                ShowModes();
                break;
            case nameof(PlayerController.Status):
            case nameof(PlayerController.Error):
                ShowError();
                ShowSweepTimer();
                break;
            case nameof(PlayerController.IsSwitchingVersion):
                ShowVersionSwitch();
                break;
            case nameof(PlayerController.CurrentTime):
                _reportedTime = _player.CurrentTime;
                _sinceReport.Restart();
                UpdateLyricsPosition(isTick: false);
                break;
            case nameof(PlayerController.Duration):
                ReloadLyricsForDurationIfNeeded();
                break;
        }
    }

    private void OnLikesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == _player.CurrentTrack?.Id) ShowLike();
    }

    private void OnSignedInChanged() => DispatcherQueue.TryEnqueue(ShowLike);

    // The song

    private void ShowTrack()
    {
        var track = _player.CurrentTrack;
        TitleText.Text = track?.Title ?? "";
        ArtistLink.Content = track?.Artist ?? "";
        if (track?.Id != _shownTrackId)
        {
            _shownTrackId = track?.Id;
            Artwork.Source = Images.From(track?.LargeArtworkUrl ?? track?.ArtworkUrl);
            if (track is not null) _ = AppServices.Likes.LoadAsync(track);
        }
        MoreButton.IsEnabled = track is not null;
        ShowVersionSwitch();
        ShowLike();
        if (track?.Id != _lyricsTrackId) LoadLyrics();
    }

    /// <summary>Catalog artwork is square and YouTube's is wide; the frame takes the picture's shape.</summary>
    private void Artwork_ImageOpened(object sender, RoutedEventArgs e)
    {
        if (Artwork.Source is not BitmapImage { PixelHeight: > 0 } image) return;
        var isWide = (double)image.PixelWidth / image.PixelHeight > 1.3;
        ArtworkFrame.Width = isWide ? StageSlot.Width : StageSlot.Height;
        StageChanged?.Invoke();
    }

    private void ShowVersionSwitch()
    {
        var track = _player.CurrentTrack;
        VersionSwitch.Visibility = track?.HasOtherVersions == true ? Visibility.Visible : Visibility.Collapsed;
        var isVideo = track?.IsMusicVideo == true;
        SongButton.IsChecked = !isVideo;
        VideoButton.IsChecked = isVideo;
        SongButton.IsEnabled = VideoButton.IsEnabled = !_player.IsSwitchingVersion;
        SwitchingRing.IsActive = _player.IsSwitchingVersion;
    }

    private void ShowLike()
    {
        var track = _player.CurrentTrack;
        var likes = AppServices.Likes;
        LikeButton.Visibility = track is not null && likes.CanLike(track) ? Visibility.Visible : Visibility.Collapsed;
        var isLiked = track is not null && likes.IsLiked(track);
        LikeIcon.Glyph = isLiked ? "" : "";
        var label = isLiked ? "Unlike" : "Like";
        AutomationProperties.SetName(LikeButton, label);
        ToolTipService.SetToolTip(LikeButton, label);
    }

    private void ShowError()
    {
        if (_player.Status == PlaybackStatus.Failed && _player.Error is { } error)
        {
            ErrorBar.Title = error.Title;
            ErrorBar.Message = error.Message;
            ErrorBar.IsOpen = true;
        }
        else
        {
            ErrorBar.IsOpen = false;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void Artist_Click(object sender, RoutedEventArgs e)
    {
        if (_player.CurrentTrack is { } track) Navigator.Navigate(typeof(ArtistPage), track);
    }

    private async void Like_Click(object sender, RoutedEventArgs e)
    {
        if (_player.CurrentTrack is not { } track) return;
        try { await AppServices.Likes.ToggleAsync(track); }
        catch (Exception error) { await Navigator.ShowErrorAsync(AppError.From(error)); }
    }

    private void Song_Click(object sender, RoutedEventArgs e) => _ = SwitchAsync(toVideo: false);

    private void Video_Click(object sender, RoutedEventArgs e) => _ = SwitchAsync(toVideo: true);

    private async Task SwitchAsync(bool toVideo)
    {
        var track = _player.CurrentTrack;
        if (track is null || track.IsMusicVideo == toVideo)
        {
            ShowVersionSwitch();
            return;
        }
        try
        {
            await _player.SwitchVersionAsync(toVideo);
        }
        catch (Exception error)
        {
            await Navigator.ShowErrorAsync(AppError.From(error));
        }
        ShowVersionSwitch();
    }

    private void Retry_Click(object sender, RoutedEventArgs e) => _player.Resume();

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (_player.HasNext) _player.Next(); else ErrorBar.IsOpen = false;
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (_player.CurrentTrack is not { } track) return;
        var menu = SongActions.Menu(track, includesQueueing: false);
        var timing = new MenuFlyoutSubItem { Text = "Lyrics Timing", Icon = new FontIcon { Glyph = "" } };
        timing.Items.Add(SongActions.Item("Show Lyrics Earlier", "", () => AdjustLyrics(-LyricsPolicy.OffsetStep)));
        timing.Items.Add(SongActions.Item("Show Lyrics Later", "", () => AdjustLyrics(LyricsPolicy.OffsetStep)));
        timing.Items.Add(SongActions.Item("Reset Timing", "", () =>
        {
            AppServices.Lyrics.SetOffset(0, track);
            Toast.Show("Lyrics timing reset");
            UpdateLyricsPosition(isTick: false);
        }));
        // After Go to Artist, before Share.
        menu.Items.Insert(3, timing);
        menu.ShowAt(MoreButton);
    }

    private void AdjustLyrics(double delta)
    {
        if (_player.CurrentTrack is not { } track) return;
        AppServices.Lyrics.AdjustOffset(delta, track);
        var offset = AppServices.Lyrics.Offset(track);
        Toast.Show(offset == 0 ? "Lyrics timing reset" : $"Lyrics {Math.Abs(offset):0.0} s {(offset > 0 ? "later" : "earlier")}");
        _currentLine = null;
        UpdateLyricsPosition(isTick: false);
    }

    // Panels

    private void PanelSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem is null) return;
        _showsLyrics = sender.SelectedItem == LyricsTab;
        ShowPanel();
    }

    private void ShowPanel()
    {
        var showsLyrics = _showsLyrics;
        var isNarrow = ActualWidth > 0 && ActualWidth < NarrowWidth;
        UpNextPanel.Visibility = !isNarrow && !showsLyrics ? Visibility.Visible : Visibility.Collapsed;
        LyricsPanel.Visibility = !isNarrow && showsLyrics ? Visibility.Visible : Visibility.Collapsed;
        if (showsLyrics)
        {
            _currentLine = null;
            UpdateLyricsPosition(isTick: false);
        }
        ShowSweepTimer();
    }

    private void ShowPanelForWidth(double width)
    {
        var isNarrow = width < NarrowWidth;
        PanelColumn.Width = isNarrow ? new GridLength(0) : new GridLength(400);
        PanelSelector.Visibility = isNarrow ? Visibility.Collapsed : Visibility.Visible;
        ShowPanel();
    }

    // Up Next

    private void ShowModes()
    {
        ShuffleButton.IsChecked = _player.IsShuffled;
        var repeat = _player.RepeatMode;
        RepeatButton.IsChecked = repeat != RepeatMode.Off;
        RepeatIcon.Glyph = repeat == RepeatMode.One ? "" : "";
        RepeatText.Text = repeat switch { RepeatMode.All => "Repeat All", RepeatMode.One => "Repeat One", _ => "Repeat" };
        AutomationProperties.SetName(RepeatButton, RepeatText.Text);
        AutoplayButton.IsChecked = _player.IsAutoplayEnabled;
        AutoplayCaption.Text = _player.IsFindingAutoplayTracks ? "Finding more music…" : "Similar music";
        var hasTrack = _player.CurrentTrack is not null;
        ShuffleButton.IsEnabled = RepeatButton.IsEnabled = hasTrack;
        ScheduleQueueUpdate();
    }

    /// <summary>A queue edit changes several properties at once; the lists are rebuilt once after.</summary>
    private void ScheduleQueueUpdate()
    {
        if (_isQueueUpdatePending) return;
        _isQueueUpdatePending = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _isQueueUpdatePending = false;
            ShowQueue();
        });
    }

    private void ShowQueue()
    {
        var upcoming = _player.Upcoming;
        _upNext.Clear();
        foreach (var item in upcoming) _upNext.Add(item);
        UpNextEmpty.Visibility = upcoming.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = upcoming.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        var autoplay = _player.AutoplayUpcoming;
        AutoplayList.ItemsSource = autoplay;
        AutoplaySection.Visibility = _player.IsAutoplayEnabled && (autoplay.Count > 0 || _player.IsFindingAutoplayTracks)
            ? Visibility.Visible
            : Visibility.Collapsed;
        AutoplayHint.Visibility = upcoming.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Shuffle_Click(object sender, RoutedEventArgs e) => _player.ToggleShuffle();

    private void Repeat_Click(object sender, RoutedEventArgs e) => _player.CycleRepeatMode();

    private void Autoplay_Click(object sender, RoutedEventArgs e) => _player.ToggleAutoplay();

    private void Clear_Click(object sender, RoutedEventArgs e) => _player.ClearUpNext();

    private void Queue_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is QueueItem item) _player.SkipTo(item.Index);
    }

    private void QueueMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: QueueItem item } button) return;
        var menu = SongActions.Menu(item.Track, includesQueueing: false);
        menu.Items.Insert(0, SongActions.Item("Play Next", "", () => _player.PlayNext(queuedAt: item.Index)));
        menu.Items.Insert(1, SongActions.Item("Remove from Up Next", "", () => _player.RemoveQueued(item.Index)));
        menu.Items.Insert(2, new MenuFlyoutSeparator());
        menu.ShowAt(button);
    }

    private void UpNextList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (args.Items.FirstOrDefault() is not QueueItem item || _player.CurrentIndex is not { } current) return;
        var to = _upNext.IndexOf(item);
        var from = item.Index - (current + 1);
        if (to >= 0 && to != from) _player.MoveUpNext(from, to);
        else ScheduleQueueUpdate();
    }

    // Lyrics

    private void LoadLyrics()
    {
        _lyricsLoad?.Cancel();
        _lyrics = null;
        _currentLine = null;
        LyricsList.ItemsSource = null;
        var track = _player.CurrentTrack;
        _lyricsTrackId = track?.Id;
        if (track is null)
        {
            ShowLyricsStatus(null, "", "");
            return;
        }
        _ = LoadLyricsAsync(track);
    }

    private async Task LoadLyricsAsync(Track track)
    {
        var load = _lyricsLoad = new CancellationTokenSource();
        var duration = _player.Duration > 0 ? _player.Duration : track.Duration;
        _lyricsDuration = duration;
        ShowLyricsStatus(true, "", "Finding lyrics…");
        try
        {
            var lyrics = await AppServices.Lyrics.LyricsAsync(track, duration, load.Token);
            if (load.IsCancellationRequested) return;
            ShowLyrics(lyrics, track);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (load.IsCancellationRequested) return;
            var appError = AppError.From(error);
            ShowLyricsStatus(false, appError.Title, appError.Message, canRetry: appError.IsRetryable);
        }
    }

    /// <summary>The song's length is known once the video loads; a very different length can match other lyrics.</summary>
    private void ReloadLyricsForDurationIfNeeded()
    {
        if (_player.CurrentTrack is not { } track || track.Id != _lyricsTrackId || _player.Duration <= 0) return;
        if (_lyricsDuration is { } used && Math.Abs(used - _player.Duration) < 2) return;
        _lyricsDuration = _player.Duration;
        _ = LoadLyricsAsync(track);
    }

    private void ShowLyrics(SongLyrics? lyrics, Track track)
    {
        _lyrics = lyrics;
        _currentLine = null;
        PlainLyrics.Visibility = Visibility.Collapsed;
        LyricsList.Visibility = Visibility.Collapsed;
        LyricsNote.IsOpen = false;
        switch (lyrics)
        {
            case SongLyrics.Synced synced:
                LyricsStatus.Visibility = Visibility.Collapsed;
                LyricsList.Visibility = Visibility.Visible;
                LyricsList.ItemsSource = synced.Lines;
                if (track.IsMusicVideo)
                {
                    LyricsNote.Message = "Lyrics hold still during music videos. Switch to Song to follow along.";
                    LyricsNote.IsOpen = true;
                }
                UpdateLyricsPosition(isTick: false);
                break;
            case SongLyrics.Plain plain:
                LyricsStatus.Visibility = Visibility.Collapsed;
                PlainLyrics.Visibility = Visibility.Visible;
                PlainLyricsText.Text = plain.Text;
                LyricsNote.Message = "These lyrics aren't time-synced.";
                LyricsNote.IsOpen = true;
                break;
            case SongLyrics.Instrumental:
                ShowLyricsStatus(false, "Instrumental", "This track has no lyrics.");
                break;
            default:
                ShowLyricsStatus(false, "No Lyrics Found", "LRCLIB doesn't have lyrics for this song yet.");
                break;
        }
        ShowSweepTimer();
    }

    private void ShowLyricsStatus(bool? isLoading, string title, string message, bool canRetry = false)
    {
        LyricsList.Visibility = Visibility.Collapsed;
        PlainLyrics.Visibility = Visibility.Collapsed;
        LyricsNote.IsOpen = false;
        LyricsStatus.Visibility = Visibility.Visible;
        LyricsRing.IsActive = isLoading == true;
        LyricsRing.Visibility = isLoading == true ? Visibility.Visible : Visibility.Collapsed;
        LyricsStatusTitle.Text = title;
        LyricsStatusTitle.Visibility = title.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        LyricsStatusMessage.Text = message;
        LyricsRetryButton.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LyricsRetry_Click(object sender, RoutedEventArgs e) => LoadLyrics();

    /// <summary>Synced lyrics follow the song, except in music videos, whose intros throw the timing off.</summary>
    private bool FollowsLyrics =>
        IsShown && LyricsPanel.Visibility == Visibility.Visible && _lyrics is SongLyrics.Synced && _player.CurrentTrack is { IsMusicVideo: false };

    private double LyricsPosition(bool interpolated)
    {
        var time = _reportedTime;
        if (interpolated && _player.Status == PlaybackStatus.Playing && _sinceReport.IsRunning)
        {
            time += Math.Min(_sinceReport.Elapsed.TotalSeconds, PlaybackPolicy.ProgressInterval * 2);
        }
        var offset = _player.CurrentTrack is { } track ? AppServices.Lyrics.Offset(track) : 0;
        // Positive offsets show lyrics later.
        return time - offset;
    }

    private void UpdateLyricsPosition(bool isTick)
    {
        if (!FollowsLyrics || _lyrics is not SongLyrics.Synced synced) return;
        var position = LyricsPosition(interpolated: isTick || AppServices.Settings.IsWordSweepEnabled);
        var line = LrcParser.LineAt(synced.Lines, position);
        if (line != _currentLine)
        {
            _currentLine = line;
            MarkLines();
            if (line is not null) ScrollTo(line);
        }
        if (AppServices.Settings.IsWordSweepEnabled && line is not null) Sweep(line, position);
    }

    private void ShowSweepTimer()
    {
        var runs = FollowsLyrics && AppServices.Settings.IsWordSweepEnabled && _player.Status == PlaybackStatus.Playing;
        if (runs && !_sweepTimer.IsEnabled) _sweepTimer.Start();
        else if (!runs && _sweepTimer.IsEnabled) _sweepTimer.Stop();
    }

    private void LyricsList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is LyricLine line && SongList.Find<TextBlock>(args.ItemContainer, "LineText") is { } text) Mark(text, line);
    }

    private void MarkLines()
    {
        for (var index = 0; index < LyricsList.Items.Count; index++)
        {
            if (LyricsList.ContainerFromIndex(index) is DependencyObject container
                && LyricsList.Items[index] is LyricLine line
                && SongList.Find<TextBlock>(container, "LineText") is { } text)
            {
                Mark(text, line);
            }
        }
    }

    private void Mark(TextBlock text, LyricLine line)
    {
        var isCurrent = line == _currentLine && FollowsLyrics;
        text.Opacity = isCurrent || !FollowsLyrics ? 1 : 0.4;
        if (!isCurrent || !AppServices.Settings.IsWordSweepEnabled) text.ClearValue(TextBlock.ForegroundProperty);
    }

    /// <summary>Lights the current line up word by word. LRCLIB only times whole lines, so the pace
    /// is estimated from the line's length.</summary>
    private void Sweep(LyricLine line, double position)
    {
        if (LyricsList.ContainerFromItem(line) is not DependencyObject container || SongList.Find<TextBlock>(container, "LineText") is not { } text) return;
        var progress = Math.Clamp((position - line.Time + LyricsPolicy.HighlightLead) / line.SweepDuration, 0, 1);
        var sung = (Application.Current.Resources["TextFillColorPrimaryBrush"] as SolidColorBrush)?.Color ?? Colors.White;
        var unsung = Color.FromArgb((byte)(sung.A * 0.4), sung.R, sung.G, sung.B);
        if (text.Foreground is not LinearGradientBrush brush || brush.GradientStops.Count != 2)
        {
            brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 0) };
            brush.GradientStops.Add(new GradientStop());
            brush.GradientStops.Add(new GradientStop());
            text.Foreground = brush;
        }
        brush.GradientStops[0].Color = sung;
        brush.GradientStops[0].Offset = progress;
        brush.GradientStops[1].Color = unsung;
        brush.GradientStops[1].Offset = progress;
    }

    private void ScrollTo(LyricLine line)
    {
        if (SongList.FindScrollViewer(LyricsList) is not { } scroller) return;
        if (LyricsList.ContainerFromItem(line) is not UIElement container)
        {
            LyricsList.ScrollIntoView(line, ScrollIntoViewAlignment.Leading);
            return;
        }
        var top = container.TransformToVisual((UIElement)scroller.Content).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
        scroller.ChangeView(null, Math.Max(0, top - scroller.ViewportHeight * LyricLinePlacement), null, disableAnimation: false);
    }

    private void LyricLine_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LyricLine line || _player.CurrentTrack is not { } track) return;
        // Play from this line.
        _player.Seek(Math.Max(0, line.Time + AppServices.Lyrics.Offset(track)));
        if (!_player.IsActive) _player.Resume();
    }
}
