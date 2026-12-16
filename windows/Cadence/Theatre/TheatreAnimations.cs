using System.Diagnostics;
using System.Numerics;
using Cadence.Core.Theatre;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Cadence.Theatre;

/// <summary>
/// WinUI Composition and Storyboard animation helpers matching Theatre Mode's springs,
/// cascade, two-stage turnstile feather transitions, two-way budding, cross-slides,
/// scroll edge fades, and transport wave swell.
/// </summary>
/// <summary>
/// A spring, played as keyframes sampled from a damped spring's step response. Composition's own
/// spring animations settled several times slower than their period asked for, and a keyframe
/// animation has a known duration. Set like Composition's spring: <see cref="Period"/> is the
/// undamped period, <see cref="DampingRatio"/> below 1 overshoots.
/// </summary>
internal sealed class SpringSpec(Compositor compositor)
{
    public Vector3 FinalValue { get; set; }
    public float DampingRatio { get; set; } = 1f;
    public TimeSpan Period { get; set; } = TimeSpan.FromSeconds(0.5);
    public TimeSpan DelayTime { get; set; }
    public AnimationDelayBehavior DelayBehavior { get; set; } = AnimationDelayBehavior.SetInitialValueAfterDelay;

    public void Start(Visual visual, string property) =>
        visual.StartAnimation(property, TheatreSpring.Animation(compositor, FinalValue, DampingRatio, Period.TotalSeconds, DelayTime, DelayBehavior));
}

internal static class TheatreSpring
{
    private const double SettleTolerance = 0.002;
    private const int SamplesPerSecond = 60;

    /// <summary>How far along a spring is at <paramref name="t"/> seconds: 0 at the start, 1 at rest.</summary>
    public static double Progress(double t, double damping, double period)
    {
        var omega = 2 * Math.PI / Math.Max(0.01, period);
        if (damping >= 1) return 1 - Math.Exp(-omega * t) * (1 + omega * t);
        var decay = damping * omega;
        var damped = omega * Math.Sqrt(1 - damping * damping);
        return 1 - Math.Exp(-decay * t) * (Math.Cos(damped * t) + decay / damped * Math.Sin(damped * t));
    }

    /// <summary>How long the spring takes to come within a hair of rest.</summary>
    public static double SettleSeconds(double damping, double period)
    {
        var omega = 2 * Math.PI / Math.Max(0.01, period);
        if (damping >= 1) return Math.Min(4, 9.2 / omega);
        var decay = damping * omega;
        var amplitude = 1 + decay / (omega * Math.Sqrt(1 - damping * damping));
        return Math.Clamp(Math.Log(amplitude / SettleTolerance) / decay, 0.05, 4);
    }

    /// <summary>Built animations by shape. Starting an animation copies it, so one can be reused
    /// with a new end value each time: tiles focus and unfocus constantly.</summary>
    private static readonly Dictionary<(double Damping, double Period, TimeSpan Delay, AnimationDelayBehavior Behavior), Vector3KeyFrameAnimation> Built = [];

    public static Vector3KeyFrameAnimation Animation(
        Compositor compositor,
        Vector3 final,
        double damping,
        double period,
        TimeSpan delay = default,
        AnimationDelayBehavior delayBehavior = AnimationDelayBehavior.SetInitialValueAfterDelay)
    {
        var key = (damping, period, delay, delayBehavior);
        if (!Built.TryGetValue(key, out var animation))
        {
            var duration = SettleSeconds(damping, period);
            animation = compositor.CreateVector3KeyFrameAnimation();
            animation.Duration = TimeSpan.FromSeconds(duration);
            animation.DelayTime = delay;
            animation.DelayBehavior = delayBehavior;
            animation.SetVector3Parameter("final", final);
            var linear = compositor.CreateLinearEasingFunction();
            var samples = Math.Clamp((int)(duration * SamplesPerSecond), 8, 90);
            for (var i = 1; i < samples; i++)
            {
                var fraction = (float)i / samples;
                var amount = Progress(fraction * duration, damping, period)
                    .ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture);
                animation.InsertExpressionKeyFrame(fraction, $"Lerp(this.StartingValue, final, {amount})", linear);
            }
            animation.InsertExpressionKeyFrame(1f, "final", linear);
            Built[key] = animation;
        }
        animation.SetVector3Parameter("final", final);
        return animation;
    }
}

internal static class TheatreAnimations
{
    /// <summary>
    /// Waits until the next frame has been drawn. Animations started after a heavy layout pass,
    /// such as building a page, would otherwise run while the UI thread is busy and be over
    /// before their first frame shows.
    /// </summary>
    public static Task NextRenderedFrameAsync()
    {
        var done = new TaskCompletionSource();
        var frames = 0;
        void OnRendering(object? sender, object e)
        {
            // The first Rendering is the frame that lays out the new content; the second comes
            // once it's on screen.
            if (++frames < 2) return;
            CompositionTarget.Rendering -= OnRendering;
            done.TrySetResult();
        }
        CompositionTarget.Rendering += OnRendering;
        return done.Task;
    }

