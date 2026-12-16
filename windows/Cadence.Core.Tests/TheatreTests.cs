using Cadence.Core.Theatre;
using Xunit;

namespace Cadence.Core.Tests;

public class TheatreTests
{
    /// <summary>A clock the test moves by hand.</summary>
    private sealed class ManualClock : ITheatreClock
    {
        private readonly List<(long At, Action Action, Cancel Handle)> _scheduled = [];

        public long NowMilliseconds { get; private set; } = 100_000;

        public IDisposable Schedule(TimeSpan delay, Action action)
        {
            var handle = new Cancel();
            _scheduled.Add((NowMilliseconds + (long)delay.TotalMilliseconds, action, handle));
            return handle;
        }

        public void Advance(TimeSpan by)
        {
            NowMilliseconds += (long)by.TotalMilliseconds;
            foreach (var due in _scheduled.Where(entry => entry.At <= NowMilliseconds).ToList())
            {
                _scheduled.Remove(due);
                if (!due.Handle.IsCancelled) due.Action();
            }
        }

        public sealed class Cancel : IDisposable
        {
            public bool IsCancelled { get; private set; }
            public void Dispose() => IsCancelled = true;
        }
    }

    [Fact]
    public void RouterReturnsFromTheStageAndBacksOutStepByStep()
    {
        var router = new TheatreRouter();
        Assert.False(router.IsActive);

        router.Enter(TheatreScreen.Discover);
        Assert.True(router.IsActive);
        Assert.Equal(TheatreScreen.Discover, router.Screen);

        router.Show(new TheatrePage.TrendingChart());
        Assert.Single(router.Path);

        router.Screen = TheatreScreen.Stage;
        Assert.Equal(TheatreScreen.Discover, router.StageReturn);
        Assert.Single(router.Path);
        Assert.Equal(new TheatrePageKey.Section(TheatreScreen.Stage), router.ActiveKey);

        // Leaving the stage returns to Discover with its page kept.
        router.GoBack();
        Assert.Equal(TheatreScreen.Discover, router.Screen);
        Assert.Equal(new TheatrePageKey.Page(new TheatrePage.TrendingChart()), router.ActiveKey);

        router.GoBack();
        Assert.Empty(router.Path);
        router.GoBack();
        Assert.Equal(TheatreScreen.Home, router.Screen);
        Assert.True(router.IsAtStart);
        router.GoBack();
        Assert.False(router.IsActive);
    }

    [Fact]
    public void ChangingSectionDropsItsPagesButSettingsComeBackFromTheStage()
    {
        var router = new TheatreRouter();
        router.Enter(TheatreScreen.Home);
        router.Show(new TheatrePage.Downloads());
        router.Screen = TheatreScreen.Search;
        Assert.Empty(router.Path);

        router.Screen = TheatreScreen.Stage;
        router.ShowSettings();
        Assert.Equal(TheatreScreen.Search, router.Screen);
        Assert.True(router.IsSettingsShowing);
        router.ShowSettings();
        Assert.Single(router.Path);

        // Picking the section on screen goes back to its start.
        router.Select(TheatreScreen.Search);
        Assert.Empty(router.Path);
    }

    [Fact]
    public void PagesTurnForwardInSectionOrderAndDeeper()
    {
        var home = new TheatrePageKey.Section(TheatreScreen.Home);
        var discover = new TheatrePageKey.Section(TheatreScreen.Discover);
        var search = new TheatrePageKey.Section(TheatreScreen.Search);
        var chart = new TheatrePageKey.Page(new TheatrePage.TrendingChart());

        Assert.True(TheatreRouter.IsForward(home, discover, 0, 0));
        Assert.True(TheatreRouter.IsForward(discover, search, 0, 0));
        Assert.False(TheatreRouter.IsForward(search, discover, 0, 0));
        Assert.True(TheatreRouter.IsForward(discover, chart, 0, 1));
        Assert.False(TheatreRouter.IsForward(chart, discover, 1, 0));
    }

