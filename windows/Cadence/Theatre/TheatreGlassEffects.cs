using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics.Effects;
using Windows.Storage.Streams;
using WinRT;

namespace Cadence.Theatre;

#region Direct2D Effect COM Interop (d2d1effects.h / windows.graphics.effects.interop.h)

internal enum GraphicsEffectPropertyMapping
{
    Unknown = 0,
    Direct = 1,
}

[GeneratedComInterface]
[Guid("af86e2e0-b12d-4c6a-9c5a-d7aa65101e90")]
internal partial interface IInspectableCom
{
    [PreserveSig] int GetIids(out uint iidCount, out nint iids);
    [PreserveSig] int GetRuntimeClassName(out nint className);
    [PreserveSig] int GetTrustLevel(out int trustLevel);
}

[GeneratedComInterface]
[Guid("2d8f9ddc-4339-4eb9-9216-f9deb75658a2")]
internal partial interface IGraphicsEffectSourceCom
{
    [PreserveSig] int GetIids(out uint iidCount, out nint iids);
    [PreserveSig] int GetRuntimeClassName(out nint className);
    [PreserveSig] int GetTrustLevel(out int trustLevel);
}

[GeneratedComInterface]
[Guid("cb51c0ce-8fe6-4636-b202-861faa07d8f3")]
internal partial interface IGraphicsEffectCom
{
    [PreserveSig] int GetIids(out uint iidCount, out nint iids);
    [PreserveSig] int GetRuntimeClassName(out nint className);
    [PreserveSig] int GetTrustLevel(out int trustLevel);
    [PreserveSig] int GetName(out nint name);
    [PreserveSig] int SetName(nint name);
}

[GeneratedComInterface]
[Guid("2fc57384-a068-44d7-a331-30982fcf7177")]
internal partial interface IGraphicsEffectD2D1InteropCom
{
    [PreserveSig] int GetEffectId(out Guid id);
    [PreserveSig] int GetNamedPropertyMapping([MarshalAs(UnmanagedType.LPWStr)] string name, out uint index, out GraphicsEffectPropertyMapping mapping);
    [PreserveSig] int GetPropertyCount(out uint count);
    [PreserveSig] int GetProperty(uint index, out nint value);
    [PreserveSig] int GetSource(uint index, out nint source);
    [PreserveSig] int GetSourceCount(out uint count);
}

[GeneratedComClass]
internal abstract partial class D2DEffectNode : IInspectableCom, IGraphicsEffectCom, IGraphicsEffectSourceCom, IGraphicsEffectD2D1InteropCom
{
    private static readonly StrategyBasedComWrappers ComBridge = new();
    private static readonly Guid IidInspectable = new("af86e2e0-b12d-4c6a-9c5a-d7aa65101e90");
    private static readonly Guid IidGraphicsEffect = new("cb51c0ce-8fe6-4636-b202-861faa07d8f3");
    private static readonly Guid IidGraphicsEffectSource = new("2d8f9ddc-4339-4eb9-9216-f9deb75658a2");
    private static readonly Guid IidGraphicsEffectD2D1Interop = new("2fc57384-a068-44d7-a331-30982fcf7177");
    private static readonly Guid IidPropertyValue = new("4bd682dd-7554-40e9-9a9b-82654ede7e62");

    public string Name { get; set; } = "";

    protected abstract Guid EffectId { get; }
    protected virtual IReadOnlyList<IGraphicsEffectSource> EffectSources => [];
    protected virtual int PropertyCount => 0;
    protected virtual object GetPropertyValue(uint index) => throw new ArgumentOutOfRangeException(nameof(index));
    protected virtual (uint Index, GraphicsEffectPropertyMapping Mapping) MapProperty(string name) =>
        (0, GraphicsEffectPropertyMapping.Unknown);

    public IGraphicsEffect ToWinRtEffect()
    {
        var abi = ComBridge.GetOrCreateComInterfaceForObject(this, CreateComInterfaceFlags.None);
        try
        {
            return MarshalInterface<IGraphicsEffect>.FromAbi(abi);
        }
        finally
        {
            Marshal.Release(abi);
        }
    }