    public static void EnableImplicitOffsetAndScale(UIElement element)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
    }

    public static void AnimateSpringScale(
        FrameworkElement element,
        float targetScale,
        double anchorX = 0.5,
        double anchorY = 0.5,
        float dampingRatio = 0.72f,
        double periodSeconds = 0.28)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        if (element.XamlRoot is null || _isInstant)
        {
            // Still being built, or asked to: nothing to see move, so take the size straight away.
            if (element.ActualWidth > 0)
            {
                visual.CenterPoint = new Vector3((float)(element.ActualWidth * anchorX), (float)(element.ActualHeight * anchorY), 0f);
            }
            void OnSized(object sender, SizeChangedEventArgs e)
            {
                element.SizeChanged -= OnSized;
                visual.CenterPoint = new Vector3((float)(e.NewSize.Width * anchorX), (float)(e.NewSize.Height * anchorY), 0f);
            }
            if (element.ActualWidth <= 0 && targetScale != 1f) element.SizeChanged += OnSized;
            visual.StopAnimation("Scale");
            visual.Scale = new Vector3(targetScale, targetScale, 1f);
            return;
        }
        UpdateCenterPoint(element, visual, anchorX, anchorY);

        var spring = new SpringSpec(compositor);
        spring.FinalValue = new Vector3(targetScale, targetScale, 1f);
        spring.DampingRatio = dampingRatio;
        spring.Period = TimeSpan.FromSeconds(periodSeconds);
        spring.Start(visual, "Scale");
    }

    public static void AnimatePressBounce(FrameworkElement element, float restingScale = 1.0f)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        UpdateCenterPoint(element, visual, 0.5, 0.5);

        var anim = compositor.CreateVector3KeyFrameAnimation();
        anim.Duration = TimeSpan.FromMilliseconds(360);
        anim.InsertKeyFrame(0.0f, new Vector3(restingScale, restingScale, 1f));
        anim.InsertKeyFrame(0.22f, new Vector3(0.94f, 0.94f, 1f));
        anim.InsertKeyFrame(0.58f, new Vector3(restingScale * 1.18f, restingScale * 1.18f, 1f));
        anim.InsertKeyFrame(1.0f, new Vector3(restingScale, restingScale, 1f));
        visual.StartAnimation("Scale", anim);
    }

    public static void AnimateWaveSwell(FrameworkElement element, int delayMs)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        UpdateCenterPoint(element, visual, 0.5, 0.5);

        var anim = compositor.CreateVector3KeyFrameAnimation();
        anim.Duration = TimeSpan.FromMilliseconds(420);
        anim.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        anim.InsertKeyFrame(0.0f, new Vector3(1f, 1f, 1f));
        anim.InsertKeyFrame(0.38f, new Vector3(1.10f, 1.10f, 1f));
        anim.InsertKeyFrame(1.0f, new Vector3(1f, 1f, 1f));
        visual.StartAnimation("Scale", anim);
    }

    public static void AnimateOpacity(UIElement element, float targetOpacity, int durationMs = 260, int delayMs = 0, float? fromOpacity = null)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        if ((element.XamlRoot is null || _isInstant) && fromOpacity is null && delayMs == 0)
        {
            // Still being built, or asked to: take the opacity straight away.
            visual.StopAnimation("Opacity");
            visual.Opacity = targetOpacity;
            return;
        }
        if (fromOpacity is { } from) visual.Opacity = from;
        var anim = compositor.CreateScalarKeyFrameAnimation();
        anim.Duration = TimeSpan.FromMilliseconds(durationMs);
        if (delayMs > 0)
        {
            anim.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            anim.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        }
        if (fromOpacity is { } initial) anim.InsertKeyFrame(0.0f, initial);
        anim.InsertKeyFrame(1.0f, targetOpacity, compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0.9f), new Vector2(0.3f, 1f)));
        visual.StartAnimation("Opacity", anim);
    }

    /// <summary>Initial Theatre entrance cascade matching <c>.theatreCascade(step:)</c>.</summary>
    public static void AnimateCascade(FrameworkElement element, int step, int extraDelayMs = 0)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var delay = TimeSpan.FromMilliseconds(extraDelayMs + step * TheatreTokens.CascadeStepMs);

        visual.Opacity = 0f;
        visual.Properties.InsertVector3("Translation", new Vector3(0f, (float)TheatreTokens.CascadeOffset, 0f));
        // The page is still being built: start once it's on screen, so no row arrives unseen.
        StartAfterFrame(() => StartCascade(visual, compositor, delay));
    }

    private static bool _isInstant;

    /// <summary>Runs <paramref name="action"/> with focus springs and fades applied at once.</summary>
    public static void Instantly(Action action)
    {
        var was = _isInstant;
        _isInstant = true;
        try { action(); }
        finally { _isInstant = was; }
    }

    private static List<Action>? _afterFrame;

    /// <summary>Starts an animation once the frame being built is on screen. Everything queued for
    /// the same frame starts together, so staggered delays stay in step.</summary>
    public static void StartAfterFrame(Action start)
    {
        if (_afterFrame is null)
        {
            _afterFrame = [];
            _ = FlushAfterFrameAsync();
        }
        _afterFrame.Add(start);
    }

    private static async Task FlushAfterFrameAsync()
    {
        await NextRenderedFrameAsync();
        var starts = _afterFrame ?? [];
        _afterFrame = null;
        foreach (var start in starts) start();
    }

    private static void StartCascade(Visual visual, Compositor compositor, TimeSpan delay)
    {
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.12f, 0.9f), new Vector2(0.24f, 1f));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(420);
        fade.DelayTime = delay;
        fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, ease);
        visual.StartAnimation("Opacity", fade);

        var slide = new SpringSpec(compositor);
        slide.DelayTime = delay;
        slide.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        slide.FinalValue = Vector3.Zero;
        slide.DampingRatio = 0.88f;
        slide.Period = TimeSpan.FromSeconds(0.70);
        slide.Start(visual, "Translation");
    }

    /// <summary>Pre-hides an incoming element before page-turn layout measurement so it never flashes.</summary>
    public static void PrepareFeatherWait(FrameworkElement element, bool isForward)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var dir = isForward ? 1f : -1f;
        visual.RotationAxis = new Vector3(0f, 1f, 0f);
        visual.Opacity = 0f;
        visual.RotationAngleInDegrees = -90f * dir;
        visual.Properties.InsertVector3("Translation", new Vector3(TheatreTokens.FeatherSlideDistance * dir, 0f, 0f));
    }

    /// <summary>Immediately resets an offscreen item skipped by the viewport feather run.</summary>
    public static void RevealFeatherImmediate(FrameworkElement element)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Opacity");
        visual.StopAnimation("RotationAngleInDegrees");
        visual.StopAnimation("Translation.X");
        visual.Opacity = 1f;
        visual.RotationAngleInDegrees = 0f;
        visual.Properties.InsertVector3("Translation", Vector3.Zero);
    }

    /// <summary>Turnstile arrival matching <c>TheatreGlass.kt</c>: 250ms -90° Y swing, 900ms 70px slide, 100ms fade.</summary>
    public static void AnimateFeatherIn(
        FrameworkElement element,
        int waveStep,
        bool isForward,
        double hingeX = 0.0,
        int waitMs = 0)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var dir = isForward ? 1f : -1f;
        var delay = TimeSpan.FromMilliseconds(waitMs + Math.Min(waveStep, TheatreTokens.FeatherInMaxSteps) * TheatreTokens.FeatherInStepMs);

        UpdateCenterPoint(element, visual, hingeX, 0.5);
        visual.RotationAxis = new Vector3(0f, 1f, 0f);
        visual.Opacity = 0f;
        visual.RotationAngleInDegrees = -90f * dir;
        visual.Properties.InsertVector3("Translation", new Vector3(TheatreTokens.FeatherSlideDistance * dir, 0f, 0f));

        var fadeEase = compositor.CreateCubicBezierEasingFunction(new Vector2(0.0f, 0.0f), new Vector2(0.58f, 1.0f));
        var rotEase = compositor.CreateCubicBezierEasingFunction(new Vector2(0.05f, 0.95f), new Vector2(0.02f, 1.0f));
        var slideEase = compositor.CreateCubicBezierEasingFunction(new Vector2(0.02f, 0.95f), new Vector2(0.05f, 1.0f));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(TheatreTokens.FeatherFadeInDurationMs);
        fade.DelayTime = delay;
        fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, fadeEase);
        visual.StartAnimation("Opacity", fade);

        var rot = compositor.CreateScalarKeyFrameAnimation();
        rot.Duration = TimeSpan.FromMilliseconds(TheatreTokens.FeatherInDurationMs);
        rot.DelayTime = delay;
        rot.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        rot.InsertKeyFrame(0f, -90f * dir);
        rot.InsertKeyFrame(1f, 0f, rotEase);
        visual.StartAnimation("RotationAngleInDegrees", rot);

        var slide = compositor.CreateScalarKeyFrameAnimation();
        slide.Duration = TimeSpan.FromMilliseconds(TheatreTokens.FeatherSettleDurationMs);
        slide.DelayTime = delay;
        slide.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        slide.InsertKeyFrame(0f, TheatreTokens.FeatherSlideDistance * dir);
        slide.InsertKeyFrame(1f, 0f, slideEase);
        visual.StartAnimation("Translation.X", slide);
    }

    /// <summary>Turnstile exit matching <c>TheatreGlass.kt</c>: bottom-to-top 150ms +90° Y swing & fade.</summary>
    public static void AnimateFeatherOut(
        FrameworkElement element,
        int waveStep,
        bool isForward,
        double hingeX = 0.0)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var dir = isForward ? 1f : -1f;
        var delay = TimeSpan.FromMilliseconds(Math.Min(waveStep, TheatreTokens.FeatherOutMaxSteps) * TheatreTokens.FeatherOutStepMs);

        UpdateCenterPoint(element, visual, hingeX, 0.5);
        visual.RotationAxis = new Vector3(0f, 1f, 0f);

        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.42f, 0.0f), new Vector2(1.0f, 1.0f));

        var rot = compositor.CreateScalarKeyFrameAnimation();
        rot.Duration = TimeSpan.FromMilliseconds(TheatreTokens.FeatherOutDurationMs);
        rot.DelayTime = delay;
        rot.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        rot.InsertKeyFrame(0f, 0f);
        rot.InsertKeyFrame(1f, 90f * dir, ease);
        visual.StartAnimation("RotationAngleInDegrees", rot);

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(TheatreTokens.FeatherOutDurationMs);
        fade.DelayTime = delay;
        fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        fade.InsertKeyFrame(0f, 1f);
        fade.InsertKeyFrame(1f, 0f, ease);
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>Two-way budding reveal from a normalized origin and offset matching <c>theatreBudProgress</c>.</summary>
    public static void AnimateBudIn(
        FrameworkElement element,
        double anchorX = 0.5,
        double anchorY = 0.5,
        float startScale = 0.12f,
        float offsetX = 0f,
        float offsetY = 0f)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        UpdateCenterPoint(element, visual, anchorX, anchorY);

        visual.Opacity = 0f;
        visual.Scale = new Vector3(startScale, startScale, 1f);
        visual.Properties.InsertVector3("Translation", new Vector3(offsetX, offsetY, 0f));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(220);
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, compositor.CreateCubicBezierEasingFunction(new Vector2(0.14f, 0.9f), new Vector2(0.24f, 1f)));
        visual.StartAnimation("Opacity", fade);

        var scaleSpring = new SpringSpec(compositor);
        scaleSpring.FinalValue = new Vector3(1f, 1f, 1f);
        scaleSpring.DampingRatio = 0.76f;
        scaleSpring.Period = TimeSpan.FromSeconds(0.50);
        scaleSpring.Start(visual, "Scale");

        var slideSpring = new SpringSpec(compositor);
        slideSpring.FinalValue = Vector3.Zero;
        slideSpring.DampingRatio = 0.76f;
        slideSpring.Period = TimeSpan.FromSeconds(0.50);
        slideSpring.Start(visual, "Translation");
    }

    /// <summary>Reverse budding close toward a normalized origin and offset.</summary>
    public static void AnimateBudOut(
        FrameworkElement element,
        double anchorX = 0.5,
        double anchorY = 0.5,
        float endScale = 0.12f,
        float offsetX = 0f,
        float offsetY = 0f)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        UpdateCenterPoint(element, visual, anchorX, anchorY);

        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.22f, 0.8f), new Vector2(0.32f, 1f));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(260);
        fade.InsertKeyFrame(1f, 0f, ease);
        visual.StartAnimation("Opacity", fade);

        var scaleSpring = new SpringSpec(compositor);
        scaleSpring.FinalValue = new Vector3(endScale, endScale, 1f);
        scaleSpring.DampingRatio = 0.84f;
        scaleSpring.Period = TimeSpan.FromSeconds(0.40);
        scaleSpring.Start(visual, "Scale");

        var slideSpring = new SpringSpec(compositor);
        slideSpring.FinalValue = new Vector3(offsetX, offsetY, 0f);
        slideSpring.DampingRatio = 0.84f;
        slideSpring.Period = TimeSpan.FromSeconds(0.40);
        slideSpring.Start(visual, "Translation");
    }

    /// <summary>Spring-driven scale + opacity screen or shell transition.</summary>
    public static void AnimateScreenScaleTransition(
        FrameworkElement element,
        float fromOpacity,
        float toOpacity,
        float fromScale,
        float toScale,
        float dampingRatio = 0.86f,
        double periodSeconds = 0.60,
        int fadeDurationMs = 340,
        int fadeDelayMs = 0)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        UpdateCenterPoint(element, visual, 0.5, 0.5);

        visual.Opacity = fromOpacity;
        visual.Scale = new Vector3(fromScale, fromScale, 1f);

        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 0.9f), new Vector2(0.28f, 1f));
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(fadeDurationMs);
        if (fadeDelayMs > 0) fade.DelayTime = TimeSpan.FromMilliseconds(fadeDelayMs);
        fade.InsertKeyFrame(0f, fromOpacity);
        fade.InsertKeyFrame(1f, toOpacity, ease);
        visual.StartAnimation("Opacity", fade);

        var scale = new SpringSpec(compositor);
        scale.FinalValue = new Vector3(toScale, toScale, 1f);
        scale.DampingRatio = dampingRatio;
        scale.Period = TimeSpan.FromSeconds(periodSeconds);
        scale.Start(visual, "Scale");
    }

    public static void ResetScaleAndOpacity(FrameworkElement element)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Scale");
        visual.StopAnimation("Translation");
        visual.Opacity = 1f;
        visual.Scale = new Vector3(1f, 1f, 1f);
        visual.Properties.InsertVector3("Translation", Vector3.Zero);
    }

    public static void AnimateTrackSlideIn(FrameworkElement element, float offsetX = 120f, float offsetY = 0f, float fromScale = 0.90f)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        UpdateCenterPoint(element, visual, 0.5, 0.5);

        visual.Opacity = 0f;
        visual.Scale = new Vector3(fromScale, fromScale, 1f);
        visual.Properties.InsertVector3("Translation", new Vector3(offsetX, offsetY, 0f));

        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.14f, 0.9f), new Vector2(0.24f, 1f));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(340);
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, ease);
        visual.StartAnimation("Opacity", fade);

        var scale = new SpringSpec(compositor);
        scale.FinalValue = new Vector3(1f, 1f, 1f);
        scale.DampingRatio = 0.86f;
        scale.Period = TimeSpan.FromSeconds(0.60);
        scale.Start(visual, "Scale");

        var slide = new SpringSpec(compositor);
        slide.FinalValue = Vector3.Zero;
        slide.DampingRatio = 0.86f;
        slide.Period = TimeSpan.FromSeconds(0.60);
        slide.Start(visual, "Translation");
    }

    public static void AnimateTrackSlideOut(FrameworkElement element, float offsetX = -120f, float offsetY = 0f, float toScale = 0.90f)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        UpdateCenterPoint(element, visual, 0.5, 0.5);

        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0.9f), new Vector2(0.3f, 1f));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(320);
        fade.InsertKeyFrame(1f, 0f, ease);
        visual.StartAnimation("Opacity", fade);

        var scale = new SpringSpec(compositor);
        scale.FinalValue = new Vector3(toScale, toScale, 1f);
        scale.DampingRatio = 0.86f;
        scale.Period = TimeSpan.FromSeconds(0.60);
        scale.Start(visual, "Scale");

        var slide = new SpringSpec(compositor);
        slide.FinalValue = new Vector3(offsetX, offsetY, 0f);
        slide.DampingRatio = 0.86f;
        slide.Period = TimeSpan.FromSeconds(0.60);
        slide.Start(visual, "Translation");
    }

    public static void AnimateHeroPreview(FrameworkElement element, float fromY = 16f)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;

        visual.Opacity = 0f;
        visual.Properties.InsertVector3("Translation", new Vector3(0f, fromY, 0f));

        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 0.92f), new Vector2(0.28f, 1f));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(220);
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, ease);
        visual.StartAnimation("Opacity", fade);

        var slide = new SpringSpec(compositor);
        slide.FinalValue = Vector3.Zero;
        slide.DampingRatio = 0.90f;
        slide.Period = TimeSpan.FromSeconds(0.45);
        slide.Start(visual, "Translation");
    }

    public static void AnimateHeroExit(FrameworkElement element, float toY = -8f)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;

        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0.9f), new Vector2(0.3f, 1f));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(200);
        fade.InsertKeyFrame(1f, 0f, ease);
        visual.StartAnimation("Opacity", fade);

        var slide = new SpringSpec(compositor);
        slide.FinalValue = new Vector3(0f, toY, 0f);
        slide.DampingRatio = 0.90f;
        slide.Period = TimeSpan.FromSeconds(0.45);
        slide.Start(visual, "Translation");
    }

    /// <summary>
    /// Attaches DComp compositor-thread ExpressionAnimations to drive hero fade and parallax drift
    /// frame-locked with <paramref name="scroller"/> at 120fps with zero UI-thread lag.
    /// </summary>
    public static void AttachHeroParallax(ScrollViewer scroller, FrameworkElement heroHost, double heroHeight)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(heroHost, true);
        var heroVisual = ElementCompositionPreview.GetElementVisual(heroHost);
        var compositor = heroVisual.Compositor;
        var scrollProps = ElementCompositionPreview.GetScrollViewerManipulationPropertySet(scroller);

        var fadeDist = Math.Max(1.0, heroHeight * TheatreTokens.HeroFadeDistanceFraction)
            .ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        var driftMax = (heroHeight * TheatreTokens.HeroScrollDrift * 0.65)
            .ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        // Quadratic ease-out keeps hero text from lingering dimly behind the top bar mid-scroll
        var opacityExpr = compositor.CreateExpressionAnimation(
            $"Clamp(1.0 + scroll.Translation.Y / {fadeDist}, 0.0, 1.0) * Clamp(1.0 + scroll.Translation.Y / {fadeDist}, 0.0, 1.0)");
        opacityExpr.SetReferenceParameter("scroll", scrollProps);
        heroVisual.StartAnimation("Opacity", opacityExpr);

        var driftExpr = compositor.CreateExpressionAnimation($"Vector3(0, -Clamp(-scroll.Translation.Y / {fadeDist}, 0.0, 1.0) * {driftMax}, 0)");
        driftExpr.SetReferenceParameter("scroll", scrollProps);
        heroVisual.StartAnimation("Translation", driftExpr);
    }

    public static void UpdateCenterPoint(FrameworkElement element, Visual visual, double anchorX, double anchorY)
    {
        // An element that has just been shown has no size until layout runs: run it now, so a
        // scale grows from the element's real centre rather than a corner.
        if (element.ActualWidth <= 0 && element.Visibility == Visibility.Visible && element.XamlRoot is not null)
        {
            element.UpdateLayout();
        }
        var w = element.ActualWidth > 0 ? element.ActualWidth : element.Width;
        var h = element.ActualHeight > 0 ? element.ActualHeight : element.Height;
        if (double.IsNaN(w) || w <= 0 || double.IsNaN(h) || h <= 0)
        {
            // Still unsized: set the centre once it has a size.
            void OnSized(object sender, SizeChangedEventArgs e)
            {
                element.SizeChanged -= OnSized;
                visual.CenterPoint = new Vector3((float)(e.NewSize.Width * anchorX), (float)(e.NewSize.Height * anchorY), 0f);
            }
            element.SizeChanged += OnSized;
            return;
        }
        visual.CenterPoint = new Vector3((float)(w * anchorX), (float)(h * anchorY), 0f);
    }

    /// <summary>Animated 3-bar equalizer indicator for the currently playing track.</summary>
    public static Border CreateNowPlayingBars()
    {
        var bars = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2.5,
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Center,
            Height = 14,
        };

        var durations = new[] { 420, 340, 500 };
        var froms = new[] { 0.30, 0.90, 0.40 };
        var tos = new[] { 1.00, 0.25, 0.95 };

        var sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
        for (var i = 0; i < 3; i++)
        {
            var scale = new ScaleTransform { ScaleY = froms[i] };
            var bar = new Border
            {
                Width = 3,
                Height = 14,
                CornerRadius = new CornerRadius(1.5),
                Background = new SolidColorBrush(Colors.White),
                VerticalAlignment = VerticalAlignment.Bottom,
                RenderTransformOrigin = new Windows.Foundation.Point(0.5, 1.0),
                RenderTransform = scale,
            };
            bars.Children.Add(bar);

            var anim = new DoubleAnimation
            {
                From = froms[i],
                To = tos[i],
                Duration = TimeSpan.FromMilliseconds(durations[i]),
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Storyboard.SetTarget(anim, scale);
            Storyboard.SetTargetProperty(anim, "ScaleY");
            sb.Children.Add(anim);
        }

        var badge = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(190, 0, 0, 0)),
            BorderBrush = new SolidColorBrush(TheatreTokens.White(90)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(5),
            Child = bars,
        };
        badge.Loaded += (_, _) => sb.Begin();
        badge.Unloaded += (_, _) => sb.Stop();
        return badge;
    }
}

