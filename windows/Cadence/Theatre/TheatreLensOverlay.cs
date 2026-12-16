using System.Diagnostics;
using Cadence.Core.Theatre;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Cadence.Theatre;

public enum TheatreLensMaterial { Glass, Sheen }

/// <summary>
/// Spring-physics focus lens overlay driven by <see cref="TheatreLensMotion"/> at display
/// refresh rate while moving, with velocity stretch, lit rim, and press ripple.
/// </summary>
public sealed class TheatreLensOverlay : Canvas
{
    private readonly TheatreLensMotion _motion;
    private readonly TheatreLensMaterial _material;
    private readonly Border _pill;
    private readonly Grid _glassBackdropHost = new() { IsHitTestVisible = false };
    private readonly LinearGradientBrush _rimBrush;
    private readonly ScaleTransform _stretch = new();
    private readonly Border _ripple;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TheatreGlassEffects.DynamicLiquidGlassVisual? _liquidGlass;
    private bool _liquidGlassAttempted;
    private double _lastSeconds;
    private bool _isRenderingHooked;
    private TheatreLensTarget? _pendingTarget;

    public bool FadesUnderTopBar { get; set; }
    public UIElement? TopBarReferenceRoot { get; set; }

    public TheatreLensOverlay(TheatreLensMaterial material)
    {
        _material = material;
        _motion = material == TheatreLensMaterial.Glass
            ? TheatreLensMotion.TopBarDroplet()
            : TheatreLensMotion.PageOverlay();
        IsHitTestVisible = false;

        _rimBrush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0.25, 0.07),
            EndPoint = new Windows.Foundation.Point(0.75, 0.93),
            GradientStops =
            {
                new GradientStop { Color = TheatreTokens.White(material == TheatreLensMaterial.Glass ? (byte)155 : (byte)110), Offset = 0.0 },
                new GradientStop { Color = TheatreTokens.White(material == TheatreLensMaterial.Glass ? (byte)45 : (byte)28), Offset = 0.45 },
                new GradientStop { Color = TheatreTokens.White(material == TheatreLensMaterial.Glass ? (byte)65 : (byte)36), Offset = 1.0 },
            },
        };

        _pill = new Border
        {
            BorderThickness = new Thickness(material == TheatreLensMaterial.Glass ? 1.25 : 1.0),
            Background = material == TheatreLensMaterial.Glass
                ? TheatreTokens.GlassRimBrush(0.18, 0.08)
                : TheatreTokens.GlassSurfaceBrush(0.16),
            BorderBrush = _rimBrush,
            Child = _glassBackdropHost,
            RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
            RenderTransform = _stretch,
            Visibility = Visibility.Collapsed,
        };

        _ripple = new Border
        {
            BorderThickness = new Thickness(1.5),
            BorderBrush = new SolidColorBrush(TheatreTokens.White(105)),
            Background = new SolidColorBrush(Colors.Transparent),
            Visibility = Visibility.Collapsed,
        };

        Children.Add(_pill);
        Children.Add(_ripple);

        Loaded += (_, _) => EnsureLiquidGlass();
        Unloaded += (_, _) =>
        {
            UnhookRendering();
            _liquidGlass?.Dispose();
            _liquidGlass = null;
            _liquidGlassAttempted = false;
        };
    }

    private void EnsureLiquidGlass()
    {
        if (_liquidGlassAttempted || XamlRoot is null) return;
        _liquidGlassAttempted = true;
        _liquidGlass = _material == TheatreLensMaterial.Glass
            ? TheatreGlassEffects.DynamicLiquidGlassVisual.Attach(_glassBackdropHost, blurSigma: 2.8f, saturation: 1.58f)
            : TheatreGlassEffects.DynamicLiquidGlassVisual.Attach(_glassBackdropHost, blurSigma: 5.5f, saturation: 1.38f);
    }

    public bool IsHidden
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (value)
            {
                _pill.Visibility = Visibility.Collapsed;
                _ripple.Visibility = Visibility.Collapsed;
                _motion.SetTarget(null);
                UnhookRendering();
            }
            else if (_pendingTarget is not null)
            {
                SetTarget(_pendingTarget);
            }
        }
    }

    public void SetTarget(TheatreLensTarget? target, bool condenses = true)
    {
        _pendingTarget = target;
        if (IsHidden || target is null)
        {
            _motion.SetTarget(null);
            _pill.Visibility = Visibility.Collapsed;
            _ripple.Visibility = Visibility.Collapsed;
            UnhookRendering();
            return;
        }

        _motion.SetTarget(target, condenses);
        RenderPose();
        if (_motion.IsActive) HookRendering();
    }

    public void TriggerPress(int serial)
    {
        if (IsHidden) return;
        _motion.TriggerPress(serial);
        RenderPose();
        if (_motion.IsActive) HookRendering();
    }

    private void HookRendering()
    {
        if (_isRenderingHooked) return;
        _isRenderingHooked = true;
        _lastSeconds = _clock.Elapsed.TotalSeconds;
        CompositionTarget.Rendering += OnRendering;
    }

    private void UnhookRendering()
    {
        if (!_isRenderingHooked) return;
        _isRenderingHooked = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, object e)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = now - _lastSeconds;
        _lastSeconds = now;
        var scale = XamlRoot?.RasterizationScale ?? 1.0;

        _motion.Advance(dt, scale);
        RenderPose();

        if (!_motion.IsActive) UnhookRendering();
    }

    private void RenderPose()
    {
        if (IsHidden || !_motion.HasTarget || _motion.CurrentRect.IsEmpty)
        {
            _pill.Visibility = Visibility.Collapsed;
            _ripple.Visibility = Visibility.Collapsed;
            return;
        }

        var r = _motion.CurrentRect;
        var clearance = 1.0;
        if (FadesUnderTopBar && XamlRoot is not null)
        {
            var rootY = r.Y;
            if (TopBarReferenceRoot is { XamlRoot: not null } root && !ReferenceEquals(root, this))
            {
                try
                {
                    rootY = TransformToVisual(root).TransformPoint(new Windows.Foundation.Point(0, r.Y)).Y;
                }
                catch { }
            }
            clearance = TheatreScrollMath.TopBarClearance(rootY, TheatreTokens.TopBlurFullDepth, TheatreTokens.TopBarHeight);
        }
        if (clearance <= 0.005)
        {
            _pill.Visibility = Visibility.Collapsed;
            _ripple.Visibility = Visibility.Collapsed;
            return;
        }

        var radius = Math.Min(_motion.CurrentRadius, r.MinDimension * 0.5);
        EnsureLiquidGlass();
        _liquidGlass?.Update(r.Width, r.Height, radius, 1.0);

        if (_material == TheatreLensMaterial.Glass)
        {
            var speedFactor = Math.Clamp(_motion.Speed / 400.0, 0.0, 1.0);
            var dirX = speedFactor > 0.05 ? _motion.VelocityDirX * speedFactor + (-0.5) * (1.0 - speedFactor) : -0.5;
            var dirY = speedFactor > 0.05 ? _motion.VelocityDirY * speedFactor + (-0.86) * (1.0 - speedFactor) : -0.86;
            _rimBrush.StartPoint = new Windows.Foundation.Point(0.5 + dirX * 0.5, 0.5 + dirY * 0.5);
            _rimBrush.EndPoint = new Windows.Foundation.Point(0.5 - dirX * 0.5, 0.5 - dirY * 0.5);
        }

        _pill.Visibility = Visibility.Visible;
        _pill.Opacity = clearance;
        _pill.Width = r.Width;
        _pill.Height = r.Height;
        _pill.CornerRadius = new CornerRadius(radius);
        SetLeft(_pill, r.X);
        SetTop(_pill, r.Y);
        _stretch.ScaleX = _motion.StretchX;
        _stretch.ScaleY = _motion.StretchY;

        var rp = _motion.RippleProgress;
        if (rp < 1.0)
        {
            var expand = 1.0 + 0.14 * rp;
            var rw = r.Width * expand;
            var rh = r.Height * expand;
            _ripple.Visibility = Visibility.Visible;
            _ripple.Width = rw;
            _ripple.Height = rh;
            _ripple.CornerRadius = new CornerRadius(Math.Min(radius * expand, Math.Min(rw, rh) * 0.5));
            _ripple.Opacity = 0.35 * (1.0 - rp) * clearance;
            SetLeft(_ripple, r.CenterX - rw * 0.5);
            SetTop(_ripple, r.CenterY - rh * 0.5);
        }
        else
        {
            _ripple.Visibility = Visibility.Collapsed;
        }
    }
}
