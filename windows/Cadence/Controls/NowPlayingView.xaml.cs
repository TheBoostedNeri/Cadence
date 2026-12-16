using System.Collections.ObjectModel;
using System.ComponentModel;
using Cadence.Core.Config;
using Cadence.Core.Models;
using Cadence.Core.Playback;
using Cadence.Helpers;
using Cadence.Pages;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Cadence.Controls;

/// <summary>
/// Now Playing: the artwork, or the stage the main window puts YouTube's video over, the song with
/// its Song and Video switch, like button and menu, and a panel with Up Next or synced lyrics.
/// </summary>
public sealed partial class NowPlayingView : UserControl
{
    private const double NarrowWidth = 960;

    private readonly PlayerController _player = AppServices.Player;
    private readonly ObservableCollection<QueueItem> _upNext = [];
    private bool _isQueueUpdatePending;
    private string? _shownTrackId;

    public NowPlayingView()
    {
        InitializeComponent();
        UpNextList.ItemsSource = _upNext;
        PanelSelector.Loaded += (_, _) => SelectPanel(_showsLyrics);
        ErrorBar.IsOpen = false;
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
            LyricsPanel.IsActive = value && LyricsPanel.Visibility == Visibility.Visible;
            if (value)
            {
                ShowAll();
                CloseButton.Focus(FocusState.Programmatic);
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
                break;
            case nameof(PlayerController.IsSwitchingVersion):
                ShowVersionSwitch();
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
            LyricsPanel.RefreshTiming();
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
        LyricsPanel.RefreshTiming();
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
        LyricsPanel.IsActive = IsShown && !isNarrow && showsLyrics;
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
}