    private nint ToSourceAbi()
    {
        var unk = ComBridge.GetOrCreateComInterfaceForObject(this, CreateComInterfaceFlags.None);
        var iid = IidGraphicsEffectSource;
        Marshal.QueryInterface(unk, in iid, out var srcPtr);
        Marshal.Release(unk);
        return srcPtr;
    }

    int IInspectableCom.GetIids(out uint iidCount, out nint iids) => GetIidsImpl(out iidCount, out iids);
    int IGraphicsEffectSourceCom.GetIids(out uint iidCount, out nint iids) => GetIidsImpl(out iidCount, out iids);
    int IGraphicsEffectCom.GetIids(out uint iidCount, out nint iids) => GetIidsImpl(out iidCount, out iids);

    private static int GetIidsImpl(out uint iidCount, out nint iids)
    {
        iidCount = 4;
        iids = Marshal.AllocCoTaskMem(4 * 16);
        Span<Guid> span;
        unsafe
        {
            span = new Span<Guid>((void*)iids, 4);
        }
        span[0] = IidInspectable;
        span[1] = IidGraphicsEffect;
        span[2] = IidGraphicsEffectSource;
        span[3] = IidGraphicsEffectD2D1Interop;
        return 0;
    }

    int IInspectableCom.GetRuntimeClassName(out nint className) => CreateHString("Cadence.Theatre.D2DEffectNode", out className);
    int IGraphicsEffectSourceCom.GetRuntimeClassName(out nint className) => CreateHString("Cadence.Theatre.D2DEffectNode", out className);
    int IGraphicsEffectCom.GetRuntimeClassName(out nint className) => CreateHString("Cadence.Theatre.D2DEffectNode", out className);

    int IInspectableCom.GetTrustLevel(out int trustLevel) { trustLevel = 0; return 0; }
    int IGraphicsEffectSourceCom.GetTrustLevel(out int trustLevel) { trustLevel = 0; return 0; }
    int IGraphicsEffectCom.GetTrustLevel(out int trustLevel) { trustLevel = 0; return 0; }

    int IGraphicsEffectCom.GetName(out nint name) => CreateHString(Name, out name);

    int IGraphicsEffectCom.SetName(nint name)
    {
        Name = ReadHString(name);
        return 0;
    }

    int IGraphicsEffectD2D1InteropCom.GetEffectId(out Guid id)
    {
        id = EffectId;
        return 0;
    }

    int IGraphicsEffectD2D1InteropCom.GetNamedPropertyMapping(string name, out uint index, out GraphicsEffectPropertyMapping mapping)
    {
        (index, mapping) = MapProperty(name);
        return mapping == GraphicsEffectPropertyMapping.Unknown ? unchecked((int)0x80070057) : 0;
    }

    int IGraphicsEffectD2D1InteropCom.GetPropertyCount(out uint count)
    {
        count = (uint)PropertyCount;
        return 0;
    }

    int IGraphicsEffectD2D1InteropCom.GetProperty(uint index, out nint value)
    {
        var boxed = GetPropertyValue(index);
        var insp = MarshalInspectable<object>.FromManaged(boxed);
        var iid = IidPropertyValue;
        var hr = Marshal.QueryInterface(insp, in iid, out value);
        Marshal.Release(insp);
        return hr;
    }

    int IGraphicsEffectD2D1InteropCom.GetSourceCount(out uint count)
    {
        count = (uint)EffectSources.Count;
        return 0;
    }

    int IGraphicsEffectD2D1InteropCom.GetSource(uint index, out nint source)
    {
        var src = EffectSources[(int)index];
        source = src is D2DEffectNode node
            ? node.ToSourceAbi()
            : MarshalInterface<IGraphicsEffectSource>.FromManaged(src);
        return 0;
    }

    private static int CreateHString(string value, out nint hstring) =>
        WindowsCreateString(value, (uint)value.Length, out hstring);

