using System.ComponentModel;
using Cadence.Core.Playback;
using Cadence.Core.Theatre;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Cadence.Theatre;

/// <summary>
/// Theatre Mode root view: living blurred artwork backdrop, browse host, Now Playing stage,
/// floating glass top bar, overlay menus, and screen transitions.
/// </summary>
public sealed partial class TheatreView : UserControl
{
    private bool _wasActive;
    private bool _wasStage;
    private bool _wasQuiet;
    private int _screenSwitchSerial;

    public TheatreView()
    {
        InitializeComponent();
        TheatreGlassEffects.AttachTopProgressiveBlur(TopProgressiveBlur);
        Session = new TheatreSession(DispatcherQueue);
        Session.SetMenuOriginRoot(RootGrid);

        TopBar.Bind(Session);
        MenuOverlay.Bind(Session);
        BrowseHost.Bind(Session);
        StageView.Bind(Session);

        BrowseHost.ExitAndShowOnboardingRequested += () => ExitAndShowOnboardingRequested?.Invoke();
        StageView.StageChanged += () => StageChanged?.Invoke();

        Session.Router.Changed += OnRouterChanged;
        Session.Focus.Changed += OnFocusOrAmbientChanged;
        Session.Focus.AmbientChanged += OnFocusOrAmbientChanged;
        Session.MenuChanged += OnFocusOrAmbientChanged;

        Loaded += (_, _) => AppServices.Player.PropertyChanged += OnPlayerChanged;
        Unloaded += (_, _) =>
        {
            AppServices.Player.PropertyChanged -= OnPlayerChanged;
            Session.Focus.Stop();
        };
    }

    public TheatreSession Session { get; }

    public UIElement DragElement => TopBar.DragElement;
    public FrameworkElement StageElement => StageView.Stage;

    public bool IsVideoShown
    {
        set => StageView.IsVideoShown = value;
    }

    public bool IsStageVisible =>
        Session.Router.IsActive && Session.Router.Screen == TheatreScreen.Stage;

    public event Action? StageChanged;
    public event Action? ActiveChanged;
    public event Action? ExitAndShowOnboardingRequested;

    public void Enter(string? tabTag) => Session.Router.Enter(TheatreScreens.FromTab(tabTag));

    public void Toggle(string? tabTag) => Session.Router.Toggle(TheatreScreens.FromTab(tabTag));

    public bool HandleKey(VirtualKey key, bool isCtrl, bool isAlt, bool isShift) =>
        Session.HandleKey(key, isCtrl, isAlt, isShift);