/// <summary>
/// Intercepts vertical mouse-wheel events inside a horizontal shelf strip so they scroll the
/// enclosing vertical <see cref="ScrollViewer"/> instead of shifting the shelf sideways, while
/// keeping horizontal tilt-wheels, Shift+wheel, touchpad panning, and keyboard lookahead intact.
/// </summary>
internal static class TheatreShelfWheelBridge
{
    public static void Attach(Panel strip, ScrollViewer hScroll, ScrollViewer vScroll)
    {
        var pendingY = 0.0;
        var lastWheelUtc = DateTime.MinValue;

        // Reset tracked wheel target if the user wheels directly on vScroll outside this strip
        vScroll.AddHandler(UIElement.PointerWheelChangedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) =>
        {
            lastWheelUtc = DateTime.MinValue;
        }), handledEventsToo: false);

        strip.PointerWheelChanged += (_, e) =>
        {
            var props = e.GetCurrentPoint(strip).Properties;
            if (props.IsHorizontalMouseWheel) return;

            if ((e.KeyModifiers & Windows.System.VirtualKeyModifiers.Shift) != 0)
            {
                if (hScroll.ScrollableWidth > 0)
                {
                    var nextX = Math.Clamp(hScroll.HorizontalOffset - props.MouseWheelDelta * 0.85, 0.0, hScroll.ScrollableWidth);
                    hScroll.ChangeView(nextX, null, null, disableAnimation: false);
                    e.Handled = true;
                }
                return;
            }

            if (vScroll.ScrollableHeight <= 0)
            {
                e.Handled = true;
                return;
            }

            var viewH = vScroll.ViewportHeight > 0 ? vScroll.ViewportHeight : vScroll.ActualHeight;
            var notchPx = Math.Clamp(viewH * 0.15, 72.0, 140.0);
            var now = DateTime.UtcNow;
            var baseY = (now - lastWheelUtc).TotalMilliseconds < 350
                ? pendingY
                : vScroll.VerticalOffset;
            var nextY = Math.Clamp(baseY - (props.MouseWheelDelta / 120.0) * notchPx, 0.0, vScroll.ScrollableHeight);
            pendingY = nextY;
            lastWheelUtc = now;

            vScroll.ChangeView(null, nextY, null, disableAnimation: false);
            e.Handled = true;
        };
    }
}