    private static string ReadHString(nint hstring)
    {
        if (hstring == 0) return "";
        var ptr = WindowsGetStringRawBuffer(hstring, out var len);
        return ptr == 0 || len == 0 ? "" : Marshal.PtrToStringUni(ptr, (int)len) ?? "";
    }

    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string sourceString, uint length, out nint hstring);

    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll")]
    private static extern nint WindowsGetStringRawBuffer(nint hstring, out uint length);
}

[GeneratedComClass]
internal sealed partial class D2DGaussianBlurEffect : D2DEffectNode
{
    private static readonly Guid Clsid = new("1feb6d69-2fe6-4ac9-8c58-1d7f93e7a6a5");

    public required IGraphicsEffectSource Source { get; init; }
    public float BlurAmount { get; set; } = 12f;

    protected override Guid EffectId => Clsid;
    protected override IReadOnlyList<IGraphicsEffectSource> EffectSources => [Source];
    protected override int PropertyCount => 3;

    protected override object GetPropertyValue(uint index) => index switch
    {
        0 => Windows.Foundation.PropertyValue.CreateSingle(BlurAmount),
        1 => Windows.Foundation.PropertyValue.CreateUInt32(1), // D2D1_GAUSSIANBLUR_OPTIMIZATION_BALANCED
        2 => Windows.Foundation.PropertyValue.CreateUInt32(1), // D2D1_BORDER_MODE_HARD
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    protected override (uint Index, GraphicsEffectPropertyMapping Mapping) MapProperty(string name) => name switch
    {
        nameof(BlurAmount) or "StandardDeviation" => (0, GraphicsEffectPropertyMapping.Direct),
        _ => base.MapProperty(name),
    };
}

[GeneratedComClass]
internal sealed partial class D2DSaturationEffect : D2DEffectNode
{
    private static readonly Guid Clsid = new("5cb2d9cf-327d-459f-a0ce-40c0b2086bf7");

    public required IGraphicsEffectSource Source { get; init; }
    public float Saturation { get; set; } = 1.45f;

    protected override Guid EffectId => Clsid;
    protected override IReadOnlyList<IGraphicsEffectSource> EffectSources => [Source];
    protected override int PropertyCount => 1;

    protected override object GetPropertyValue(uint index) => index switch
    {
        0 => Windows.Foundation.PropertyValue.CreateSingle(Saturation),
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    protected override (uint Index, GraphicsEffectPropertyMapping Mapping) MapProperty(string name) => name switch
    {
        nameof(Saturation) => (0, GraphicsEffectPropertyMapping.Direct),
        _ => base.MapProperty(name),
    };
}

#endregion

/// <summary>
/// GPU-accelerated DirectComposition progressive blur and frosted liquid-glass surfaces
/// for Theatre Mode, backed by Direct2D GaussianBlur and Saturation effects.
/// </summary>
internal static class TheatreGlassEffects
{
    private static readonly Dictionary<string, LoadedImageSurface> CachedSurfaces = [];