    [Fact]
    public void FocusMovesAcrossRowsSlidersAndIntoTheTopBar()
    {
        var model = new TheatreFocusModel(new ManualClock());
        model.SetPageRows(new TheatrePageKey.Section(TheatreScreen.Home),
        [
            new TheatreFocusRow("hero", [new TheatreFocusId.Action("play"), new TheatreFocusId.Action("shuffle")]),
            new TheatreFocusRow("shelf", [new TheatreFocusId.Item("s", 0), new TheatreFocusId.Item("s", 1)]),
            new TheatreFocusRow("slider", [new TheatreFocusId.Progress()], Adjusts: true),
        ]);
        Assert.Equal(new TheatreFocusId.Action("play"), model.Focus);

        Assert.Null(model.Move(TheatreMove.Right, TheatreScreen.Home));
        Assert.Equal(new TheatreFocusId.Action("shuffle"), model.Focus);
        model.Move(TheatreMove.Down, TheatreScreen.Home);
        Assert.Equal(new TheatreFocusId.Item("s", 1), model.Focus);

        model.Move(TheatreMove.Down, TheatreScreen.Home);
        Assert.Equal(new TheatreFocusId.Progress(), model.Focus);
        Assert.Equal(TheatreAdjustment.ProgressBackward, model.Move(TheatreMove.Left, TheatreScreen.Home));
        Assert.Equal(TheatreAdjustment.ProgressForward, model.Move(TheatreMove.Right, TheatreScreen.Home));

        model.Move(TheatreMove.Up, TheatreScreen.Home);
        model.Move(TheatreMove.Up, TheatreScreen.Home);
        model.Move(TheatreMove.Up, TheatreScreen.Home);
        Assert.Equal(new TheatreFocusId.Screen(TheatreScreen.Home), model.Focus);

        // Down from the top bar returns to where focus last was on the page: up from the
        // one-item slider row went to the first tile, then to Play.
        model.Move(TheatreMove.Down, TheatreScreen.Home);
        Assert.Equal(new TheatreFocusId.Action("play"), model.Focus);
    }

    [Fact]
    public void TopBarOrderIncludesTheStageAndHoverTakesFocus()
    {
        var clock = new ManualClock();
        var model = new TheatreFocusModel(clock);
        model.SetFocus(new TheatreFocusId.Screen(TheatreScreen.Search), byKeyboard: true);
        model.Move(TheatreMove.Right, TheatreScreen.Home);
        Assert.Equal(new TheatreFocusId.Screen(TheatreScreen.Stage), model.Focus);
        model.Move(TheatreMove.Right, TheatreScreen.Home);
        Assert.Equal(new TheatreFocusId.Settings(), model.Focus);

        // Hovering takes focus once the pointer moves.
        model.PointerEntered(new TheatreFocusId.Screen(TheatreScreen.Discover));
        Assert.Equal(new TheatreFocusId.Settings(), model.Focus);
        model.PointerMoved(200, 40);
        Assert.Equal(new TheatreFocusId.Screen(TheatreScreen.Discover), model.Focus);
        Assert.False(model.IsFocusHidden);

        // Pointing at nothing hides the focus a moment later; a key brings it back.
        model.PointerExited(new TheatreFocusId.Screen(TheatreScreen.Discover));
        model.PointerMoved(300, 400);
        clock.Advance(TheatreFocusModel.FocusHideDelay);
        Assert.True(model.IsFocusHidden);
        model.KeyPressed();
        Assert.False(model.IsFocusHidden);
    }