internal sealed record TheatreTurnContext(
    bool AnimateTurn,
    bool AnimateCascade,
    bool IsForward,
    int ArrivalDelayMs,
    double InitialScrollOffset = 0.0,
    Action<double>? OnScrollOffsetChanged = null);

/// <summary>
/// Coordinates diagonal viewport-culled turnstile arrival and leaving waves for a Browse page,
/// matching <c>TheatreFeatherRun</c> in <c>TheatreGlass.kt</c>.
/// </summary>
internal sealed class TheatreFeatherScope
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, TheatreFeatherScope> PageMap = new();

    private readonly List<FrameworkElement> _items = [];
    private readonly bool _isForward;
    private readonly int _waitMs;
    private bool _flushedArrival;

    public TheatreFeatherScope(bool animateTurn, bool isForward, int waitMs)
    {
        AnimateTurn = animateTurn;
        _isForward = isForward;
        _waitMs = waitMs;
        IsTurning = animateTurn;
    }

    public bool AnimateTurn { get; }
    public bool IsTurning { get; private set; }
    public event Action? TurningEnded;

    public static void Attach(UIElement page, TheatreFeatherScope scope) => PageMap.AddOrUpdate(page, scope);

    public static TheatreFeatherScope? For(UIElement? page) =>
        page is not null && PageMap.TryGetValue(page, out var scope) ? scope : null;

    public void Register(FrameworkElement element)
    {
        _items.Add(element);
        if (AnimateTurn) TheatreAnimations.PrepareFeatherWait(element, _isForward);
    }

    public async void FlushArrival(FrameworkElement viewport)
    {
        if (!AnimateTurn || _flushedArrival) return;
        _flushedArrival = true;

        if (viewport.ActualWidth <= 0)
        {
            void OnLayout(object? s, object e)
            {
                if (viewport.ActualWidth <= 0) return;
                viewport.LayoutUpdated -= OnLayout;
                RunArrivalFlush(viewport);
            }
            viewport.LayoutUpdated += OnLayout;
            return;
        }
        RunArrivalFlush(viewport);
    }

    private async void RunArrivalFlush(FrameworkElement viewport)
    {
        var slideOffset = _isForward ? TheatreTokens.FeatherSlideDistance : -TheatreTokens.FeatherSlideDistance;
        var viewW = viewport.ActualWidth > 0 ? viewport.ActualWidth : 1280;
        var viewH = viewport.ActualHeight > 0 ? viewport.ActualHeight : 800;
        var visible = CollectVisibleFrames(viewport, viewW, viewH, slideOffset, out var offscreen);
        foreach (var el in offscreen) TheatreAnimations.RevealFeatherImmediate(el);

        var frames = visible.Select(v => v.Rect).ToList();
        foreach (var (idx, waveStep) in TheatreFeatherOrder.ComputeDiagonalTurns(frames, isArriving: true, TheatreTokens.FeatherRowTolerance))
        {
            var (el, rect) = visible[idx];
            var hingeX = rect.Width > 0 ? (0.0 - rect.Left) / rect.Width : 0.0;
            TheatreAnimations.AnimateFeatherIn(el, waveStep, _isForward, hingeX, _waitMs);
        }

        await Task.Delay(_waitMs + TheatreTokens.FeatherLensHoldMs);
        IsTurning = false;
        TurningEnded?.Invoke();
    }

    public void AnimateOut(FrameworkElement viewport, bool isForward)
    {
        var viewW = viewport.ActualWidth > 0 ? viewport.ActualWidth : 1280;
        var viewH = viewport.ActualHeight > 0 ? viewport.ActualHeight : 800;
        var visible = CollectVisibleFrames(viewport, viewW, viewH, 0.0, out _);
        var frames = visible.Select(v => v.Rect).ToList();
        foreach (var (idx, waveStep) in TheatreFeatherOrder.ComputeDiagonalTurns(frames, isArriving: false, TheatreTokens.FeatherRowTolerance))
        {
            var (el, rect) = visible[idx];
            var hingeX = rect.Width > 0 ? (0.0 - rect.Left) / rect.Width : 0.0;
            TheatreAnimations.AnimateFeatherOut(el, waveStep, isForward, hingeX);
        }
    }

    private List<(FrameworkElement Element, TheatreRect Rect)> CollectVisibleFrames(
        FrameworkElement viewport,
        double viewW,
        double viewH,
        double appliedSlideOffsetX,
        out List<FrameworkElement> offscreen)
    {
        var visible = new List<(FrameworkElement, TheatreRect)>();
        offscreen = [];
        foreach (var el in _items)
        {
            if (el.XamlRoot is null || viewport.XamlRoot is null || el.ActualWidth <= 0 || el.ActualHeight <= 0)
            {
                offscreen.Add(el);
                continue;
            }
            try
            {
                var pt = el.TransformToVisual(viewport).TransformPoint(new Windows.Foundation.Point(0, 0));
                var left = pt.X - appliedSlideOffsetX;
                var rect = new TheatreRect(left, pt.Y, el.ActualWidth, el.ActualHeight);
                var inY = rect.Bottom > 0 && rect.Top < viewH;
                var inX = rect.Right > -80 && rect.Left < viewW + 80;
                if (inY && inX) visible.Add((el, rect));
                else offscreen.Add(el);
            }
            catch
            {
                offscreen.Add(el);
            }
        }
        return visible;
    }
}

