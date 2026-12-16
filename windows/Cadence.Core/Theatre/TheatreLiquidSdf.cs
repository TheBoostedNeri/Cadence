using System.Runtime.CompilerServices;

namespace Cadence.Core.Theatre;

/// <summary>
/// CPU port of <c>TheatreGlass.kt</c>'s SkSL SDF shaders (<c>dropletsEffect</c> and
/// <c>liquidGlassBarEffect</c>): capsule SDF with outward gradient, gradient-opposed smooth
/// union (<c>sminOpposed</c>) for liquid metaball necking, and top-lit specular glass rim.
/// Outputs premultiplied BGRA8 pixels.
/// </summary>
public static class TheatreLiquidSdf
{
    public readonly record struct CapsuleSample(double Distance, double GradX, double GradY);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CapsuleSample SdCapsuleWithGrad(double px, double py, in TheatreRect rect)
    {
        var hsx = rect.Width * 0.5;
        var hsy = rect.Height * 0.5;
        var rad = Math.Min(hsx, hsy);
        var dx = px - (rect.X + hsx);
        var dy = py - (rect.Y + hsy);
        var sx = dx < 0.0 ? -1.0 : 1.0;
        var sy = dy < 0.0 ? -1.0 : 1.0;
        var qx = Math.Abs(dx) - Math.Max(hsx - rad, 0.0);
        var qy = Math.Abs(dy) - Math.Max(hsy - rad, 0.0);
        var mqx = Math.Max(qx, 0.0);
        var mqy = Math.Max(qy, 0.0);
        var ext = Math.Sqrt(mqx * mqx + mqy * mqy);
        var dist = ext + Math.Min(Math.Max(qx, qy), 0.0) - rad;

        double nx, ny;
        if (ext > 0.0001)
        {
            nx = sx * (mqx / ext);
            ny = sy * (mqy / ext);
        }
        else if (qx > qy)
        {
            nx = sx;
            ny = 0.0;
        }
        else
        {
            nx = 0.0;
            ny = sy;
        }
        return new CapsuleSample(dist, nx, ny);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double SminOpposed(in CapsuleSample a, in CapsuleSample b, double smoothK)
    {
        var dot = a.GradX * b.GradX + a.GradY * b.GradY;
        var opp = Math.Clamp(0.5 - 0.5 * dot, 0.0, 1.0);
        var kEff = smoothK * opp;
        if (kEff <= 0.001) return Math.Min(a.Distance, b.Distance);
        var h = Math.Clamp(0.5 + 0.5 * (b.Distance - a.Distance) / kEff, 0.0, 1.0);
        return b.Distance + (a.Distance - b.Distance) * h - kEff * h * (1.0 - h);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double Smoothstep(double edge0, double edge1, double x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    /// <summary>
    /// Renders the dual-droplet smooth-union mask (white premultiplied BGRA8) into
    /// <paramref name="bgra"/> for a buffer of size <paramref name="strideWidth"/> x <paramref name="height"/>.
    /// Only writes pixels inside <paramref name="dirtyRegion"/>.
    /// </summary>
    public static TheatreRect RenderDroplets(
        Span<byte> bgra,
        int strideWidth,
        int height,
        TheatreRect? rectA,
        TheatreRect? rectB,
        double smoothK,
        double alphaOut,
        TheatreRect? previousDirty = null)
    {
        if (previousDirty is { IsEmpty: false } prev)
        {
            ClearRect(bgra, strideWidth, height, prev);
        }

        var hasA = rectA is { IsEmpty: false };
        var hasB = rectB is { IsEmpty: false };
        if (!hasA && !hasB) return TheatreRect.Empty;

        var a = rectA ?? TheatreRect.Empty;
        var b = rectB ?? TheatreRect.Empty;

        var bounds = hasA && hasB
            ? Union(a, b).Inflate(smoothK + 3.0)
            : (hasA ? a : b).Inflate(3.0);

        var x0 = Math.Max(0, (int)Math.Floor(bounds.Left));
        var y0 = Math.Max(0, (int)Math.Floor(bounds.Top));
        var x1 = Math.Min(strideWidth, (int)Math.Ceiling(bounds.Right));
        var y1 = Math.Min(height, (int)Math.Ceiling(bounds.Bottom));
        if (x1 <= x0 || y1 <= y0) return TheatreRect.Empty;

        for (var y = y0; y < y1; y++)
        {
            var py = y + 0.5;
            var rowBase = y * strideWidth * 4;
            for (var x = x0; x < x1; x++)
            {
                var px = x + 0.5;
                double d;
                if (hasA && hasB)
                {
                    d = SminOpposed(SdCapsuleWithGrad(px, py, a), SdCapsuleWithGrad(px, py, b), smoothK);
                }
                else
                {
                    d = SdCapsuleWithGrad(px, py, hasA ? a : b).Distance;
                }

                if (d >= 0.75) continue;
                var alpha = Smoothstep(0.65, -0.65, d) * alphaOut;
                var v = (byte)Math.Clamp(Math.Round(alpha * 255.0), 0, 255);
                var idx = rowBase + x * 4;
                bgra[idx] = v;
                bgra[idx + 1] = v;
                bgra[idx + 2] = v;
                bgra[idx + 3] = v;
            }
        }

        return new TheatreRect(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>
    /// Renders the merged liquid-glass bar (tint + continuous top-lit specular rim) joining
    /// <paramref name="rectA"/> (SectionPicker) and <paramref name="rectB"/> (flowingDrop).
    /// </summary>
    public static TheatreRect RenderLiquidGlassBar(
        Span<byte> bgra,
        int strideWidth,
        int height,
        in TheatreRect rectA,
        in TheatreRect rectB,
        double smoothK,
        double rimWidth = 1.0,
        double tintAlpha = 0.14,
        TheatreRect? previousDirty = null)
    {
        if (previousDirty is { IsEmpty: false } prev)
        {
            ClearRect(bgra, strideWidth, height, prev);
        }

        if (rectA.IsEmpty || rectB.IsEmpty) return TheatreRect.Empty;

        var bounds = Union(rectA, rectB).Inflate(smoothK + 4.0);
        var x0 = Math.Max(0, (int)Math.Floor(bounds.Left));
        var y0 = Math.Max(0, (int)Math.Floor(bounds.Top));
        var x1 = Math.Min(strideWidth, (int)Math.Ceiling(bounds.Right));
        var y1 = Math.Min(height, (int)Math.Ceiling(bounds.Bottom));
        if (x1 <= x0 || y1 <= y0) return TheatreRect.Empty;

        for (var y = y0; y < y1; y++)
        {
            var py = y + 0.5;
            var rowBase = y * strideWidth * 4;
            for (var x = x0; x < x1; x++)
            {
                var px = x + 0.5;
                var d = UnionDist(px, py, rectA, rectB, smoothK);
                if (d > 1.25) continue;

                var cov = Smoothstep(0.75, -0.75, d);
                var rimMask = Smoothstep(-rimWidth - 0.5, -0.1, d) * Smoothstep(0.75, -0.25, d);
                var gradY = (UnionDist(px, py + 1.0, rectA, rectB, smoothK) - UnionDist(px, py - 1.0, rectA, rectB, smoothK)) * 0.5;
                var topness = Math.Clamp(0.5 - 0.5 * gradY, 0.0, 1.0);
                var rimAlpha = 0.18 + (0.42 - 0.18) * (topness * topness);

                // Dark translucent glass tint + white rim highlight in premultiplied BGRA8
                var outAlpha = Math.Clamp(tintAlpha + rimMask * rimAlpha, 0.0, 1.0) * cov;
                var lum = Math.Clamp(tintAlpha * 0.85 + rimMask * rimAlpha, 0.0, 1.0) * cov;
                var rgb = (byte)Math.Clamp(Math.Round(lum * 255.0), 0, 255);
                var a = (byte)Math.Clamp(Math.Round(outAlpha * 255.0), 0, 255);

                var idx = rowBase + x * 4;
                bgra[idx] = rgb;
                bgra[idx + 1] = rgb;
                bgra[idx + 2] = rgb;
                bgra[idx + 3] = a;
            }
        }

        return new TheatreRect(x0, y0, x1 - x0, y1 - y0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double UnionDist(double px, double py, in TheatreRect a, in TheatreRect b, double smoothK) =>
        SminOpposed(SdCapsuleWithGrad(px, py, a), SdCapsuleWithGrad(px, py, b), smoothK);

    private static TheatreRect Union(in TheatreRect a, in TheatreRect b)
    {
        var left = Math.Min(a.Left, b.Left);
        var top = Math.Min(a.Top, b.Top);
        var right = Math.Max(a.Right, b.Right);
        var bottom = Math.Max(a.Bottom, b.Bottom);
        return new TheatreRect(left, top, right - left, bottom - top);
    }

    private static void ClearRect(Span<byte> bgra, int strideWidth, int height, in TheatreRect rect)
    {
        var x0 = Math.Max(0, (int)Math.Floor(rect.Left));
        var y0 = Math.Max(0, (int)Math.Floor(rect.Top));
        var x1 = Math.Min(strideWidth, (int)Math.Ceiling(rect.Right));
        var y1 = Math.Min(height, (int)Math.Ceiling(rect.Bottom));
        for (var y = y0; y < y1; y++)
        {
            bgra.Slice((y * strideWidth + x0) * 4, (x1 - x0) * 4).Clear();
        }
    }
}
