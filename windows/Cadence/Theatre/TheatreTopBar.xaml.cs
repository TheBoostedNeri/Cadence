using System.ComponentModel;
using System.Diagnostics;
using Cadence.Core.Playback;
using Cadence.Core.Theatre;
using Cadence.Helpers;
using Cadence.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace Cadence.Theatre;

/// <summary>
/// Theatre Mode's floating liquid-glass top bar ported from <c>TheatreTopBar.kt</c>:
/// 3-slot sliding layout, collapsible tab labels with 150ms hover dwell growth, dual-capsule
/// SDF smooth-union droplet lens, and Dynamic Island split/merge chip flow with liquid glass necking.
/// </summary>
public sealed partial class TheatreTopBar : UserControl
{
    private const double MergeSpacing = 8.0;
    private const double TearSpacing = 56.0;
    private const double RestDropletK = 1.5;
    private const double MaxDropletK = 22.0;
    private const double DropletSpeedThreshold = 180.0;
    private const double DropletAlphaOut = 0.24;

    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly Stopwatch _frameClock = Stopwatch.StartNew();
    private double _lastFrameSeconds;
    private bool _isFrameLoopHooked;

    // Section tabs & collapsible label spring state
    private sealed class TabState
    {
        public required TheatreScreen Screen { get; init; }
        public required Border OuterSlot { get; init; }
        public required Grid Pill { get; init; }
        public required FontIcon Icon { get; init; }
        public required Border LabelHost { get; init; }
        public required TextBlock Label { get; init; }
        public required CapsuleRippleEffect Ripple { get; init; }
        public double MeasuredLabelWidth { get; set; }
        public readonly DampedSpring LabelFraction = DampedSpring.Focus(0.005, 0.02);
        public readonly DampedSpring GrowScale = DampedSpring.Focus(0.005, 0.02);
        public bool IsSelected { get; set; }
        public bool IsGrown { get; set; }
        public int HoverSerial { get; set; }
    }

    private readonly Dictionary<TheatreScreen, TabState> _tabs = [];
    private readonly Dictionary<TheatreFocusId, FrameworkElement> _pillTargets = [];

    // SDF surfaces & dual droplet lens motions
    private readonly TheatreSdfImageHost _dropletSurface = new();
    private readonly TheatreSdfImageHost _mergedBarSurface = new();
    private readonly CapsuleRippleEffect _dropletRipple = new();
    private readonly CapsuleRippleEffect _dropFlowRipple = new();
    private readonly TheatreLensMotion _selectionMotion = new();
    private readonly TheatreLensMotion _focusMotion = new();

    // Dynamic Island chip <-> Stage tab transfer springs
    private readonly DampedSpring _dropLeft = DampedSpring.Expand();
    private readonly DampedSpring _dropTop = DampedSpring.Expand();
    private readonly DampedSpring _dropWidth = DampedSpring.Expand();
    private readonly DampedSpring _dropHeight = DampedSpring.Expand();
    private readonly DampedSpring _bouncePx = DampedSpring.Bounce();
    private readonly DampedSpring _reachPx = new(0.45, 1.0, 0.25, 1.0);
    private readonly DampedSpring _stageTabCollapse = DampedSpring.Split(0.01, 0.02);

    private enum ChipFlowTarget { None, GrowingToChip, LandingOnTab }
    private ChipFlowTarget _followTarget = ChipFlowTarget.None;
    private bool _isChipOut;
    private bool _isChipShown;
    private bool _isTabHeld;
    private bool _isDropActive;
    private bool _initializedWantsChip;
    private int _flowSerial;
    private double _iconAlpha;
    private double _chipContentAlpha;
    private bool _isFadingToChip;
    private double _fadeElapsed;
    private double _stageTabMovedAtMs;
    private double _lastStageTabLeft = double.NaN;

    // Chip controls
    private ChipControlButton? _chipPlayBtn;
    private ChipControlButton? _chipNextBtn;
    private ChipControlButton? _chipStopBtn;

    private TheatreSession? _session;
    private string? _chipTrackId;
    private string? _lastSlideTrackId;
    private bool _lastSlideWantsChip;
    private int _slideReleaseSerial;
    private string? _cachedTitle;
    private string? _cachedArtUrl;
    private bool _cachedPlaying;
    private bool _cachedHasNext;