    private async void OnRouterChanged()
    {
        var active = Session.Router.IsActive;
        var isStage = active && Session.Router.Screen == TheatreScreen.Stage;
        var justEnteredTheatre = active && !_wasActive;
        var justExitedTheatre = !active && _wasActive;
        var screenSwitched = active && _wasActive && isStage != _wasStage;

        var switchSerial = ++_screenSwitchSerial;

        if (!active)
        {
            Session.Focus.Stop();
        }
        else
        {
            Session.Focus.BumpActivity();
            DispatcherQueue.TryEnqueue(() =>
            {
                if (XamlRoot is { } root && FocusManager.GetFocusedElement(root) is not TextBox)
                {
                    Focus(FocusState.Programmatic);
                }
            });
        }

        if (justEnteredTheatre)
        {
            Canvas.SetZIndex(StageView, 1);
            Canvas.SetZIndex(BrowseHost, 0);
            BrowseHost.Visibility = !isStage ? Visibility.Visible : Visibility.Collapsed;
            BrowseHost.IsHitTestVisible = !isStage;
            StageView.Visibility = isStage ? Visibility.Visible : Visibility.Collapsed;
            StageView.IsHitTestVisible = isStage;
            TheatreAnimations.ResetScaleAndOpacity(BrowseHost);
            TheatreAnimations.ResetScaleAndOpacity(StageView);
            if (isStage) StageView.SyncAll();
        }
        else if (screenSwitched)
        {
            Canvas.SetZIndex(StageView, 1);
            Canvas.SetZIndex(BrowseHost, 0);

            if (isStage)
            {
                // The stage stays hidden while it is built; it comes in once that frame is on
                // screen (below), as the page leaves.
                ElementCompositionPreview.GetElementVisual(StageView).Opacity = 0f;
                StageView.Visibility = Visibility.Visible;
                StageView.IsHitTestVisible = true;
                StageView.SyncAll();

                BrowseHost.IsHitTestVisible = false;
                BrowseHost.AnimateLeaveToStage();
            }
            else
            {
                BrowseHost.Visibility = Visibility.Visible;
                BrowseHost.IsHitTestVisible = true;
                TheatreAnimations.AnimateScreenScaleTransition(
                    BrowseHost,
                    0f,
                    1f,
                    1f,
                    1f,
                    dampingRatio: 0.86f,
                    periodSeconds: 0.45,
                    fadeDurationMs: 140);

                StageView.IsHitTestVisible = false;
                TheatreAnimations.AnimateScreenScaleTransition(
                    StageView,
                    1f,
                    0f,
                    1f,
                    (float)TheatreTokens.ArriveScale,
                    dampingRatio: 0.86f,
                    periodSeconds: 0.60,
                    fadeDurationMs: 300);
            }
        }
        else if (active && isStage)
        {
            StageView.SyncAll();
        }

        _wasActive = active;
        _wasStage = isStage;

        UpdateChromeAndBackdrop();
        ActiveChanged?.Invoke();
        StageChanged?.Invoke();

        if (justEnteredTheatre || justExitedTheatre)
        {
            // Building the pages takes the UI thread a few hundred milliseconds: stay hidden
            // through that frame, then animate, so the whole transition is seen.
            if (justEnteredTheatre)
            {
                ElementCompositionPreview.GetElementVisual(this).Opacity = 0f;
            }
            await TheatreAnimations.NextRenderedFrameAsync();
            if (_screenSwitchSerial != switchSerial || Session.Router.IsActive != active) return;
        }

        if (justEnteredTheatre)
        {
            TheatreAnimations.AnimateScreenScaleTransition(
                this,
                0f,
                1f,
                (float)TheatreTokens.ArriveScale,
                1f,
                dampingRatio: 0.88f,
                periodSeconds: 0.70,
                fadeDurationMs: 360);
            TopBar.AnimateArrival();
        }
        else if (justExitedTheatre)
        {
            TheatreAnimations.AnimateScreenScaleTransition(
                this,
                1f,
                0f,
                1f,
                (float)TheatreTokens.ArriveScale,
                dampingRatio: 0.88f,
                periodSeconds: 0.70,
                fadeDurationMs: 300);
        }
        else if (screenSwitched)
        {
            if (isStage)
            {
                await TheatreAnimations.NextRenderedFrameAsync();
                if (_screenSwitchSerial != switchSerial || !Session.Router.IsActive) return;
                TheatreAnimations.AnimateScreenScaleTransition(
                    StageView,
                    0f,
                    1f,
                    (float)TheatreTokens.ArriveScale,
                    1f,
                    dampingRatio: 0.86f,
                    periodSeconds: 0.60,
                    fadeDurationMs: 420,
                    fadeDelayMs: TheatreTokens.StageArrivalDelayMs);
                StageView.AnimateArrival(TheatreTokens.StageArrivalDelayMs);
            }
            await Task.Delay(isStage ? TheatreTokens.FeatherOutTotalMs : 360);
            if (_screenSwitchSerial != switchSerial || !Session.Router.IsActive) return;
            if (isStage)
            {
                BrowseHost.Visibility = Visibility.Collapsed;
                TheatreAnimations.ResetScaleAndOpacity(BrowseHost);
            }
            else
            {
                StageView.Visibility = Visibility.Collapsed;
                TheatreAnimations.ResetScaleAndOpacity(StageView);
            }
        }
    }

    private void OnFocusOrAmbientChanged() => UpdateChromeAndBackdrop();

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerController.CurrentTrack) or nameof(PlayerController.Status))
        {
            DispatcherQueue.TryEnqueue(UpdateChromeAndBackdrop);
        }
    }

    private void UpdateChromeAndBackdrop()
    {
        var player = AppServices.Player;
        var isStage = Session.Router.IsActive && Session.Router.Screen == TheatreScreen.Stage;
        var isQuiet = Session.Focus.IsIdle && isStage && player.IsActive && Session.Menu is null;

        if (isQuiet != _wasQuiet)
        {
            _wasQuiet = isQuiet;
            TopBar.IsHitTestVisible = !isQuiet;
            TheatreAnimations.AnimateOpacity(TopBar, isQuiet ? 0.0f : 1.0f, 320);
            TheatreAnimations.AnimateOpacity(TopDim, isQuiet ? 0.0f : 1.0f, 320);
        }
        StageView.IsQuiet = isQuiet;

        var track = player.CurrentTrack;
        Backdrop.ArtworkUrl = isStage
            ? track?.LargeArtworkUrl ?? track?.ArtworkUrl
            : Session.Focus.AmbientUrl;
        Backdrop.IsMoving = player.IsActive;
    }

    private void RootGrid_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var pos = e.GetCurrentPoint(RootGrid).Position;
        Session.Focus.PointerMoved(pos.X, pos.Y);
    }

    private void RootGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        Session.Focus.BumpActivity();
    }
}