    /// <summary>
    /// Creates a saturated and/or Gaussian-blurred backdrop brush sampling live underlying visuals
    /// at display refresh rate on the DirectComposition GPU thread.
    /// </summary>
    public static CompositionBrush? TryCreateGlassBackdropBrush(
        Compositor compositor,
        float blurSigma,
        float saturation = 1f)
    {
        try
        {
            var backdrop = compositor.CreateBackdropBrush();
            IGraphicsEffectSource source = new CompositionEffectSourceParameter("Backdrop");
            D2DEffectNode? rootEffect = null;

            if (Math.Abs(saturation - 1f) > 0.01f)
            {
                var sat = new D2DSaturationEffect
                {
                    Name = "Sat",
                    Source = source,
                    Saturation = saturation,
                };
                rootEffect = sat;
                source = sat.ToWinRtEffect();
            }

            if (blurSigma > 0.25f)
            {
                rootEffect = new D2DGaussianBlurEffect
                {
                    Name = "Blur",
                    Source = source,
                    BlurAmount = blurSigma,
                };
            }

            if (rootEffect is null) return backdrop;

            using var factory = compositor.CreateEffectFactory(rootEffect.ToWinRtEffect());
            var brush = factory.CreateBrush();
            brush.SetSourceParameter("Backdrop", backdrop);
            return brush;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Attaches a 4-tier GPU progressive blur (<c>theatreTopBlur</c>) to a stationary overlay strip
    /// under the top bar: neutral-saturation optical blur ramping seamlessly from sharp to deep frost.
    /// </summary>
    public static void AttachTopProgressiveBlur(FrameworkElement host)
    {
        var hostVisual = ElementCompositionPreview.GetElementVisual(host);
        var compositor = hostVisual.Compositor;

        var container = compositor.CreateContainerVisual();
        container.RelativeSizeAdjustment = new System.Numerics.Vector2(1f, 1f);

        // Keep saturation at 1.0 so there is zero color-temperature seam where blur tapers to 0
        (float Sigma, double ClearStop)[] tiers =
        [
            (1.8f, 1.00),
            (4.2f, 0.78),
            (8.0f, 0.56),
            (13.0f, 0.36),
        ];

        for (var i = 0; i < tiers.Length; i++)
        {
            var tier = tiers[i];
            var blurBrush = TryCreateGlassBackdropBrush(compositor, tier.Sigma, saturation: 1f);
            if (blurBrush is null) continue;

            var mask = compositor.CreateMaskBrush();
            mask.Source = blurBrush;
            mask.Mask = CreateVerticalAlphaMaskBrush(
                compositor,
                $"top-tier-{i}-{tier.ClearStop:0.00}",
                y =>
                {
                    var t = Math.Clamp((tier.ClearStop - y) / tier.ClearStop, 0.0, 1.0);
                    return Smoothstep(t);
                });

            var sprite = compositor.CreateSpriteVisual();
            sprite.RelativeSizeAdjustment = new System.Numerics.Vector2(1f, 1f);
            sprite.Brush = mask;
            container.Children.InsertAtTop(sprite);
        }

        ElementCompositionPreview.SetElementChildVisual(host, container);
        host.Unloaded += (_, _) =>
        {
            ElementCompositionPreview.SetElementChildVisual(host, null);
            container.Dispose();
        };
    }

    /// <summary>
    /// Attaches smooth top + bottom progressive blur edge bands (<c>theatreScrollEdgeBlur</c>) over a stationary viewport.
    /// When <paramref name="scroller"/> is supplied, top/bottom bands fade in only when content actually overflows in that direction.
    /// </summary>
    public static void AttachBandProgressiveBlur(
        FrameworkElement host,
        ScrollViewer? scroller = null,
        double topReachPx = 36.0,
        double bottomReachPx = 36.0,
        float maxSigma = 7.0f)
    {
        var hostVisual = ElementCompositionPreview.GetElementVisual(host);
        var compositor = hostVisual.Compositor;

        var topVisual = CreateEdgeBlurBandVisual(compositor, maxSigma, fromTop: true, (float)topReachPx);
        var bottomVisual = CreateEdgeBlurBandVisual(compositor, maxSigma, fromTop: false, (float)bottomReachPx);
        if (topVisual is null && bottomVisual is null) return;

        var container = compositor.CreateContainerVisual();
        if (topVisual is not null) container.Children.InsertAtTop(topVisual);
        if (bottomVisual is not null) container.Children.InsertAtTop(bottomVisual);

        void SyncState()
        {
            var w = (float)(host.ActualWidth > 0 ? host.ActualWidth : 0);
            var h = (float)(host.ActualHeight > 0 ? host.ActualHeight : 0);
            if (topVisual is not null)
            {
                topVisual.Size = new System.Numerics.Vector2(w, Math.Min((float)topReachPx, h * 0.5f));
                topVisual.Offset = System.Numerics.Vector3.Zero;
                if (scroller is not null)
                {
                    topVisual.Opacity = (float)Math.Clamp(scroller.VerticalOffset / Math.Max(8.0, topReachPx), 0.0, 1.0);
                }
            }
            if (bottomVisual is not null)
            {
                var bh = Math.Min((float)bottomReachPx, h * 0.5f);
                bottomVisual.Size = new System.Numerics.Vector2(w, bh);
                bottomVisual.Offset = new System.Numerics.Vector3(0f, Math.Max(0f, h - bh), 0f);
                if (scroller is not null)
                {
                    var remaining = Math.Max(0.0, scroller.ScrollableHeight - scroller.VerticalOffset);
                    bottomVisual.Opacity = (float)Math.Clamp(remaining / Math.Max(8.0, bottomReachPx), 0.0, 1.0);
                }
            }
        }

        host.SizeChanged += (_, _) => SyncState();
        host.Loaded += (_, _) => SyncState();
        if (scroller is not null)
        {
            scroller.ViewChanged += (_, _) => SyncState();
            scroller.SizeChanged += (_, _) => SyncState();
        }
        SyncState();

        ElementCompositionPreview.SetElementChildVisual(host, container);
        host.Unloaded += (_, _) =>
        {
            ElementCompositionPreview.SetElementChildVisual(host, null);
            container.Dispose();
        };
    }

    private static SpriteVisual? CreateEdgeBlurBandVisual(Compositor compositor, float sigma, bool fromTop, float height)
    {
        var blurBrush = TryCreateGlassBackdropBrush(compositor, sigma, saturation: 1f);
        if (blurBrush is null) return null;

        var mask = compositor.CreateMaskBrush();
        mask.Source = blurBrush;
        mask.Mask = CreateVerticalAlphaMaskBrush(
            compositor,
            fromTop ? "band-top" : "band-bottom",
            y =>
            {
                var t = fromTop ? 1.0 - y : y;
                return Smoothstep(t);
            });

        var sprite = compositor.CreateSpriteVisual();
        sprite.Size = new System.Numerics.Vector2(400f, height);
        sprite.Brush = mask;
        return sprite;
    }

    /// <summary>
    /// Attaches a saturated frosted glass compositor backdrop to a backdrop host element clipped cleanly
    /// to <paramref name="cornerRadius"/>.
    /// </summary>
    public static void AttachFrostedGlass(
        FrameworkElement backdropHost,
        double cornerRadius,
        float blurSigma = 11f,
        float saturation = 1.50f)
    {
        var visual = ElementCompositionPreview.GetElementVisual(backdropHost);
        var compositor = visual.Compositor;

        var glassBrush = TryCreateGlassBackdropBrush(compositor, blurSigma, saturation);
        if (glassBrush is null) return;

        var rectGeo = compositor.CreateRoundedRectangleGeometry();
        var clip = compositor.CreateGeometricClip(rectGeo);
        var sprite = compositor.CreateSpriteVisual();
        sprite.Brush = glassBrush;
        sprite.Clip = clip;

        void SyncGeometry()
        {
            var w = (float)backdropHost.ActualWidth;
            var h = (float)backdropHost.ActualHeight;
            if (w <= 0 || h <= 0) return;
            var r = (float)Math.Min(cornerRadius, Math.Min(w, h) * 0.5);
            sprite.Size = new System.Numerics.Vector2(w, h);
            rectGeo.Size = new System.Numerics.Vector2(w, h);
            rectGeo.CornerRadius = new System.Numerics.Vector2(r, r);
        }

        backdropHost.SizeChanged += (_, _) => SyncGeometry();
        backdropHost.Loaded += (_, _) => SyncGeometry();
        SyncGeometry();

        ElementCompositionPreview.SetElementChildVisual(backdropHost, sprite);
        backdropHost.Unloaded += (_, _) =>
        {
            ElementCompositionPreview.SetElementChildVisual(backdropHost, null);
            sprite.Dispose();
        };
    }

    /// <summary>
    /// Reusable dynamic liquid-glass capsule visual whose size and corner radius track per frame
    /// (used by <see cref="TheatreLensOverlay"/>).
    /// </summary>
    internal sealed class DynamicLiquidGlassVisual : IDisposable
    {
        private readonly SpriteVisual _sprite;
        private readonly CompositionRoundedRectangleGeometry _geometry;
        private readonly CompositionGeometricClip _clip;

        private DynamicLiquidGlassVisual(SpriteVisual sprite, CompositionRoundedRectangleGeometry geometry, CompositionGeometricClip clip)
        {
            _sprite = sprite;
            _geometry = geometry;
            _clip = clip;
        }

        public static DynamicLiquidGlassVisual? Attach(
            FrameworkElement host,
            float blurSigma,
            float saturation)
        {
            var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
            var brush = TryCreateGlassBackdropBrush(compositor, blurSigma, saturation);
            if (brush is null) return null;

            var geo = compositor.CreateRoundedRectangleGeometry();
            var clip = compositor.CreateGeometricClip(geo);
            var sprite = compositor.CreateSpriteVisual();
            sprite.Brush = brush;
            sprite.Clip = clip;

            ElementCompositionPreview.SetElementChildVisual(host, sprite);
            return new DynamicLiquidGlassVisual(sprite, geo, clip);
        }

        public void Update(double width, double height, double cornerRadius, double opacity = 1.0)
        {
            var w = (float)Math.Max(0.0, width);
            var h = (float)Math.Max(0.0, height);
            var r = (float)Math.Clamp(cornerRadius, 0.0, Math.Min(w, h) * 0.5);
            _sprite.Size = new System.Numerics.Vector2(w, h);
            _geometry.Size = new System.Numerics.Vector2(w, h);
            _geometry.CornerRadius = new System.Numerics.Vector2(r, r);
            _sprite.Opacity = (float)Math.Clamp(opacity, 0.0, 1.0);
        }

        public void Dispose()
        {
            _clip.Dispose();
            _geometry.Dispose();
            _sprite.Dispose();
        }
    }

    #region Procedural Alpha Gradient Surface (Bmp -> LoadedImageSurface -> CompositionSurfaceBrush)

    private static CompositionSurfaceBrush CreateVerticalAlphaMaskBrush(
        Compositor compositor,
        string cacheKey,
        Func<double, double> alphaAtNormalizedY)
    {
        if (!CachedSurfaces.TryGetValue(cacheKey, out var surface))
        {
            const int w = 2;
            const int h = 256;
            var bgra = new byte[w * h * 4];
            for (var y = 0; y < h; y++)
            {
                var ny = y / (double)(h - 1);
                var a = (byte)Math.Clamp(Math.Round(alphaAtNormalizedY(ny) * 255.0), 0, 255);
                for (var x = 0; x < w; x++)
                {
                    var idx = (y * w + x) * 4;
                    bgra[idx + 0] = a;
                    bgra[idx + 1] = a;
                    bgra[idx + 2] = a;
                    bgra[idx + 3] = a;
                }
            }
            surface = LoadSurfaceFromBgra(bgra, w, h);
            CachedSurfaces[cacheKey] = surface;
        }

        var brush = compositor.CreateSurfaceBrush(surface);
        brush.Stretch = CompositionStretch.Fill;
        return brush;
    }

    internal static LoadedImageSurface LoadSurfaceFromBgra(byte[] topDownBgra, int width, int height)
    {
        const int headerSize = 54;
        var totalSize = headerSize + topDownBgra.Length;
        var bmp = new byte[totalSize];

        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2, 4), totalSize);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10, 4), headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22, 4), -height);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(28, 2), 32);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(30, 4), 0);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(34, 4), topDownBgra.Length);

        System.Buffer.BlockCopy(topDownBgra, 0, bmp, headerSize, topDownBgra.Length);

        var stream = new InMemoryRandomAccessStream();
        using var writer = new DataWriter(stream.GetOutputStreamAt(0));
        writer.WriteBytes(bmp);
        writer.StoreAsync().AsTask().GetAwaiter().GetResult();
        writer.FlushAsync().AsTask().GetAwaiter().GetResult();
        writer.DetachStream();
        stream.Seek(0);

        var surface = LoadedImageSurface.StartLoadFromStream(stream);
        surface.LoadCompleted += (_, _) => stream.Dispose();
        return surface;
    }

    private static double Smoothstep(double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    #endregion
}
