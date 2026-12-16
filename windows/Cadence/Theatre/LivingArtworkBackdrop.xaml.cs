using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Cadence.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Cadence.Theatre;

/// <summary>
/// Full-bleed dual-layer blurred artwork backdrop that drifts, breathes, and crossfades
/// smoothly as focus or the playing track changes. The artwork is drawn by sprites on the
/// compositor, sized to the backdrop, so the motion never waits on the UI thread and never
/// shows an edge of the picture.
/// </summary>
public sealed partial class LivingArtworkBackdrop : UserControl
{
    private const int BlurredSize = 48;
    private const double Overscan = 1.26;
    private const double WanderFraction = 0.08;
    private const double BreathAmplitude = 0.04;
    /// <summary>Every drift repeats a whole number of times in this loop, so it never jumps.</summary>
    private const double LoopSeconds = 360.0;
    /// <summary>How much the artwork moves while nothing plays.</summary>
    private const float StillAmplitude = 0.18f;
    private const float ShownOpacity = 0.9f;
    private const float FrontOpacity = 0.65f;

    private static readonly Dictionary<string, LoadedImageSurface> Cache = [];
    private static readonly Queue<string> CacheOrder = [];
    private const int MaxCacheEntries = 24;

    private CompositionPropertySet? _motion;
    private ContainerVisual? _groupA;
    private ContainerVisual? _groupB;
    private CompositionSurfaceBrush[] _brushesA = [];
    private CompositionSurfaceBrush[] _brushesB = [];
    private bool _isMoving;

    private string? _targetUrl;
    private LoadedImageSurface? _pendingSurface;
    private CancellationTokenSource? _loadCts;
    private bool _isShowingA;

    public LivingArtworkBackdrop()
    {
        InitializeComponent();
        Loaded += (_, _) => StartMotion();
        SizeChanged += (_, e) =>
        {
            _motion?.InsertScalar("w", (float)e.NewSize.Width);
            _motion?.InsertScalar("h", (float)e.NewSize.Height);
        };
        Unloaded += (_, _) => _loadCts?.Cancel();
    }

    public string? ArtworkUrl
    {
        get => _targetUrl;
        set
        {
            if (_targetUrl == value) return;
            _targetUrl = value;
            _ = LoadAndCrossfadeAsync(value);
        }
    }

