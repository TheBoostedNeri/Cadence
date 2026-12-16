using System.Runtime.InteropServices.WindowsRuntime;
using Cadence.Core.Theatre;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace Cadence.Theatre;

/// <summary>
/// 3-slot top bar layout matching Kotlin <c>TheatreTopBar</c>: Leading at start, Trailing at end,
/// and Middle centered/clamped with smooth <c>slideSpring</c> interpolation when chip state changes.
/// </summary>
public sealed class TheatreTopBarPanel : Panel
{
    private const double SlotSpacing = 16.0;

    private readonly DampedSpring _middleXSpring = DampedSpring.Slide(0.25, 1.0);
    private bool _hasMiddleX;
    private double _targetMiddleX;
    private bool _isSliding;

    public double CurrentMiddleX => _hasMiddleX ? _middleXSpring.Value : _targetMiddleX;

    public bool IsSliding
    {
        get => _isSliding;
        set
        {
            if (_isSliding == value) return;
            _isSliding = value;
            if (!value && _hasMiddleX)
            {
                _middleXSpring.Snap(_targetMiddleX);
                InvalidateArrange();
            }
        }
    }

    public bool StepSpring(double dt)
    {
        if (!_isSliding || !_hasMiddleX) return false;
        _middleXSpring.Target = _targetMiddleX;
        _middleXSpring.Step(dt);
        InvalidateArrange();
        return !_middleXSpring.IsSettled;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count < 3) return base.MeasureOverride(availableSize);
        var maxW = double.IsInfinity(availableSize.Width) ? 1280 : availableSize.Width;
        var maxH = double.IsInfinity(availableSize.Height) ? 96 : availableSize.Height;
        var loose = new Size(maxW, maxH);

        var leading = Children[0];
        var middle = Children[1];
        var trailing = Children[2];

        leading.Measure(loose);
        middle.Measure(loose);
        var trailingMaxW = Math.Max(0, maxW - leading.DesiredSize.Width - middle.DesiredSize.Width - SlotSpacing * 2);
        trailing.Measure(new Size(trailingMaxW, maxH));

        var height = Math.Max(leading.DesiredSize.Height, Math.Max(middle.DesiredSize.Height, trailing.DesiredSize.Height));
        return new Size(maxW, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count < 3) return base.ArrangeOverride(finalSize);
        var maxW = finalSize.Width;
        var height = finalSize.Height;

        var leading = Children[0];
        var middle = Children[1];
        var trailing = Children[2];

        var lowest = leading.DesiredSize.Width + SlotSpacing;
        var highest = maxW - trailing.DesiredSize.Width - SlotSpacing - middle.DesiredSize.Width;
        var centered = (maxW - middle.DesiredSize.Width) * 0.5;
        _targetMiddleX = highest >= lowest ? Math.Clamp(centered, lowest, highest) : lowest;

        if (!_hasMiddleX)
        {
            _hasMiddleX = true;
            _middleXSpring.Snap(_targetMiddleX);
        }
        else if (_isSliding)
        {
            _middleXSpring.Target = _targetMiddleX;
        }
        else
        {
            _middleXSpring.Snap(_targetMiddleX);
        }

        var placedMiddleX = _isSliding ? _middleXSpring.Value : _targetMiddleX;

        leading.Arrange(new Rect(0, (height - leading.DesiredSize.Height) * 0.5, leading.DesiredSize.Width, leading.DesiredSize.Height));
        trailing.Arrange(new Rect(Math.Max(0, maxW - trailing.DesiredSize.Width), (height - trailing.DesiredSize.Height) * 0.5, trailing.DesiredSize.Width, trailing.DesiredSize.Height));
        middle.Arrange(new Rect(placedMiddleX, (height - middle.DesiredSize.Height) * 0.5, middle.DesiredSize.Width, middle.DesiredSize.Height));

        return finalSize;
    }
}

