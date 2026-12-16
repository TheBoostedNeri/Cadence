using System.ComponentModel;
using System.Diagnostics;
using Cadence.Core.Config;
using Cadence.Core.Lyrics;
using Cadence.Core.Models;
using Cadence.Core.Playback;
using Cadence.Core.Theatre;
using Cadence.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Cadence.Controls;

/// <summary>
/// Synced and plain lyrics from LRCLIB, with tap-to-seek, timing offsets, and optional
/// word-by-word sweep. Shared by Now Playing and Theatre Mode's stage.
/// </summary>
public sealed partial class LyricsView : UserControl
{
    /// <summary>The current lyric line sits this far down the panel, so the next lines show.</summary>
    private const double LyricLinePlacement = 0.3;

    private readonly PlayerController _player = AppServices.Player;
    private readonly DispatcherTimer _sweepTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private SongLyrics? _lyrics;
    private string? _lyricsTrackId;
    private double? _lyricsDuration;
    private CancellationTokenSource? _lyricsLoad;
    private LyricLine? _currentLine;
    /// <summary>The player reports its position four times a second; the sweep moves between reports.</summary>
    private double _reportedTime;
    private readonly Stopwatch _sinceReport = new();
    private bool _isLoaded;
    private ScrollViewer? _lyricsScroller;
    private bool _hasBandBlur;

    public double EdgeFadeLength { get; set; }

    public LyricsView()
    {
        InitializeComponent();
        LyricsNote.IsOpen = false;
        _sweepTimer.Tick += (_, _) => UpdatePosition(isTick: true);
        Loaded += (_, _) =>
        {
            _isLoaded = true;
            _player.PropertyChanged += OnPlayerChanged;
            AppServices.Settings.PropertyChanged += OnSettingsChanged;
            HookEdgeFade();
            SyncFromPlayer();
        };
        Unloaded += (_, _) =>
        {
            _isLoaded = false;
            _player.PropertyChanged -= OnPlayerChanged;
            AppServices.Settings.PropertyChanged -= OnSettingsChanged;
            if (_lyricsScroller is not null) _lyricsScroller.ViewChanged -= OnLyricsScrolled;
            _lyricsScroller = null;
            _sweepTimer.Stop();
        };
    }

    public bool IsActive
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (value)
            {
                _currentLine = null;
                SyncFromPlayer();
            }
            else
            {
                _sweepTimer.Stop();
            }
        }
    } = true;

    /// <summary>Re-highlights and scrolls after a timing offset change.</summary>
    public void RefreshTiming()
    {
        _currentLine = null;
        UpdatePosition(isTick: false);
        MarkLines();
    }

    private void SyncFromPlayer()
    {
        if (!_isLoaded) return;
        _reportedTime = _player.CurrentTime;
        _sinceReport.Restart();
        if (_player.CurrentTrack?.Id != _lyricsTrackId) LoadLyrics();
        else UpdatePosition(isTick: false);
        ShowSweepTimer();
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(Core.Library.AppSettings.IsWordSweepEnabled)) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            MarkLines();
            ShowSweepTimer();
        });
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerController.CurrentTrack):
                if (_player.CurrentTrack?.Id != _lyricsTrackId) LoadLyrics();
                break;
            case nameof(PlayerController.Status):
                ShowSweepTimer();
                break;
            case nameof(PlayerController.CurrentTime):
                _reportedTime = _player.CurrentTime;
                _sinceReport.Restart();
                UpdatePosition(isTick: false);
                break;
            case nameof(PlayerController.Duration):
                ReloadForDurationIfNeeded();
                break;
        }
    }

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
            ShowStatus(null, "", "");
            return;
        }
        _ = LoadLyricsAsync(track);
    }

    private async Task LoadLyricsAsync(Track track)
    {
        var load = _lyricsLoad = new CancellationTokenSource();
        var duration = _player.Duration > 0 ? _player.Duration : track.Duration;
        _lyricsDuration = duration;
        ShowStatus(true, "", "Finding lyrics…");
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
            ShowStatus(false, appError.Title, appError.Message, canRetry: appError.IsRetryable);
        }
    }

    /// <summary>The song's length is known once the video loads; a very different length can match other lyrics.</summary>
    private void ReloadForDurationIfNeeded()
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
                DispatcherQueue.TryEnqueue(HookEdgeFade);
                if (track.IsMusicVideo)
                {
                    LyricsNote.Message = "Lyrics hold still during music videos. Switch to Song to follow along.";
                    LyricsNote.IsOpen = true;
                }
                UpdatePosition(isTick: false);
                break;
            case SongLyrics.Plain plain:
                LyricsStatus.Visibility = Visibility.Collapsed;
                PlainLyrics.Visibility = Visibility.Visible;
                PlainLyricsText.Text = plain.Text;
                LyricsNote.Message = "These lyrics aren't time-synced.";
                LyricsNote.IsOpen = true;
                break;
            case SongLyrics.Instrumental:
                ShowStatus(false, "Instrumental", "This track has no lyrics.");
                break;
            default:
                ShowStatus(false, "No Lyrics Found", "LRCLIB doesn't have lyrics for this song yet.");
                break;
        }
        ShowSweepTimer();
    }

    private void ShowStatus(bool? isLoading, string title, string message, bool canRetry = false)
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
        _isLoaded && IsActive && Visibility == Visibility.Visible && _lyrics is SongLyrics.Synced && _player.CurrentTrack is { IsMusicVideo: false };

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

    private void UpdatePosition(bool isTick)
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
        if (EdgeFadeLength > 0 && args.ItemContainer is FrameworkElement container) UpdateContainerEdgeFade(container);
    }

    private void HookEdgeFade()
    {
        if (EdgeFadeLength <= 0 || _lyricsScroller is not null) return;
        _lyricsScroller = SongList.FindScrollViewer(LyricsList);
        if (_lyricsScroller is not null)
        {
            if (!_hasBandBlur)
            {
                _hasBandBlur = true;
                Cadence.Theatre.TheatreGlassEffects.AttachBandProgressiveBlur(LyricsEdgeBlurOverlay, _lyricsScroller, EdgeFadeLength, EdgeFadeLength, 7.5f);
            }
            _lyricsScroller.ViewChanged += OnLyricsScrolled;
            UpdateAllEdgeFades();
        }
    }

    private void OnLyricsScrolled(object? sender, ScrollViewerViewChangedEventArgs e) => UpdateAllEdgeFades();

    private void UpdateAllEdgeFades()
    {
        if (EdgeFadeLength <= 0 || _lyricsScroller is null) return;
        for (var i = 0; i < LyricsList.Items.Count; i++)
        {
            if (LyricsList.ContainerFromIndex(i) is FrameworkElement container)
            {
                UpdateContainerEdgeFade(container);
            }
        }
    }

    private void UpdateContainerEdgeFade(FrameworkElement container)
    {
        if (_lyricsScroller is not { XamlRoot: not null } scroller || container.XamlRoot is null || container.ActualHeight <= 0) return;
        var viewH = scroller.ViewportHeight > 0 ? scroller.ViewportHeight : scroller.ActualHeight;
        if (viewH <= 0) return;
        try
        {
            var y = container.TransformToVisual(scroller).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            var factor = TheatreScrollMath.BandEdgeClearance(y + container.ActualHeight * 0.5, viewH, reach: EdgeFadeLength);
            ElementCompositionPreview.GetElementVisual(container).Opacity = (float)factor;
        }
        catch { }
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
        var sung = ActualTheme == ElementTheme.Dark ? Colors.White : Colors.Black;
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