    [Fact]
    public void FocusComesBackToEachPageAndGoesIdle()
    {
        var clock = new ManualClock();
        var model = new TheatreFocusModel(clock);
        var home = new TheatrePageKey.Section(TheatreScreen.Home);
        var discover = new TheatrePageKey.Section(TheatreScreen.Discover);
        IReadOnlyList<TheatreFocusRow> rows = [new TheatreFocusRow("shelf", [new TheatreFocusId.Item("s", 0), new TheatreFocusId.Item("s", 1)])];

        model.SetPageRows(home, rows);
        model.SetFocus(new TheatreFocusId.Item("s", 1), byKeyboard: true);
        model.SetPageRows(discover, [new TheatreFocusRow("genres", [new TheatreFocusId.Item("g", 0)])]);
        Assert.Equal(new TheatreFocusId.Item("g", 0), model.Focus);
        model.SetPageRows(home, rows);
        Assert.Equal(new TheatreFocusId.Item("s", 1), model.Focus);

        // A page with nothing to focus yet parks focus in the top bar, then lets go once it loads.
        var search = new TheatrePageKey.Section(TheatreScreen.Search);
        model.SetPageRows(search, []);
        Assert.Equal(new TheatreFocusId.Screen(TheatreScreen.Search), model.Focus);
        model.SetPageRows(search, [new TheatreFocusRow("results", [new TheatreFocusId.Item("r", 0)])]);
        Assert.Equal(new TheatreFocusId.Item("r", 0), model.Focus);

        model.BumpActivity();
        clock.Advance(TheatreFocusModel.IdleDelay);
        Assert.True(model.IsIdle);
        model.KeyPressed();
        Assert.False(model.IsIdle);
    }

    [Fact]
    public void TheBackdropFollowsTheFocusedArtworkAfterAPause()
    {
        var clock = new ManualClock();
        var model = new TheatreFocusModel(clock);
        var first = new TheatreFocusId.Item("s", 0);
        var second = new TheatreFocusId.Item("s", 1);
        model.RegisterArtwork(first, "https://example.com/a.jpg");
        model.RegisterArtwork(second, "https://example.com/b.jpg");
        model.SetPageRows(new TheatrePageKey.Section(TheatreScreen.Home), [new TheatreFocusRow("s", [first, second])], "https://example.com/page.jpg");
        Assert.Equal("https://example.com/a.jpg", model.AmbientUrl);

        model.SetFocus(second, byKeyboard: true);
        Assert.Equal("https://example.com/a.jpg", model.AmbientUrl);
        clock.Advance(TheatreFocusModel.BackdropFocusDelay);
        Assert.Equal("https://example.com/b.jpg", model.AmbientUrl);
    }

    [Fact]
    public void LensMotionMovesBetweenTargetsWithStretchAndPressRipple()
    {
        var motion = TheatreLensMotion.PageOverlay();
        var first = new TheatreLensTarget("a", new TheatreRect(0, 0, 120, 120), 18);
        var second = new TheatreLensTarget("b", new TheatreRect(400, 0, 140, 140), 20);

        motion.SetTarget(first);
        Assert.True(motion.HasTarget);
        motion.Advance(0.016);

        motion.SetTarget(second);
        Assert.True(motion.IsActive);
        for (var i = 0; i < 6; i++) motion.Advance(0.016);
        Assert.True(motion.CurrentRect.CenterX > 50);
        Assert.True(motion.StretchX > 1.0);

        motion.TriggerPress(1);
        Assert.Equal(0.0, motion.RippleProgress);
        for (var i = 0; i < 60; i++) motion.Advance(0.016);
        Assert.Equal(1.0, motion.RippleProgress);
        Assert.InRange(motion.CurrentRect.CenterX, 468, 472);
    }

    [Fact]
    public void FeatherWaveOrdersTopToBottomOnArriveAndBottomToTopOnLeave()
    {
        TheatreRect[] frames =
        [
            new(0, 0, 100, 100),
            new(120, 4, 100, 100),
            new(0, 150, 100, 100),
            new(120, 152, 100, 100),
        ];

        var arriving = TheatreFeatherOrder.ComputeDiagonalTurns(frames, isArriving: true);
        Assert.Equal([(0, 0), (1, 1), (2, 1), (3, 2)], arriving);

        var leaving = TheatreFeatherOrder.ComputeDiagonalTurns(frames, isArriving: false);
        Assert.Equal([(2, 0), (3, 1), (0, 1), (1, 2)], leaving);
    }