/// <summary>
/// Progressively softens scrolled items entering the top bar region (<c>theatreTopBlur</c>)
/// or top/bottom edge bands (<c>theatreScrollEdgeBlur</c> / <c>edgeFade</c>).
/// </summary>
internal sealed class TheatreScrollEdgeFade
{
    private sealed class TrackedFadeItem(FrameworkElement element, Visual visual, double baseOpacity)
    {
        public FrameworkElement Element { get; } = element;
        public Visual Visual { get; } = visual;
        public double BaseOpacity { get; } = baseOpacity;
        public double? CachedContentTop { get; set; }
        public float LastAppliedOpacity { get; set; } = -1f;
    }

    private readonly ScrollViewer _scroller;
    private readonly TheatreFeatherScope? _feather;
    private readonly bool _isBandMode;
    private readonly double _topInset;
    private readonly double _bottomInset;
    private readonly double _reach;
    private readonly List<TrackedFadeItem> _items = [];
    private readonly EventHandler<ScrollViewerViewChangedEventArgs> _onViewChanged;
    private readonly SizeChangedEventHandler _onSizeChanged;
    private readonly RoutedEventHandler _onLoaded;
    private readonly RoutedEventHandler _onUnloaded;
    private bool _detached;

    private TheatreScrollEdgeFade(
        ScrollViewer scroller,
        TheatreFeatherScope? feather,
        bool isBandMode,
        double topInset,
        double bottomInset,
        double reach)
    {
        _scroller = scroller;
        _feather = feather;
        _isBandMode = isBandMode;
        _topInset = topInset;
        _bottomInset = bottomInset;
        _reach = reach;

        _onViewChanged = (_, _) => Update();
        _onSizeChanged = (_, _) =>
        {
            for (var i = 0; i < _items.Count; i++) _items[i].CachedContentTop = null;
            Update();
        };
        _onLoaded = (_, _) => scroller.DispatcherQueue.TryEnqueue(Update);
        _onUnloaded = (_, _) => Detach();

        scroller.ViewChanged += _onViewChanged;
        scroller.SizeChanged += _onSizeChanged;
        scroller.Loaded += _onLoaded;
        scroller.Unloaded += _onUnloaded;
        if (feather is not null) feather.TurningEnded += Update;
        if (scroller.IsLoaded) scroller.DispatcherQueue.TryEnqueue(Update);
    }