/// <summary>
/// Renders <see cref="TheatreLiquidSdf"/> masks and merged liquid-glass bars into a pooled
/// <see cref="WriteableBitmap"/> inside a WinUI <see cref="Image"/>.
/// </summary>
internal sealed class TheatreSdfImageHost
{
    private WriteableBitmap? _bitmap;
    private byte[] _pixels = [];
    private int _width;
    private int _height;
    private TheatreRect _dirty = TheatreRect.Empty;

    public Image Element { get; } = new()
    {
        Stretch = Stretch.Fill,
        IsHitTestVisible = false,
    };

    private bool EnsureBuffer(int width, int height)
    {
        if (width <= 0 || height <= 0) return false;
        if (_bitmap is not null && _width == width && _height == height) return true;
        _width = width;
        _height = height;
        _pixels = new byte[width * height * 4];
        _bitmap = new WriteableBitmap(width, height);
        Element.Source = _bitmap;
        _dirty = TheatreRect.Empty;
        return true;
    }

    public void RenderDroplets(int width, int height, TheatreRect? rectA, TheatreRect? rectB, double smoothK, double alphaOut)
    {
        if (!EnsureBuffer(width, height)) return;
        _dirty = TheatreLiquidSdf.RenderDroplets(_pixels, _width, _height, rectA, rectB, smoothK, alphaOut, _dirty);
        Flush();
    }

    public void RenderLiquidGlassBar(int width, int height, in TheatreRect rectA, in TheatreRect rectB, double smoothK, double rimWidth = 1.0, double tintAlpha = 0.14)
    {
        if (!EnsureBuffer(width, height)) return;
        _dirty = TheatreLiquidSdf.RenderLiquidGlassBar(_pixels, _width, _height, rectA, rectB, smoothK, rimWidth, tintAlpha, _dirty);
        Flush();
    }

    public void Clear()
    {
        if (_dirty.IsEmpty || _bitmap is null) return;
        Array.Clear(_pixels);
        _dirty = TheatreRect.Empty;
        Flush();
    }

    private void Flush()
    {
        if (_bitmap is null) return;
        using var stream = _bitmap.PixelBuffer.AsStream();
        stream.Write(_pixels, 0, _pixels.Length);
        _bitmap.Invalidate();
    }
}

/// <summary>Expanding capsule stroke ripple fired on landing/splitting.</summary>
internal sealed class CapsuleRippleEffect
{
    private readonly Storyboard _sb;
    private readonly DoubleAnimation _scaleX;
    private readonly DoubleAnimation _scaleY;
    private readonly DoubleAnimation _opacity;

    public Border Element { get; }

    public CapsuleRippleEffect()
    {
        var scale = new ScaleTransform();
        Element = new Border
        {
            BorderThickness = new Thickness(1.5),
            BorderBrush = new SolidColorBrush(Colors.White),
            Background = new SolidColorBrush(Colors.Transparent),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = scale,
            Opacity = 0,
            IsHitTestVisible = false,
        };

        var dur = TimeSpan.FromMilliseconds(550);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        _scaleX = new DoubleAnimation { From = 1.0, To = 1.12, Duration = dur, EasingFunction = ease };
        _scaleY = new DoubleAnimation { From = 1.0, To = 1.12, Duration = dur, EasingFunction = ease };
        _opacity = new DoubleAnimation { From = 0.30, To = 0.0, Duration = dur, EasingFunction = ease };

        Storyboard.SetTarget(_scaleX, scale);
        Storyboard.SetTargetProperty(_scaleX, "ScaleX");
        Storyboard.SetTarget(_scaleY, scale);
        Storyboard.SetTargetProperty(_scaleY, "ScaleY");
        Storyboard.SetTarget(_opacity, Element);
        Storyboard.SetTargetProperty(_opacity, "Opacity");

        _sb = new Storyboard();
        _sb.Children.Add(_scaleX);
        _sb.Children.Add(_scaleY);
        _sb.Children.Add(_opacity);
    }

    public void Trigger(double width, double height)
    {
        if (width <= 0 || height <= 0) return;
        Element.CornerRadius = new CornerRadius(Math.Min(width, height) * 0.5);
        _sb.Stop();
        _sb.Begin();
    }
}