    public TheatreTopBar()
    {
        InitializeComponent();
        TheatreGlassEffects.AttachFrostedGlass(BackGlassBackdrop, 23, blurSigma: 11f, saturation: 1.52f);
        TheatreGlassEffects.AttachFrostedGlass(PickerGlassBackdrop, 23, blurSigma: 11f, saturation: 1.52f);
        TheatreGlassEffects.AttachFrostedGlass(ChipGlassBackdrop, 23, blurSigma: 11f, saturation: 1.52f);
        TheatreGlassEffects.AttachFrostedGlass(SettingsGlassBackdrop, 23, blurSigma: 11f, saturation: 1.52f);
        TheatreGlassEffects.AttachFrostedGlass(FlowingDropGlassBackdrop, 23, blurSigma: 10f, saturation: 1.50f);

        MergedGlassHost.Children.Add(_mergedBarSurface.Element);
        DropletHost.Children.Add(_dropletSurface.Element);
        DropletHost.Children.Add(_dropletRipple.Element);
        var dropInner = FlowingDropShell.Child;
        FlowingDropShell.Child = null;
        FlowingDropShell.Child = new Grid { Children = { dropInner, _dropFlowRipple.Element } };

        _stageTabCollapse.Snap(1.0);
        _reachPx.Snap(MergeSpacing);
        BuildSectionTabs();
        BuildChipControls();
        _clockTimer.Tick += (_, _) => UpdateClock();

        Loaded += (_, _) =>
        {
            RefreshTabLabelWidths();
            UpdateClock();
            _clockTimer.Start();
            AppServices.Player.PropertyChanged += OnPlayerChanged;
            if (_session is not null)
            {
                _session.Router.Changed += OnStateChanged;
                _session.Focus.Changed += OnStateChanged;
                _session.PressTriggered += OnPressTriggered;
            }
            InitializeChipSnapshot();
            UpdateAll();
        };
        Unloaded += (_, _) =>
        {
            _clockTimer.Stop();
            UnhookFrameLoop();
            AppServices.Player.PropertyChanged -= OnPlayerChanged;
            if (_session is not null)
            {
                _session.Router.Changed -= OnStateChanged;
                _session.Focus.Changed -= OnStateChanged;
                _session.PressTriggered -= OnPressTriggered;
            }
        };
    }

    public UIElement DragElement => DragStrip;

    internal void Bind(TheatreSession session)
    {
        if (_session is not null)
        {
            _session.Router.Changed -= OnStateChanged;
            _session.Focus.Changed -= OnStateChanged;
            _session.PressTriggered -= OnPressTriggered;
        }
        _session = session;
        if (IsLoaded)
        {
            session.Router.Changed += OnStateChanged;
            session.Focus.Changed += OnStateChanged;
            session.PressTriggered += OnPressTriggered;
        }

        var backId = new TheatreFocusId.Back();
        var settingsId = new TheatreFocusId.Settings();
        _pillTargets[backId] = BackButton;
        _pillTargets[settingsId] = SettingsButton;

        WirePill(BackCapsule, backId);
        WirePill(SettingsCapsule, settingsId);
        foreach (var (screen, tab) in _tabs)
        {
            var s = screen;
            var id = new TheatreFocusId.Screen(s);
            _pillTargets[id] = tab.Pill;
            WirePill(tab.OuterSlot, id, () => !(_isTabHeld && s == TheatreScreen.Stage));
        }

        ChipPillTarget.PointerEntered += (_, _) =>
        {
            if (_isChipOut && _isChipShown) session.Focus.PointerEntered(new TheatreFocusId.Screen(TheatreScreen.Stage));
        };
        ChipPillTarget.PointerExited += (_, _) => session.Focus.PointerExited(new TheatreFocusId.Screen(TheatreScreen.Stage));
        ChipPillTarget.Tapped += (_, e) =>
        {
            e.Handled = true;
            if (!_isChipOut || !_isChipShown) return;
            var stageId = new TheatreFocusId.Screen(TheatreScreen.Stage);
            session.Focus.SetFocus(stageId, byKeyboard: false);
            session.Activate(stageId, TheatreActionKind.Primary);
        };

        InitializeChipSnapshot();
        UpdateAll();
    }

    /// <summary>Drops the bar in from above. The whole bar moves, so the selection and focus drops
    /// drawn over it in their own layers stay on their tabs.</summary>
    public void AnimateArrival() =>
        TheatreAnimations.AnimateTrackSlideIn(BarRoot, offsetX: 0f, offsetY: (float)TheatreTokens.TopBarDrop, fromScale: 1.0f);

    private void InitializeChipSnapshot()
    {
        var wantsChip = _session is not null && _session.Router.Screen != TheatreScreen.Stage && AppServices.Player.CurrentTrack is not null;
        _initializedWantsChip = wantsChip;
        _isChipOut = wantsChip;
        _isChipShown = wantsChip;
        _isDropActive = false;
        _isTabHeld = false;
        _stageTabCollapse.Snap(wantsChip ? 0.0 : 1.0);
        _lastSlideWantsChip = wantsChip;
        _lastSlideTrackId = wantsChip ? AppServices.Player.CurrentTrack?.Id : null;
    }

    private void WirePill(FrameworkElement element, TheatreFocusId id, Func<bool>? canActivate = null)
    {
        element.PointerEntered += (_, _) => _session?.Focus.PointerEntered(id);
        element.PointerExited += (_, _) => _session?.Focus.PointerExited(id);
        element.Tapped += (_, e) =>
        {
            e.Handled = true;
            TheatreAnimations.AnimatePressBounce(element);
            _session?.Focus.SetFocus(id, byKeyboard: false);
            if (canActivate?.Invoke() != false)
                _session?.Activate(id, TheatreActionKind.Primary);
        };
    }