    public static TheatreScrollEdgeFade ForTopBar(ScrollViewer scroller, TheatreFeatherScope? feather = null) =>
        new(scroller, feather, isBandMode: false, TheatreTokens.TopBlurFullDepth, TheatreTokens.TopBarHeight, 0);

    public static TheatreScrollEdgeFade ForBand(
        ScrollViewer scroller,
        double reach,
        double topInset = 0,
        double bottomInset = 0,
        TheatreFeatherScope? feather = null) =>
        new(scroller, feather, isBandMode: true, topInset, bottomInset, reach);

    public void RegisterItem(FrameworkElement element, double baseOpacity = 1.0) =>
        _items.Add(new TrackedFadeItem(element, ElementCompositionPreview.GetElementVisual(element), baseOpacity));

    public void Detach()
    {
        if (_detached) return;
        _detached = true;
        _scroller.ViewChanged -= _onViewChanged;
        _scroller.SizeChanged -= _onSizeChanged;
        _scroller.Loaded -= _onLoaded;
        _scroller.Unloaded -= _onUnloaded;
        if (_feather is not null) _feather.TurningEnded -= Update;
        _items.Clear();
    }

    public void Update()
    {
        if (_detached || _feather?.IsTurning == true || _scroller.XamlRoot is null) return;
        var viewH = _scroller.ViewportHeight > 0 ? _scroller.ViewportHeight : _scroller.ActualHeight;
        if (viewH <= 0) return;

        var scrollY = _scroller.VerticalOffset;
        var scrollable = _scroller.ScrollableHeight;
        var edgeRamp = Math.Max(8.0, _reach);
        var topBandBlend = Math.Clamp(scrollY / edgeRamp, 0.0, 1.0);
        var bottomBandBlend = scrollable > 0.5 ? Math.Clamp((scrollable - scrollY) / edgeRamp, 0.0, 1.0) : 0.0;

        for (var i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            var el = item.Element;
            if (el.XamlRoot is null || el.ActualHeight <= 0) continue;
            if (item.CachedContentTop is not { } contentTop)
            {
                if (!TryComputeLayoutTop(el, scrollY, out contentTop)) continue;
                item.CachedContentTop = contentTop;
            }

            var y = contentTop - scrollY;
            var h = el.ActualHeight;
            double factor;
            if (y > viewH + 24 || y + h < -24)
            {
                factor = 1.0;
            }
            else if (_isBandMode)
            {
                var centerY = y + h * 0.5;
                var raw = TheatreScrollMath.BandEdgeClearance(centerY, viewH, _topInset, _bottomInset, _reach);
                var activeBlend = centerY <= viewH * 0.5 ? topBandBlend : bottomBandBlend;
                factor = 1.0 - (1.0 - raw) * activeBlend;
            }
            else
            {
                // Keep tall horizontal shelf strips from vanishing while most of their tiles are still onscreen
                var maxProbeOffset = h > 120.0 ? 96.0 : 48.0;
                var probeY = y + Math.Min(h * 0.45, maxProbeOffset);
                factor = TheatreScrollMath.TopBarClearance(probeY, _topInset, _bottomInset);
            }

            var targetOpacity = (float)(item.BaseOpacity * factor);
            if (MathF.Abs(targetOpacity - item.LastAppliedOpacity) > 0.005f)
            {
                item.LastAppliedOpacity = targetOpacity;
                item.Visual.Opacity = targetOpacity;
            }
        }
    }

