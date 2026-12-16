using System.Diagnostics;
using Cadence.Core.Theatre;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Cadence.Theatre;

/// <summary>WinUI dispatcher implementation of <see cref="ITheatreClock"/>.</summary>
internal sealed class TheatreDispatcherClock(DispatcherQueue dispatcher) : ITheatreClock
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public long NowMilliseconds => _clock.ElapsedMilliseconds;

    public IDisposable Schedule(TimeSpan delay, Action action)
    {
        var timer = dispatcher.CreateTimer();
        timer.Interval = delay;
        timer.IsRepeating = false;
        var cancelled = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!cancelled) action();
        };
        timer.Start();
        return new Handle(timer, () => cancelled = true);
    }

    private sealed class Handle(DispatcherQueueTimer timer, Action cancel) : IDisposable
    {
        public void Dispose()
        {
            cancel();
            timer.Stop();
        }
    }
}

/// <summary>Design tokens and shared brushes for Theatre Mode, matching <c>TheatreTokens.kt</c>.</summary>
internal static class TheatreTokens
{
    public const double EdgeMargin = 64;
    public const double TopBarHeight = 96;
    public const double TopBlurFullDepth = 16;
    public const double TopBarInset = 20;
    public const double TopBarEdgeMargin = 24;
    public const double TopBarItemSpacing = 6;
    public const double TopBarPillHeight = 34;
    public const double HeroFadeDistanceFraction = 0.50;
    public const double HeroScrollDrift = 0.40;
    public const int HeroFadeSteps = 20;
    public const double ShelfFocusRoom = 24;
    public const double RowFocusRoom = 24;
    public const double EdgeFadeLength = 48;
    public const double MenuScrollEdgeReach = 28;
    public const double MenuScrollClearInset = 12;

    public const double TileHeightFraction = 0.22;
    public const double TileMinSide = 140;
    public const double TileMaxSide = 260;
    public const double TileSpacing = 28;
    public const double TileCornerRadius = 18;
    public const int ShelfLimit = 20;

    public const double ListHeaderWidthFraction = 0.30;
    public const double ListHeaderMinWidth = 280;
    public const double ListHeaderMaxWidth = 420;
    public const double ListColumnSpacing = 56;
    public const double RowCornerRadius = 14;

    public const double StageTopClearance = 104;
    public const double StageColumnSpacing = 56;
    public const double StageCornerRadius = 24;
    public const double StageMaxInfoWidth = 560;
    public const double StageMinimumVideoHeight = 200;
    public const double StageVideoWidthFraction = 0.50;
    public const double StageArtworkWidthFraction = 0.42;
    public const double StageArtworkPanelHeightFraction = 0.62;
    public const double PausedArtworkScale = 0.85;
    public const double DockMaxWidth = 1120;
    public const double DockCornerRadius = 34;
    public const double DockBottomMargin = 32;
    public const double SeekStepSeconds = 10.0;
    public const int VolumeStep = 10;

    public const double FocusedScale = 1.07;
    public const double FocusedControlScale = 1.12;
    public const double UnfocusedOpacity = 0.78;
    public const double SecondaryOpacity = 0.85;

    // Transitions & turnstile choreography (TheatreTokens.kt)
    public const double ArriveScale = 1.06;
    public const double RecedeScale = 0.94;
    public const double TrackChangeScale = 0.90;
    public const double TrackChangeOffset = 120.0;
    public const double TopBarDrop = -24.0;
    public const int CascadeStepMs = 60;
    /// <summary>How long a page's arrival cascade or turn takes to settle.</summary>
    public const int ArrivalSettleMs = 900;
    /// <summary>How long the stage waits for the page to start feathering out before it comes in.</summary>
    public const int StageArrivalDelayMs = 110;
    public const double CascadeOffset = 36.0;
    public const double BudMinScale = 0.12;

    public const int FeatherOutTotalMs = 280;
    public const int FeatherOutDurationMs = 150;
    public const int FeatherFadeOutDelayMs = 168;
    public const int FeatherFadeOutDurationMs = 112;
    public const int FeatherOutStepMs = 15;
    public const int FeatherOutMaxSteps = 8;
    public const int FeatherInDurationMs = 250;
    public const int FeatherSettleDurationMs = 900;
    public const int FeatherFadeInDurationMs = 100;
    public const int FeatherInStepMs = 35;
    public const int FeatherInMaxSteps = 12;
    public const float FeatherSlideDistance = 70f;
    public const int FeatherLiveAfterMs = 120;
    public const int FeatherLensHoldMs = 150;
    public const double FeatherRowTolerance = 12.0;

    public static Color White(byte alpha) => Color.FromArgb(alpha, 255, 255, 255);
    public static Color Black(byte alpha) => Color.FromArgb(alpha, 0, 0, 0);

    public static Brush GlassSurfaceBrush(double opacity = 0.14) =>
        new SolidColorBrush(Color.FromArgb((byte)(opacity * 255), 255, 255, 255));

    public static Brush GlassRimBrush(double topAlpha = 0.42, double bottomAlpha = 0.16) =>
        new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(0, 1),
            GradientStops =
            {
                new GradientStop { Color = Color.FromArgb((byte)(topAlpha * 255), 255, 255, 255), Offset = 0 },
                new GradientStop { Color = Color.FromArgb((byte)(bottomAlpha * 255), 255, 255, 255), Offset = 1 },
            },
        };

    public static Brush AcrylicOrGlassBrush(Color tintColor, double tintOpacity = 0.28) =>
        new AcrylicBrush
        {
            TintColor = tintColor,
            TintOpacity = tintOpacity,
            FallbackColor = Color.FromArgb(210, 22, 22, 26),
        };

    public static Brush FocusRingBrush { get; } = new SolidColorBrush(Colors.White);
    public static Brush SecondaryTextBrush { get; } = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255));
    public static Brush MutedTextBrush { get; } = new SolidColorBrush(Color.FromArgb(145, 255, 255, 255));
    public static Brush TileFillBrush { get; } = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
    public static Brush FocusedRowFillBrush { get; } = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255));
    public static Brush SubtleRowFillBrush { get; } = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
    public static Brush ProminentFillBrush { get; } = new SolidColorBrush(Colors.White);
    public static Brush ProminentForegroundBrush { get; } = new SolidColorBrush(Colors.Black);
}