    private void BuildSectionTabs()
    {
        foreach (var screen in Enum.GetValues<TheatreScreen>())
        {
            var icon = new FontIcon
            {
                FontSize = 15,
                Glyph = ScreenGlyph(screen),
                Foreground = new SolidColorBrush(Colors.White),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var label = new TextBlock
            {
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Colors.White),
                Text = screen.Title(),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
            };
            label.Measure(new Windows.Foundation.Size(double.PositiveInfinity, 34));
            var labelWidth = label.DesiredSize.Width;

            var labelHost = new Border
            {
                Width = 0,
                Opacity = 0,
                Child = label,
            };
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(15, 0, 15, 0),
                Children = { icon, labelHost },
            };
            var ripple = new CapsuleRippleEffect();
            var pill = new Grid
            {
                Height = TheatreTokens.TopBarPillHeight,
                CornerRadius = new CornerRadius(17),
                Children = { row, ripple.Element },
            };
            var outerSlot = new Border
            {
                Background = new SolidColorBrush(Colors.Transparent),
                Child = pill,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(outerSlot, screen.Title());

            var state = new TabState
            {
                Screen = screen,
                OuterSlot = outerSlot,
                Pill = pill,
                Icon = icon,
                LabelHost = labelHost,
                Label = label,
                Ripple = ripple,
                MeasuredLabelWidth = labelWidth,
            };
            state.LabelFraction.Snap(0.0);
            state.GrowScale.Snap(1.0);
            _tabs[screen] = state;
            SectionPicker.Children.Add(outerSlot);
        }
    }

    private void RefreshTabLabelWidths()
    {
        foreach (var (_, tab) in _tabs)
        {
            tab.Label.Measure(new Windows.Foundation.Size(double.PositiveInfinity, TheatreTokens.TopBarPillHeight));
            tab.MeasuredLabelWidth = tab.Label.DesiredSize.Width;
        }
    }

    private void BuildChipControls()
    {
        _chipPlayBtn = new ChipControlButton("\uE768", "Play or Pause", () => AppServices.Player.TogglePlayPause());
        _chipNextBtn = new ChipControlButton("\uE893", "Next", () => { if (AppServices.Player.HasNext) AppServices.Player.Next(); });
        _chipStopBtn = new ChipControlButton("\uE711", "Stop and Clear", () => AppServices.Player.Stop());
        ChipPlayHost.Children.Add(_chipPlayBtn.Element);
        ChipNextHost.Children.Add(_chipNextBtn.Element);
        ChipStopHost.Children.Add(_chipStopBtn.Element);
    }