    private bool TryComputeLayoutTop(FrameworkElement el, double scrollY, out double contentTop)
    {
        // Sum static ActualOffset.Y up to scroller.Content so active cascade/turn Translation animations
        // never corrupt the cached content offset.
        if (_scroller.Content is FrameworkElement contentRoot)
        {
            var y = 0.0;
            FrameworkElement? cur = el;
            while (cur is not null && !ReferenceEquals(cur, contentRoot))
            {
                y += cur.ActualOffset.Y;
                cur = VisualTreeHelper.GetParent(cur) as FrameworkElement;
            }
            if (ReferenceEquals(cur, contentRoot))
            {
                contentTop = y + _scroller.Padding.Top;
                return true;
            }
        }

        try
        {
            contentTop = el.TransformToVisual(_scroller).TransformPoint(new Windows.Foundation.Point(0, 0)).Y + scrollY;
            return true;
        }
        catch
        {
            contentTop = 0;
            return false;
        }
    }
}

/// <summary>
/// Lookahead smooth scroll reveal for keyboard navigation matching <c>revealItemIfNeeded</c> in <c>TheatrePages.kt</c>.
/// </summary>
internal sealed class TheatreScrollLookahead
{
    private readonly ScrollViewer _scroller;
    private readonly TheatreSession _session;
    private readonly bool _isHorizontal;
    private readonly double _safeStartInset;
    private readonly double _safeEndInset;
    private readonly List<(TheatreFocusId Id, FrameworkElement Element)> _items = [];
    private readonly System.Action _onFocusChanged;
    private readonly RoutedEventHandler _onLoaded;
    private readonly RoutedEventHandler _onUnloaded;
    private int _previousIndex = -1;
    private bool _focusHooked;
    private bool _detached;