    /// <summary>The artwork drifts while music plays and all but settles while it doesn't.</summary>
    public bool IsMoving
    {
        get => _isMoving;
        set
        {
            if (_isMoving == value) return;
            _isMoving = value;
            if (_motion is null) return;
            var compositor = _motion.Compositor;
            var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f));
            var amplitude = compositor.CreateScalarKeyFrameAnimation();
            amplitude.Duration = TimeSpan.FromSeconds(1.6);
            amplitude.InsertKeyFrame(1f, value ? 1f : StillAmplitude, ease);
            _motion.StartAnimation("amp", amplitude);
        }
    }

    /// <summary>
    /// Builds the two artwork pairs and drifts and breathes them on the compositor. The back
    /// sprite and the mirrored front sprite wander on different paths, which reads as slowly
    /// moving colour rather than a sliding picture.
    /// </summary>
    private void StartMotion()
    {
        if (_motion is not null) return;
        var compositor = ElementCompositionPreview.GetElementVisual(this).Compositor;
        _motion = compositor.CreatePropertySet();
        _motion.InsertScalar("w", (float)Math.Max(1, ActualWidth));
        _motion.InsertScalar("h", (float)Math.Max(1, ActualHeight));
        _motion.InsertScalar("amp", _isMoving ? 1f : StillAmplitude);
        _motion.InsertScalar("p", 0f);

        var phase = compositor.CreateScalarKeyFrameAnimation();
        phase.Duration = TimeSpan.FromSeconds(LoopSeconds);
        phase.IterationBehavior = AnimationIterationBehavior.Forever;
        phase.InsertKeyFrame(0f, 0f);
        phase.InsertKeyFrame(1f, (float)(2 * Math.PI), compositor.CreateLinearEasingFunction());
        _motion.StartAnimation("p", phase);

        var root = compositor.CreateContainerVisual();
        Bind(root, "Size", "Vector2(m.w, m.h)");
        root.Clip = compositor.CreateInsetClip();
        (_groupA, _brushesA) = CreatePair(compositor);
        (_groupB, _brushesB) = CreatePair(compositor);
        root.Children.InsertAtTop(_groupA);
        root.Children.InsertAtTop(_groupB);
        ElementCompositionPreview.SetElementChildVisual(ArtHost, root);

        if (_pendingSurface is { } surface)
        {
            _pendingSurface = null;
            CrossfadeTo(surface);
        }
    }

    private (ContainerVisual Group, CompositionSurfaceBrush[] Brushes) CreatePair(Compositor compositor)
    {
        var group = compositor.CreateContainerVisual();
        group.Opacity = 0f;
        Bind(group, "Size", "Vector2(m.w, m.h)");

        // p turns once in six minutes: 9 turns is a 40 s wander, 40 turns a 9 s breath.
        var breath = $"{F(Overscan)} * (1 + Sin(m.p * 40) * {F(BreathAmplitude)} * m.amp)";
        var wander = F(WanderFraction);
        var back = CreateSprite(compositor, 1f,
            $"Vector3({breath}, {breath}, 1)",
            $"Vector3(Cos(m.p * 9) * m.w * {wander} * m.amp, Sin(m.p * 6) * m.h * {wander} * m.amp, 0)");
        var front = CreateSprite(compositor, FrontOpacity,
            $"Vector3(-({breath}), {breath}, 1)",
            $"Vector3(-Sin(m.p * 8) * m.w * {wander} * m.amp, Cos(m.p * 10) * m.h * {wander} * m.amp, 0)");
        group.Children.InsertAtTop(back.Sprite);
        group.Children.InsertAtTop(front.Sprite);
        return (group, [back.Brush, front.Brush]);
    }

    private (SpriteVisual Sprite, CompositionSurfaceBrush Brush) CreateSprite(Compositor compositor, float opacity, string scale, string offset)
    {
        var brush = compositor.CreateSurfaceBrush();
        brush.Stretch = CompositionStretch.UniformToFill;
        brush.BitmapInterpolationMode = CompositionBitmapInterpolationMode.Linear;
        var sprite = compositor.CreateSpriteVisual();
        sprite.Brush = brush;
        sprite.Opacity = opacity;
        Bind(sprite, "Size", "Vector2(m.w, m.h)");
        Bind(sprite, "CenterPoint", "Vector3(m.w * 0.5, m.h * 0.5, 0)");
        Bind(sprite, "Scale", scale);
        Bind(sprite, "Offset", offset);
        return (sprite, brush);
    }

    private void Bind(CompositionObject target, string property, string expression)
    {
        var animation = target.Compositor.CreateExpressionAnimation(expression);
        animation.SetReferenceParameter("m", _motion!);
        target.StartAnimation(property, animation);
    }

    private static string F(double value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private async Task LoadAndCrossfadeAsync(string? url)
    {
        _loadCts?.Cancel();
        if (string.IsNullOrWhiteSpace(url))
        {
            FadeOutBoth();
            return;
        }

        if (Cache.TryGetValue(url, out var cached))
        {
            CrossfadeTo(cached);
            return;
        }

        var cts = _loadCts = new CancellationTokenSource();
        try
        {
            var bytes = await FetchImageBytesAsync(url, cts.Token);
            if (cts.IsCancellationRequested || bytes is null) return;
            var pixels = await DecodeAndBlurAsync(bytes, cts.Token);
            if (cts.IsCancellationRequested || pixels is null) return;

            var surface = TheatreGlassEffects.LoadSurfaceFromBgra(pixels, BlurredSize, BlurredSize);
            Cache[url] = surface;
            CacheOrder.Enqueue(url);
            while (CacheOrder.Count > MaxCacheEntries)
            {
                Cache.Remove(CacheOrder.Dequeue());
            }

            CrossfadeTo(surface);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
    }

    private static async Task<byte[]?> FetchImageBytesAsync(string url, CancellationToken cancellation)
    {
        if (AppServices.Downloads.IsEnabled && AppServices.Downloads.ArtworkFile(url) is { } localPath && File.Exists(localPath))
        {
            return await File.ReadAllBytesAsync(localPath, cancellation);
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        return await AppServices.Http.GetByteArrayAsync(uri, cancellation);
    }

    /// <summary>Decodes the artwork to a small, heavily blurred, opaque BGRA picture.</summary>
    private static async Task<byte[]?> DecodeAndBlurAsync(byte[] bytes, CancellationToken cancellation)
    {
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(bytes.AsBuffer()).AsTask(cancellation);
        stream.Seek(0);

        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellation);
        var transform = new BitmapTransform
        {
            ScaledWidth = BlurredSize,
            ScaledHeight = BlurredSize,
            InterpolationMode = BitmapInterpolationMode.Linear,
        };
        var pixelData = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Ignore,
            transform,
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.DoNotColorManage).AsTask(cancellation);

        var pixels = pixelData.DetachPixelData();
        await Task.Run(() =>
        {
            BoxBlur(pixels, BlurredSize, BlurredSize, radius: 5, passes: 3);
            for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        }, cancellation);
        return pixels;
    }

    private static void BoxBlur(byte[] pixels, int width, int height, int radius, int passes)
    {
        var temp = new byte[pixels.Length];
        for (var pass = 0; pass < passes; pass++)
        {
            for (var y = 0; y < height; y++)
            {
                var rowOffset = y * width * 4;
                for (var x = 0; x < width; x++)
                {
                    int b = 0, g = 0, r = 0, count = 0;
                    var x0 = Math.Max(0, x - radius);
                    var x1 = Math.Min(width - 1, x + radius);
                    for (var sx = x0; sx <= x1; sx++)
                    {
                        var idx = rowOffset + sx * 4;
                        b += pixels[idx];
                        g += pixels[idx + 1];
                        r += pixels[idx + 2];
                        count++;
                    }
                    var outIdx = rowOffset + x * 4;
                    temp[outIdx] = (byte)(b / count);
                    temp[outIdx + 1] = (byte)(g / count);
                    temp[outIdx + 2] = (byte)(r / count);
                }
            }
            for (var x = 0; x < width; x++)
            {
                for (var y = 0; y < height; y++)
                {
                    int b = 0, g = 0, r = 0, count = 0;
                    var y0 = Math.Max(0, y - radius);
                    var y1 = Math.Min(height - 1, y + radius);
                    for (var sy = y0; sy <= y1; sy++)
                    {
                        var idx = (sy * width + x) * 4;
                        b += temp[idx];
                        g += temp[idx + 1];
                        r += temp[idx + 2];
                        count++;
                    }
                    var outIdx = (y * width + x) * 4;
                    pixels[outIdx] = (byte)(b / count);
                    pixels[outIdx + 1] = (byte)(g / count);
                    pixels[outIdx + 2] = (byte)(r / count);
                }
            }
        }
    }

    private void CrossfadeTo(LoadedImageSurface surface)
    {
        if (_groupA is null || _groupB is null)
        {
            _pendingSurface = surface;
            return;
        }
        var incoming = _isShowingA ? _groupB : _groupA;
        var outgoing = _isShowingA ? _groupA : _groupB;
        foreach (var brush in _isShowingA ? _brushesB : _brushesA) brush.Surface = surface;
        _isShowingA = !_isShowingA;

        FadeGroup(incoming, ShownOpacity, 800);
        FadeGroup(outgoing, 0f, 800);
    }

    private void FadeOutBoth()
    {
        _pendingSurface = null;
        if (_groupA is not null) FadeGroup(_groupA, 0f, 600);
        if (_groupB is not null) FadeGroup(_groupB, 0f, 600);
    }

    private static void FadeGroup(Visual group, float to, int durationMs)
    {
        var compositor = group.Compositor;
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(durationMs);
        fade.InsertKeyFrame(1f, to, compositor.CreateCubicBezierEasingFunction(new Vector2(0.65f, 0f), new Vector2(0.35f, 1f)));
        group.StartAnimation("Opacity", fade);
    }
}