    private static string ScreenGlyph(TheatreScreen screen) => screen switch
    {
        TheatreScreen.Home => "\uE80F",
        TheatreScreen.Discover => "\uE909",
        TheatreScreen.Playlists => "\uE90B",
        TheatreScreen.Recents => "\uE81C",
        TheatreScreen.Search => "\uE721",
        _ => "\uE768",
    };

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerController.CurrentTrack)
            or nameof(PlayerController.Status)
            or nameof(PlayerController.HasNext)
            or nameof(PlayerController.Queue))
        {
            DispatcherQueue.TryEnqueue(UpdateAll);
        }
    }

    private void OnPressTriggered(int serial)
    {
        if (_session?.Focus.Focus is { IsInTopBar: true })
        {
            _focusMotion.TriggerPress(serial);
            HookFrameLoop();
        }
    }

    private void OnStateChanged() => UpdateAll();

    private void UpdateClock() => ClockText.Text = DateTime.Now.ToString("HH:mm");

    public void UpdateAll()
    {
        if (_session is null) return;
        var router = _session.Router;
        var focus = _session.Focus;
        var player = AppServices.Player;

        var currentTrack = player.CurrentTrack;
        var wantsChip = router.Screen != TheatreScreen.Stage && currentTrack is not null;
        if (currentTrack is not null)
        {
            _cachedTitle = currentTrack.Title;
            _cachedArtUrl = currentTrack.LargeArtworkUrl ?? currentTrack.ArtworkUrl;
            _cachedPlaying = player.IsActive;
            _cachedHasNext = player.HasNext;
        }

        // Smooth SectionPicker middleX sliding whenever chip presence or chip track changes.
        var chipTrackId = router.Screen != TheatreScreen.Stage ? currentTrack?.Id : null;
        if (wantsChip != _lastSlideWantsChip || (wantsChip && chipTrackId != _lastSlideTrackId))
        {
            _lastSlideWantsChip = wantsChip;
            _lastSlideTrackId = chipTrackId;
            BarLayout.IsSliding = true;
            var serial = ++_slideReleaseSerial;
            _ = ReleaseBarSlideAfterAsync(serial);
        }
        else if (!wantsChip)
        {
            _lastSlideTrackId = null;
        }

        // Dynamic Island chip <-> Stage tab transfer choreography
        if (wantsChip != _initializedWantsChip)
        {
            _initializedWantsChip = wantsChip;
            _ = RunChipFlowAsync(wantsChip);
        }

        // Back / Exit & Settings
        BackGlyph.Glyph = router.IsAtStart ? "\uE711" : "\uE72B";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(BackCapsule, router.IsAtStart ? "Exit Theatre Mode" : "Back");
        TheatreAnimations.AnimateSpringScale(BackCapsule, focus.IsFocused(new TheatreFocusId.Back()) ? 1.12f : 1.0f, 0.5, 0.5, 0.72f, 0.24);

        var settingsSelected = router.IsSettingsShowing;
        SettingsLabel.Visibility = settingsSelected ? Visibility.Visible : Visibility.Collapsed;
        TheatreAnimations.AnimateSpringScale(SettingsCapsule, focus.IsFocused(new TheatreFocusId.Settings()) ? 1.12f : 1.0f, 0.5, 0.5, 0.72f, 0.24);

        // NowPlayingChip visual visibility & content
        var activeTitle = currentTrack?.Title ?? _cachedTitle;
        var activeArt = currentTrack is not null ? (currentTrack.LargeArtworkUrl ?? currentTrack.ArtworkUrl) : _cachedArtUrl;
        var activePlaying = currentTrack is not null ? player.IsActive : _cachedPlaying;
        var activeHasNext = currentTrack is not null ? player.HasNext : _cachedHasNext;

        var showChipSlot = (wantsChip || _isChipOut) && activeTitle is not null;
        ChipBounceWrapper.Visibility = showChipSlot ? Visibility.Visible : Visibility.Collapsed;
        NowPlayingChip.Opacity = _isChipShown ? 1.0 : 0.0;
        NowPlayingChip.IsHitTestVisible = _isChipShown;
        NowPlayingChip.Background = _isDropActive ? new SolidColorBrush(Colors.Transparent) : TheatreTokens.GlassSurfaceBrush(0.14);
        NowPlayingChip.BorderBrush = _isDropActive ? new SolidColorBrush(Colors.Transparent) : new SolidColorBrush(TheatreTokens.White(72));
        SectionPickerBorder.Background = _isDropActive ? new SolidColorBrush(Colors.Transparent) : TheatreTokens.GlassSurfaceBrush(0.14);
        SectionPickerBorder.BorderBrush = _isDropActive ? new SolidColorBrush(Colors.Transparent) : new SolidColorBrush(TheatreTokens.White(72));

        if (showChipSlot && activeTitle is not null)
        {
            ChipTitle.Text = activeTitle;
            DropTitle.Text = activeTitle;
            if (_chipTrackId != (currentTrack?.Id ?? activeTitle))
            {
                _chipTrackId = currentTrack?.Id ?? activeTitle;
                var img = Images.Thumbnail(activeArt);
                ChipArtwork.Source = img;
                DropArtwork.Source = img;
            }
            _chipPlayBtn?.Update("\uE768", "\uE769", activePlaying, enabled: _isChipShown);
            _chipNextBtn?.Update("\uE893", "\uE893", false, enabled: _isChipShown && activeHasNext);
            _chipStopBtn?.Update("\uE711", "\uE711", false, enabled: _isChipShown);
        }

        // Section Tabs (collapsible labels + 150ms hover dwell growth)
        foreach (var (screen, tab) in _tabs)
        {
            var isStage = screen == TheatreScreen.Stage;
            var isSelected = !settingsSelected && router.Screen == screen;
            var isFocused = focus.IsFocused(new TheatreFocusId.Screen(screen)) && !(isStage && _isTabHeld);

            tab.IsSelected = isSelected;
            tab.LabelFraction.Target = isSelected ? 1.0 : 0.0;
            if (isStage)
            {
                tab.OuterSlot.Opacity = _isTabHeld ? 0.0 : 1.0;
                _stageTabCollapse.Target = _isChipOut ? 0.0 : 1.0;
            }

            if (!isFocused)
            {
                tab.HoverSerial++;
                tab.IsGrown = false;
                tab.GrowScale.Target = 1.0;
            }
            else if (focus.FocusMovedByKeyboard)
            {
                tab.HoverSerial++;
                tab.IsGrown = true;
                tab.GrowScale.Target = 1.12;
            }
            else if (!tab.IsGrown)
            {
                var serial = ++tab.HoverSerial;
                _ = DwellGrowTabAsync(tab, serial);
            }
        }

        SyncDropletTargets();
        HookFrameLoop();
    }

    private async Task ReleaseBarSlideAfterAsync(int serial)
    {
        await Task.Delay(950);
        if (_slideReleaseSerial == serial) BarLayout.IsSliding = false;
    }

    private async Task DwellGrowTabAsync(TabState tab, int serial)
    {
        await Task.Delay(150);
        if (tab.HoverSerial == serial)
        {
            tab.IsGrown = true;
            tab.GrowScale.Target = 1.12;
            HookFrameLoop();
        }
    }

    private async Task RunChipFlowAsync(bool wantsChip)
    {
        var serial = ++_flowSerial;
        _followTarget = ChipFlowTarget.None;
        _bouncePx.Snap(0);

        if (wantsChip)
        {
            var resuming = _isDropActive && _dropWidth.Value > 0 && _dropHeight.Value > 0;
            _isTabHeld = false;
            if (_isChipOut && !resuming)
            {
                _reachPx.Snap(MergeSpacing);
                _isChipShown = true;
                _isDropActive = false;
                UpdateAll();
                return;
            }
            _isChipShown = false;

            if (!resuming)
            {
                _reachPx.Snap(MergeSpacing);
                await Task.Delay(80);
                if (_flowSerial != serial) return;

                var sinceMoved = _frameClock.Elapsed.TotalMilliseconds - _stageTabMovedAtMs;
                if (sinceMoved < 300)
                {
                    await Task.Delay((int)(300 - sinceMoved));
                    if (_flowSerial != serial) return;
                }

                var startTab = MeasureInBar(_tabs[TheatreScreen.Stage].Pill);
                if (startTab.IsEmpty)
                {
                    _isChipOut = true;
                    _isChipShown = true;
                    _isDropActive = false;
                    UpdateAll();
                    return;
                }

                var symbolEnd = new TheatreRect(startTab.Left - 6, startTab.Top - 6, 46, startTab.Height + 12);
                ConfigureDropSprings(useSlide: false);
                _dropLeft.Snap(symbolEnd.Left);
                _dropTop.Snap(symbolEnd.Top);
                _dropWidth.Snap(symbolEnd.Width);
                _dropHeight.Snap(symbolEnd.Height);
                _iconAlpha = 1.0;
                _chipContentAlpha = 0.0;
                _reachPx.Snap(TearSpacing);
            }

            _isDropActive = true;
            _isChipOut = true;
            UpdateAll();

            // Wait briefly for NowPlayingChip to measure in its slot
            var deadline = _frameClock.Elapsed.TotalMilliseconds + 280;
            while (MeasureInBar(NowPlayingChip).IsEmpty && _frameClock.Elapsed.TotalMilliseconds < deadline)
            {
                await Task.Delay(24);
                if (_flowSerial != serial) return;
            }
            if (MeasureInBar(NowPlayingChip).IsEmpty)
            {
                _isChipShown = true;
                _isDropActive = false;
                UpdateAll();
                return;
            }

            _followTarget = ChipFlowTarget.GrowingToChip;
            _reachPx.Target = MergeSpacing;
            _isFadingToChip = true;
            _fadeElapsed = 0.0;
            _dropFlowRipple.Trigger(_dropWidth.Value, _dropHeight.Value);
            HookFrameLoop();

            await Task.Delay(180);
            if (_flowSerial != serial) return;
            _bouncePx.Response = 0.40;
            _bouncePx.DampingRatio = 1.0;
            _bouncePx.Target = 10.0;
            HookFrameLoop();

            await Task.Delay(140);
            if (_flowSerial != serial) return;
            _bouncePx.Response = 0.50;
            _bouncePx.DampingRatio = 0.55;
            _bouncePx.Target = 0.0;

            await Task.Delay(680);
            if (_flowSerial == serial)
            {
                _followTarget = ChipFlowTarget.None;
                _isChipShown = true;
                _isDropActive = false;
                _chipContentAlpha = 0;
                _iconAlpha = 0;
                UpdateAll();
            }
        }
        else
        {
            var resuming = _isDropActive && _dropWidth.Value > 0 && _dropHeight.Value > 0;
            if (!resuming)
            {
                _reachPx.Snap(MergeSpacing);
                var startChip = MeasureInBar(NowPlayingChip);
                if (!_isChipOut || startChip.IsEmpty)
                {
                    _isChipOut = false;
                    _isChipShown = false;
                    _isTabHeld = false;
                    _isDropActive = false;
                    UpdateAll();
                    return;
                }
                ConfigureDropSprings(useSlide: false);
                _dropLeft.Snap(startChip.Left);
                _dropTop.Snap(startChip.Top);
                _dropWidth.Snap(startChip.Width);
                _dropHeight.Snap(startChip.Height);
                _iconAlpha = 0.0;
                _chipContentAlpha = 1.0;
            }

            _isChipShown = false;
            _isDropActive = true;
            _isTabHeld = true;
            _isChipOut = false;
            UpdateAll();

            await Task.Delay(36);
            if (_flowSerial != serial) return;

            var deadline = _frameClock.Elapsed.TotalMilliseconds + 280;
            while (MeasureInBar(_tabs[TheatreScreen.Stage].Pill).IsEmpty && _frameClock.Elapsed.TotalMilliseconds < deadline)
            {
                await Task.Delay(24);
                if (_flowSerial != serial) return;
            }
            if (MeasureInBar(_tabs[TheatreScreen.Stage].Pill).IsEmpty)
            {
                _isTabHeld = false;
                _isDropActive = false;
                UpdateAll();
                return;
            }

            _followTarget = ChipFlowTarget.LandingOnTab;
            _reachPx.Target = TearSpacing;
            _isFadingToChip = false;
            _fadeElapsed = 0.0;
            HookFrameLoop();

            await Task.Delay(120);
            if (_flowSerial != serial) return;
            ConfigureDropSprings(useSlide: true);

            await Task.Delay(200);
            if (_flowSerial != serial) return;
            var sinceMoved = _frameClock.Elapsed.TotalMilliseconds - _stageTabMovedAtMs;
            if (sinceMoved < 300)
            {
                await Task.Delay((int)(300 - sinceMoved));
                if (_flowSerial != serial) return;
            }
            var tabRect = MeasureInBar(_tabs[TheatreScreen.Stage].Pill);
            _tabs[TheatreScreen.Stage].Ripple.Trigger(tabRect.Width, tabRect.Height);

            await Task.Delay(450);
            if (_flowSerial == serial)
            {
                _followTarget = ChipFlowTarget.None;
                _isTabHeld = false;
                _isDropActive = false;
                _iconAlpha = 0;
                _chipContentAlpha = 0;
                _reachPx.Snap(MergeSpacing);
                UpdateAll();
            }
        }
    }

    private void ConfigureDropSprings(bool useSlide)
    {
        var resp = useSlide ? 0.35 : 0.50;
        var damp = useSlide ? 0.80 : 0.92;
        foreach (var s in new[] { _dropLeft, _dropTop, _dropWidth, _dropHeight })
        {
            s.Response = resp;
            s.DampingRatio = damp;
        }
    }

    private void SyncDropletTargets()
    {
        if (_session is null || BarRoot.XamlRoot is null) return;
        var router = _session.Router;
        var focus = _session.Focus;

        TheatreFocusId selectionId = router.IsSettingsShowing
            ? new TheatreFocusId.Settings()
            : new TheatreFocusId.Screen(router.Screen);

        var selRect = ResolvePillRect(selectionId, useDropIfStageHeld: true);
        var focId = !focus.IsFocusHidden && focus.Focus is { IsInTopBar: true } f ? f : null;
        var focRect = focId is not null ? ResolvePillRect(focId, useDropIfStageHeld: false) : null;

        var effectiveFocus = focRect ?? selRect;
        var effectiveFocusId = focRect is not null && focId is not null ? focId : selectionId;

        _selectionMotion.SetTarget(selRect is { IsEmpty: false } sr ? new TheatreLensTarget(selectionId, sr, sr.Height * 0.5) : null, condenses: false);
        _focusMotion.SetTarget(effectiveFocus is { IsEmpty: false } fr ? new TheatreLensTarget(effectiveFocusId, fr, fr.Height * 0.5) : null, condenses: false);
    }

    private TheatreRect? ResolvePillRect(TheatreFocusId id, bool useDropIfStageHeld)
    {
        if (_session is null) return null;
        if (id is TheatreFocusId.Screen { Value: TheatreScreen.Stage })
        {
            if (useDropIfStageHeld && _isTabHeld && _session.Router.Screen == TheatreScreen.Stage && _isDropActive)
            {
                return new TheatreRect(_dropLeft.Value + _bouncePx.Value, _dropTop.Value, _dropWidth.Value, _dropHeight.Value).Inflate(-6);
            }
            if (_isChipOut && _isChipShown)
            {
                return MeasureInBar(ChipPillTarget);
            }
        }
        return _pillTargets.TryGetValue(id, out var el) ? MeasureInBar(el) : null;
    }

    private TheatreRect MeasureInBar(FrameworkElement el)
    {
        if (el.ActualWidth <= 0 || el.ActualHeight <= 0 || el.XamlRoot is null || BarRoot.XamlRoot is null) return TheatreRect.Empty;
        try
        {
            var b = el.TransformToVisual(BarRoot).TransformBounds(new Windows.Foundation.Rect(0, 0, el.ActualWidth, el.ActualHeight));
            return new TheatreRect(b.X, b.Y, b.Width, b.Height);
        }
        catch
        {
            return TheatreRect.Empty;
        }
    }

    private void HookFrameLoop()
    {
        if (_isFrameLoopHooked) return;
        _isFrameLoopHooked = true;
        _lastFrameSeconds = _frameClock.Elapsed.TotalSeconds;
        CompositionTarget.Rendering += OnFrame;
    }

    private void UnhookFrameLoop()
    {
        if (!_isFrameLoopHooked) return;
        _isFrameLoopHooked = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, object e)
    {
        var now = _frameClock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _lastFrameSeconds, 0.0, 0.033);
        _lastFrameSeconds = now;
        var density = XamlRoot?.RasterizationScale ?? 1.0;

        var keepAlive = false;

        // 1. Step 3-slot middleX spring
        if (BarLayout.StepSpring(dt)) keepAlive = true;

        // 2. Step collapsible tab labels & hover dwell scale
        foreach (var (screen, tab) in _tabs)
        {
            tab.LabelFraction.Step(dt);
            tab.GrowScale.Step(dt);
            if (!tab.LabelFraction.IsSettled || !tab.GrowScale.IsSettled) keepAlive = true;

            var frac = Math.Clamp(tab.LabelFraction.Value, 0.0, 1.0);
            var stageFactor = screen == TheatreScreen.Stage ? Math.Clamp(_stageTabCollapse.Value, 0.0, 1.0) : 1.0;
            if (screen == TheatreScreen.Stage)
            {
                _stageTabCollapse.Step(dt);
                if (!_stageTabCollapse.IsSettled) keepAlive = true;
                tab.OuterSlot.Visibility = stageFactor > 0.02 ? Visibility.Visible : Visibility.Collapsed;
                tab.OuterSlot.Opacity = stageFactor;
            }

            tab.LabelHost.Width = tab.MeasuredLabelWidth * frac;
            tab.LabelHost.Opacity = frac;

            var scale = tab.GrowScale.Value;
            var extraPad = Math.Max(0, (tab.Pill.ActualWidth * (scale - 1.0)) * 0.5);
            tab.OuterSlot.Margin = new Thickness(extraPad, 0, extraPad, 0);
            var pillVisual = ElementCompositionPreview.GetElementVisual(tab.Pill);
            pillVisual.CenterPoint = new System.Numerics.Vector3(
                (float)(tab.Pill.ActualWidth * 0.5),
                (float)(tab.Pill.ActualHeight * 0.5),
                0f);
            pillVisual.Scale = new System.Numerics.Vector3((float)scale, (float)scale, 1f);

            if (screen == TheatreScreen.Stage)
            {
                var tabBounds = MeasureInBar(tab.Pill);
                if (!tabBounds.IsEmpty && (double.IsNaN(_lastStageTabLeft) || Math.Abs(_lastStageTabLeft - tabBounds.Left) > 0.5))
                {
                    _lastStageTabLeft = tabBounds.Left;
                    _stageTabMovedAtMs = _frameClock.Elapsed.TotalMilliseconds;
                }
            }
        }

        // 3. Step Dynamic Island flowing drop & merged liquid glass bar
        if (_isDropActive)
        {
            keepAlive = true;
            if (_followTarget == ChipFlowTarget.GrowingToChip)
            {
                var target = MeasureInBar(NowPlayingChip);
                if (!target.IsEmpty)
                {
                    _dropLeft.Target = target.Left;
                    _dropTop.Target = target.Top;
                    _dropWidth.Target = target.Width;
                    _dropHeight.Target = target.Height;
                }
            }
            else if (_followTarget == ChipFlowTarget.LandingOnTab)
            {
                var target = MeasureInBar(_tabs[TheatreScreen.Stage].Pill);
                if (!target.IsEmpty)
                {
                    var inflated = target.Inflate(6);
                    _dropLeft.Target = inflated.Left;
                    _dropTop.Target = inflated.Top;
                    _dropWidth.Target = inflated.Width;
                    _dropHeight.Target = inflated.Height;
                }
            }

            _dropLeft.Step(dt);
            _dropTop.Step(dt);
            _dropWidth.Step(dt);
            _dropHeight.Step(dt);
            _bouncePx.Step(dt);
            _reachPx.Step(dt);

            _fadeElapsed += dt;
            var swapT = Math.Clamp((_fadeElapsed - 0.05) / 0.22, 0.0, 1.0);
            var smooth = swapT * swapT * (3.0 - 2.0 * swapT);
            if (_isFadingToChip)
            {
                _chipContentAlpha = smooth;
                _iconAlpha = 1.0 - smooth;
            }
            else
            {
                _chipContentAlpha = 1.0 - smooth;
                _iconAlpha = smooth;
            }

            var dropX = _dropLeft.Value + _bouncePx.Value;
            var dropY = _dropTop.Value;
            var dropW = Math.Max(0, _dropWidth.Value);
            var dropH = Math.Max(0, _dropHeight.Value);

            FlowingDropCanvas.Visibility = Visibility.Visible;
            Canvas.SetLeft(FlowingDropShell, dropX);
            Canvas.SetTop(FlowingDropShell, dropY);
            FlowingDropShell.Width = dropW;
            FlowingDropShell.Height = dropH;
            FlowingDropShell.CornerRadius = new CornerRadius(Math.Min(dropW, dropH) * 0.5);
            FlowingChipContent.Opacity = _chipContentAlpha;
            FlowingStageLabel.Opacity = _iconAlpha;
            FlowingStageText.Visibility = _session?.Router.Screen == TheatreScreen.Stage ? Visibility.Visible : Visibility.Collapsed;

            var spRect = MeasureInBar(SectionPickerBorder);
            var dropRect = new TheatreRect(dropX, dropY, dropW, dropH);
            if (!spRect.IsEmpty && !dropRect.IsEmpty && BarRoot.ActualWidth > 0 && BarRoot.ActualHeight > 0)
            {
                _mergedBarSurface.RenderLiquidGlassBar(
                    (int)Math.Ceiling(BarRoot.ActualWidth),
                    (int)Math.Ceiling(BarRoot.ActualHeight),
                    spRect,
                    dropRect,
                    Math.Max(0, _reachPx.Value));
            }
        }
        else
        {
            FlowingDropCanvas.Visibility = Visibility.Collapsed;
            _mergedBarSurface.Clear();
        }

        // Apply chip bounce translation
        ChipBounceWrapper.Margin = new Thickness(_isChipShown ? _bouncePx.Value : 0, 0, _isChipShown ? -_bouncePx.Value : 0, 0);

        // 4. Step dual-capsule SDF droplet lens
        SyncDropletTargets();
        _selectionMotion.Advance(dt, density);
        _focusMotion.Advance(dt, density);
        if (_selectionMotion.IsActive || _focusMotion.IsActive) keepAlive = true;

        if (BarRoot.ActualWidth > 0 && BarRoot.ActualHeight > 0)
        {
            var dropA = _selectionMotion.HasTarget ? StretchedDrop(_selectionMotion) : null;
            var dropB = _focusMotion.HasTarget ? StretchedDrop(_focusMotion) : null;
            var speed = Math.Max(_selectionMotion.Speed, _focusMotion.Speed);
            var smoothK = RestDropletK + (MaxDropletK - RestDropletK) * Math.Clamp(speed / DropletSpeedThreshold, 0.0, 1.0);
            _dropletSurface.RenderDroplets(
                (int)Math.Ceiling(BarRoot.ActualWidth),
                (int)Math.Ceiling(BarRoot.ActualHeight),
                dropA,
                dropB,
                smoothK,
                DropletAlphaOut);

            if (dropB is { IsEmpty: false } b && _focusMotion.RippleProgress < 1.0)
            {
                var rp = _focusMotion.RippleProgress;
                var scale = 1.0 + 0.12 * rp;
                var rw = b.Width * scale;
                var rh = b.Height * scale;
                _dropletRipple.Element.Width = rw;
                _dropletRipple.Element.Height = rh;
                _dropletRipple.Element.CornerRadius = new CornerRadius(Math.Min(rw, rh) * 0.5);
                _dropletRipple.Element.Opacity = 0.30 * (1.0 - rp);
                _dropletRipple.Element.HorizontalAlignment = HorizontalAlignment.Left;
                _dropletRipple.Element.VerticalAlignment = VerticalAlignment.Top;
                _dropletRipple.Element.Margin = new Thickness(b.CenterX - rw * 0.5, b.CenterY - rh * 0.5, 0, 0);
            }
            else
            {
                _dropletRipple.Element.Opacity = 0;
            }
        }

        if (!keepAlive) UnhookFrameLoop();
    }

    private static TheatreRect? StretchedDrop(TheatreLensMotion motion)
    {
        var r = motion.CurrentRect;
        if (r.IsEmpty) return null;
        var sw = r.Width * motion.StretchX;
        var sh = r.Height * motion.StretchY;
        return new TheatreRect(r.CenterX - sw * 0.5, r.CenterY - sh * 0.5, sw, sh);
    }

    private void ChipPlay_Click(object sender, RoutedEventArgs e) => AppServices.Player.TogglePlayPause();

    private void ChipNext_Click(object sender, RoutedEventArgs e)
    {
        if (AppServices.Player.HasNext) AppServices.Player.Next();
    }

    private void ChipStop_Click(object sender, RoutedEventArgs e) => AppServices.Player.Stop();

    /// <summary>Matches <c>ChipControlButton</c> in Kotlin: transparent at rest, 0.22 white sheen on hover, 0.94 press dip + ripple.</summary>
    private sealed class ChipControlButton
    {
        private readonly FontIcon _icon;
        private readonly Border _sheen;
        private readonly CapsuleRippleEffect _ripple = new();
        private bool _enabled = true;

        public Grid Element { get; }

        public ChipControlButton(string glyph, string name, Action onClick)
        {
            _sheen = new Border
            {
                CornerRadius = new CornerRadius(17),
                Background = new SolidColorBrush(Colors.White),
                Opacity = 0,
            };
            _icon = new FontIcon
            {
                FontSize = 14,
                Glyph = glyph,
                Foreground = new SolidColorBrush(Colors.White),
            };
            Element = new Grid
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(17),
                Children = { _sheen, _ripple.Element, _icon },
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Element, name);

            Element.PointerEntered += (_, _) =>
            {
                if (_enabled) TheatreAnimations.AnimateOpacity(_sheen, 0.22f, 180);
            };
            Element.PointerExited += (_, _) => TheatreAnimations.AnimateOpacity(_sheen, 0.0f, 180);
            Element.Tapped += (_, e) =>
            {
                e.Handled = true;
                if (!_enabled) return;
                TheatreAnimations.AnimatePressBounce(Element);
                _ripple.Trigger(34, 34);
                onClick();
            };
        }

        public void Update(string offGlyph, string onGlyph, bool isOn, bool enabled)
        {
            _enabled = enabled;
            _icon.Glyph = isOn ? onGlyph : offGlyph;
            Element.Opacity = enabled ? 1.0 : 0.32;
            Element.IsHitTestVisible = enabled;
        }
    }
}