    public TheatreScrollLookahead(
        ScrollViewer scroller,
        TheatreSession session,
        bool isHorizontal,
        double safeStartInset,
        double safeEndInset)
    {
        _scroller = scroller;
        _session = session;
        _isHorizontal = isHorizontal;
        _safeStartInset = safeStartInset;
        _safeEndInset = safeEndInset;

        _onFocusChanged = RevealFocused;
        _onLoaded = (_, _) => HookFocus();
        _onUnloaded = (_, _) => Detach();

        scroller.Loaded += _onLoaded;
        scroller.Unloaded += _onUnloaded;
        if (scroller.IsLoaded) HookFocus();
    }

    private void HookFocus()
    {
        if (_detached || _focusHooked) return;
        _focusHooked = true;
        _session.Focus.Changed += _onFocusChanged;
    }

    public void Detach()
    {
        if (_detached) return;
        _detached = true;
        _scroller.Loaded -= _onLoaded;
        _scroller.Unloaded -= _onUnloaded;
        if (_focusHooked)
        {
            _focusHooked = false;
            _session.Focus.Changed -= _onFocusChanged;
        }
        _items.Clear();
    }

    public void RegisterItem(TheatreFocusId id, FrameworkElement element) => _items.Add((id, element));

    private void RevealFocused()
    {
        if (!_session.Focus.FocusMovedByKeyboard || _session.Focus.Focus is not { } focusId || _scroller.XamlRoot is null) return;
        var targetIdx = -1;
        for (var i = 0; i < _items.Count; i++)
        {
            if (Equals(_items[i].Id, focusId)) { targetIdx = i; break; }
        }
        if (targetIdx < 0) { _previousIndex = -1; return; }

        var step = _previousIndex >= 0 ? Math.Sign(targetIdx - _previousIndex) : 0;
        _previousIndex = targetIdx;
        var lookaheadIdx = Math.Clamp(targetIdx + step, 0, _items.Count - 1);

        var targetEl = _items[targetIdx].Element;
        var lookEl = _items[lookaheadIdx].Element;
        if (targetEl.XamlRoot is null || lookEl.XamlRoot is null) return;

        var viewSize = _isHorizontal
            ? (_scroller.ViewportWidth > 0 ? _scroller.ViewportWidth : _scroller.ActualWidth)
            : (_scroller.ViewportHeight > 0 ? _scroller.ViewportHeight : _scroller.ActualHeight);
        if (viewSize <= _safeStartInset + _safeEndInset + 10) return;

        try
        {
            var tp = targetEl.TransformToVisual(_scroller).TransformPoint(new Windows.Foundation.Point(0, 0));
            var lp = lookEl.TransformToVisual(_scroller).TransformPoint(new Windows.Foundation.Point(0, 0));
            var tStart = _isHorizontal ? tp.X : tp.Y;
            var tSize = _isHorizontal ? targetEl.ActualWidth : targetEl.ActualHeight;
            var lStart = _isHorizontal ? lp.X : lp.Y;
            var lSize = _isHorizontal ? lookEl.ActualWidth : lookEl.ActualHeight;
            var currentOffset = _isHorizontal ? _scroller.HorizontalOffset : _scroller.VerticalOffset;

            var next = TheatreScrollMath.ComputeLookaheadOffset(
                tStart,
                tStart + tSize,
                lStart,
                lStart + lSize,
                currentOffset,
                _safeStartInset,
                viewSize - _safeEndInset,
                step);

            if (next is { } targetOffset)
            {
                if (_isHorizontal) _scroller.ChangeView(targetOffset, null, null, disableAnimation: false);
                else _scroller.ChangeView(null, targetOffset, null, disableAnimation: false);
            }
        }
        catch { }
    }
}