    [Fact]
    public void LiquidSdfFormsMetaballNeckBetweenCloseCapsules()
    {
        var a = new TheatreRect(10, 10, 40, 30);
        var b = new TheatreRect(58, 10, 40, 30); // 8px gap between capsules

        // Midpoint of the 8px gap (x=54, y=25): with small smoothK it stays outside, with large smoothK it bridges.
        var sampA = TheatreLiquidSdf.SdCapsuleWithGrad(54, 25, a);
        var sampB = TheatreLiquidSdf.SdCapsuleWithGrad(54, 25, b);
        Assert.True(TheatreLiquidSdf.SminOpposed(sampA, sampB, smoothK: 1.5) > 0);
        Assert.True(TheatreLiquidSdf.SminOpposed(sampA, sampB, smoothK: 22.0) < 0);

        var pixels = new byte[120 * 50 * 4];
        var dirty = TheatreLiquidSdf.RenderDroplets(pixels, 120, 50, a, b, smoothK: 22.0, alphaOut: 0.25);
        Assert.False(dirty.IsEmpty);
        // Midpoint pixel alpha should be non-zero because the neck bridged across the gap.
        var midIdx = (25 * 120 + 54) * 4;
        Assert.True(pixels[midIdx + 3] > 0);
    }

    [Fact]
    public void ScrollTrailModelOffsetsBucketsWithLagAndSettlesToZero()
    {
        var trail = new TheatreScrollTrailModel();
        trail.OnScrollDelta(40.0);
        Assert.True(trail.IsActive);

        // Advance several frames: bucket 0 (stiffest) rebounds faster toward 0 than bucket 11 (trailing).
        for (var i = 0; i < 6; i++) trail.Advance(0.016);
        Assert.True(Math.Abs(trail.OffsetForBucket(0)) < Math.Abs(trail.OffsetForBucket(11)));

        for (var i = 0; i < 120; i++) trail.Advance(0.016);
        Assert.False(trail.IsActive);
        Assert.Equal(0.0, trail.OffsetForBucket(0));
        Assert.Equal(0.0, trail.OffsetForBucket(11));
    }

    [Fact]
    public void ScrollMathComputesClearanceQuantizedHeroAndLookaheadOffsets()
    {
        Assert.Equal(0.0, TheatreScrollMath.TopBarClearance(16.0), 3);
        Assert.Equal(0.5, TheatreScrollMath.TopBarClearance(56.0), 3);
        Assert.Equal(1.0, TheatreScrollMath.TopBarClearance(96.0), 3);

        var (alphaHalf, driftHalf) = TheatreScrollMath.ComputeHeroScrollState(scrollOffset: 50.0, heroHeight: 200.0);
        Assert.Equal(0.5, alphaHalf, 3);
        Assert.Equal(-40.0, driftHalf, 3);

        var inside = TheatreScrollMath.ComputeLookaheadOffset(120, 180, 190, 250, currentOffset: 0, safeStart: 100, safeEnd: 500, direction: 1);
        Assert.Null(inside);

        var scrollForward = TheatreScrollMath.ComputeLookaheadOffset(400, 460, 470, 540, currentOffset: 100, safeStart: 100, safeEnd: 500, direction: 1);
        Assert.Equal(140.0, scrollForward);

        var scrollBack = TheatreScrollMath.ComputeLookaheadOffset(110, 170, 40, 100, currentOffset: 200, safeStart: 100, safeEnd: 500, direction: -1);
        Assert.Equal(140.0, scrollBack);
    }
}
