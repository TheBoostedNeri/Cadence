namespace Cadence.Core.Theatre;

/// <summary>Viewport-space rectangle for Theatre lens and feather animations.</summary>
public readonly record struct TheatreRect(double X, double Y, double Width, double Height)
{
    public static readonly TheatreRect Empty = new(0, 0, 0, 0);

    public bool IsEmpty => Width <= 0 || Height <= 0;
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + Width * 0.5;
    public double CenterY => Y + Height * 0.5;
    public double MinDimension => Math.Min(Width, Height);

    public TheatreRect Inflate(double amount) =>
        new(X - amount, Y - amount, Math.Max(0, Width + amount * 2), Math.Max(0, Height + amount * 2));

    public TheatreRect Translate(double dx, double dy) =>
        new(X + dx, Y + dy, Width, Height);

    public bool Overlaps(TheatreRect other) =>
        !IsEmpty && !other.IsEmpty && Right > other.Left && Left < other.Right && Bottom > other.Top && Top < other.Bottom;
}

public sealed record TheatreLensTarget(object Id, TheatreRect Rect, double CornerRadius);

/// <summary>A damped harmonic oscillator stepped at fixed 1/240s substeps.</summary>
public sealed class DampedSpring(
    double response,
    double dampingRatio,
    double restThreshold = 0.25,
    double restSpeedThreshold = 2.0)
{
    public double Response { get; set; } = response;
    public double DampingRatio { get; set; } = dampingRatio;
    public double Value { get; private set; }
    public double Velocity { get; set; }
    public double Target { get; set; }

    public bool IsSettled =>
        Math.Abs(Target - Value) < restThreshold && Math.Abs(Velocity) < restSpeedThreshold;

    public static DampedSpring Focus(double restThreshold = 0.25, double restSpeedThreshold = 1.5) => new(0.35, 0.72, restThreshold, restSpeedThreshold);
    public static DampedSpring Slide(double restThreshold = 0.25, double restSpeedThreshold = 1.5) => new(0.35, 0.80, restThreshold, restSpeedThreshold);
    public static DampedSpring Expand(double restThreshold = 0.25, double restSpeedThreshold = 1.5) => new(0.50, 0.92, restThreshold, restSpeedThreshold);
    public static DampedSpring Split(double restThreshold = 0.25, double restSpeedThreshold = 1.5) => new(0.55, 0.76, restThreshold, restSpeedThreshold);
    public static DampedSpring BounceOut(double restThreshold = 0.15, double restSpeedThreshold = 1.0) => new(0.40, 1.00, restThreshold, restSpeedThreshold);
    public static DampedSpring Bounce(double restThreshold = 0.15, double restSpeedThreshold = 1.0) => new(0.50, 0.55, restThreshold, restSpeedThreshold);
    public static DampedSpring Enter(double restThreshold = 0.001, double restSpeedThreshold = 0.01) => new(0.70, 0.88, restThreshold, restSpeedThreshold);
    public static DampedSpring ScreenChange(double restThreshold = 0.001, double restSpeedThreshold = 0.01) => new(0.60, 0.86, restThreshold, restSpeedThreshold);
    public static DampedSpring HeroChange(double restThreshold = 0.15, double restSpeedThreshold = 1.5) => new(0.45, 0.90, restThreshold, restSpeedThreshold);
    public static DampedSpring Bud(double restThreshold = 0.001, double restSpeedThreshold = 0.01) => new(0.50, 0.76, restThreshold, restSpeedThreshold);
    public static DampedSpring ScrollTrailBucket(int bucket)
    {
        var b = Math.Clamp(bucket, 0, 11);
        var stiffness = 620.0 - b * 34.0;
        return new(2.0 * Math.PI / Math.Sqrt(stiffness), 0.90, 0.15, 1.5);
    }

    public void Snap(double to)
    {
        Value = to;
        Target = to;
        Velocity = 0;
    }

    public void Step(double dt)
    {
        var omega = 2.0 * Math.PI / Response;
        var stiffness = omega * omega;
        var damping = 2.0 * DampingRatio * omega;
        var accel = stiffness * (Target - Value) - damping * Velocity;
        Velocity += accel * dt;
        Value += Velocity * dt;
    }
}

/// <summary>
/// Drives Theatre Mode's gliding focus lens with 6 independent damped springs (x, y, width,
/// height, radius, pulse), velocity stretch, and press ripple. Ported from TheatreGlass.kt.
/// </summary>
public sealed class TheatreLensMotion(
    double response = 0.42,
    double geometryDamping = 0.68,
    double condenseScale = 0.82,
    double condenseDamping = 0.42,
    double maxStretch = 0.22)
{
    private readonly DampedSpring _x = new(response, geometryDamping, 0.25, 2.0);
    private readonly DampedSpring _y = new(response, geometryDamping, 0.25, 2.0);
    private readonly DampedSpring _width = new(response, geometryDamping, 0.25, 2.0);
    private readonly DampedSpring _height = new(response, geometryDamping, 0.25, 2.0);
    private readonly DampedSpring _radius = new(response, geometryDamping, 0.25, 2.0);
    private readonly DampedSpring _pulse = new(0.36, condenseDamping, 0.001, 0.01);

    private object? _currentTargetId;
    private int _lastPressSerial;
    private double _rippleElapsed = 1.0;

    public static TheatreLensMotion PageOverlay() => new(
        response: 0.36,
        geometryDamping: 0.78,
        condenseScale: 0.92,
        condenseDamping: 0.78,
        maxStretch: 0.08);

    public static TheatreLensMotion TopBarDroplet() => new(
        response: 0.34,
        geometryDamping: 0.74,
        condenseScale: 0.86,
        condenseDamping: 0.56,
        maxStretch: 0.16);

    public bool HasTarget { get; private set; }
    public bool IsActive { get; private set; }
    public TheatreRect CurrentRect { get; private set; } = TheatreRect.Empty;
    public double CurrentRadius { get; private set; }
    public double StretchX { get; private set; } = 1.0;
    public double StretchY { get; private set; } = 1.0;
    public double VelocityDirX { get; private set; }
    public double VelocityDirY { get; private set; }
    public double Speed { get; private set; }
    public double RippleProgress { get; private set; } = 1.0;

    public void SetTarget(TheatreLensTarget? target, bool condenses = true)
    {
        if (target is null)
        {
            HasTarget = false;
            _currentTargetId = null;
            RefreshActive();
            return;
        }

        var wasEmpty = !HasTarget;
        var sameTarget = Equals(target.Id, _currentTargetId);
        HasTarget = true;
        _currentTargetId = target.Id;
        var r = target.Rect;
        var isSettled = _x.IsSettled && _y.IsSettled && _width.IsSettled && _height.IsSettled && _radius.IsSettled;

        if (wasEmpty)
        {
            _x.Snap(r.CenterX);
            _y.Snap(r.CenterY);
            _width.Snap(r.Width);
            _height.Snap(r.Height);
            _radius.Snap(target.CornerRadius);
            _pulse.DampingRatio = condenseDamping;
            if (condenses)
            {
                _pulse.Snap(condenseScale);
                _pulse.Target = 1.0;
            }
            else
            {
                _pulse.Snap(1.0);
            }
            SyncPose();
        }
        else if (sameTarget && isSettled)
        {
            _x.Snap(r.CenterX);
            _y.Snap(r.CenterY);
            _width.Snap(r.Width);
            _height.Snap(r.Height);
            _radius.Snap(target.CornerRadius);
            SyncPose();
        }
        else
        {
            _x.Target = r.CenterX;
            _y.Target = r.CenterY;
            _width.Target = r.Width;
            _height.Target = r.Height;
            _radius.Target = target.CornerRadius;
            if (!sameTarget)
            {
                _pulse.DampingRatio = condenseDamping;
                _pulse.Target = 1.0;
            }
        }
        RefreshActive();
    }

    public void TriggerPress(int serial)
    {
        if (serial <= _lastPressSerial) return;
        _lastPressSerial = serial;
        _pulse.DampingRatio = 0.42;
        _pulse.Velocity -= 1.1;
        if (HasTarget)
        {
            _rippleElapsed = 0.0;
            RippleProgress = 0.0;
        }
        RefreshActive();
    }

    public void Advance(double dtSeconds, double density = 1.0)
    {
        var clamped = Math.Clamp(dtSeconds, 0.0, 1.0 / 30.0);
        const double subStep = 1.0 / 240.0;
        var remaining = clamped;
        while (remaining > 1e-6)
        {
            var step = Math.Min(remaining, subStep);
            _x.Step(step);
            _y.Step(step);
            _width.Step(step);
            _height.Step(step);
            _radius.Step(step);
            _pulse.Step(step);
            remaining -= step;
        }

        var safeDensity = Math.Max(1.0, density);
        var invDensity = 1.0 / safeDensity;
        var vx = _x.Velocity * invDensity;
        var vy = _y.Velocity * invDensity;
        var speedVal = Math.Sqrt(vx * vx + vy * vy);
        Speed = speedVal * safeDensity;
        if (speedVal > 1.0)
        {
            VelocityDirX = vx / speedVal;
            VelocityDirY = vy / speedVal;
            var sx = Math.Min(Math.Abs(vx) * 0.00012, maxStretch);
            var sy = Math.Min(Math.Abs(vy) * 0.00012, maxStretch);
            StretchX = 1.0 + sx - sy * 0.5;
            StretchY = 1.0 + sy - sx * 0.5;
        }
        else
        {
            StretchX = 1.0;
            StretchY = 1.0;
        }

        SyncPose();

        if (_rippleElapsed < 0.55)
        {
            _rippleElapsed += clamped;
            RippleProgress = Math.Clamp(_rippleElapsed / 0.55, 0.0, 1.0);
        }
        RefreshActive();
    }

    private void RefreshActive()
    {
        IsActive = HasTarget && (
            !_x.IsSettled || !_y.IsSettled || !_width.IsSettled || !_height.IsSettled ||
            !_radius.IsSettled || !_pulse.IsSettled || RippleProgress < 1.0);
    }

    private void SyncPose()
    {
        var scale = Math.Max(0.5, _pulse.Value);
        var w = Math.Max(0.0, _width.Value * scale);
        var h = Math.Max(0.0, _height.Value * scale);
        CurrentRect = new TheatreRect(_x.Value - w * 0.5, _y.Value - h * 0.5, w, h);
        CurrentRadius = Math.Max(0.0, _radius.Value);
    }
}

/// <summary>Diagonal wave turn computation for turnstile page transitions.</summary>
public static class TheatreFeatherOrder
{
    public static IReadOnlyList<(int Index, int WaveStep)> ComputeDiagonalTurns(
        IReadOnlyList<TheatreRect> frames,
        bool isArriving,
        double rowTolerance = 12.0)
    {
        if (frames.Count == 0) return [];
        var indexed = frames.Select((f, i) => (Index: i, Frame: f)).OrderBy(e => e.Frame.Top).ToList();
        var rows = new List<List<(int Index, TheatreRect Frame)>>();
        foreach (var entry in indexed)
        {
            if (rows.Count > 0 && Math.Abs(entry.Frame.Top - rows[^1][0].Frame.Top) <= rowTolerance)
            {
                rows[^1].Add(entry);
            }
            else
            {
                rows.Add([entry]);
            }
        }
        if (!isArriving) rows.Reverse();

        var result = new List<(int Index, int WaveStep)>(frames.Count);
        for (var r = 0; r < rows.Count; r++)
        {
            rows[r].Sort((a, b) => a.Frame.Left.CompareTo(b.Frame.Left));
            for (var c = 0; c < rows[r].Count; c++)
            {
                result.Add((rows[r][c].Index, r + c));
            }
        }
        return result;
    }
}

/// <summary>
/// Port of <c>TheatreScrollTrailController</c> from <c>TheatreGlass.kt</c>: captures scroll deltas
/// and settles 12 stiffness-staggered distance buckets back to zero via <see cref="DampedSpring"/>.
/// </summary>
public sealed class TheatreScrollTrailModel
{
    public const int BucketCount = 12;
    private readonly DampedSpring[] _buckets = Enumerable.Range(0, BucketCount).Select(DampedSpring.ScrollTrailBucket).ToArray();

    public bool IsActive { get; private set; }

    public void OnScrollDelta(double delta)
    {
        var abs = Math.Abs(delta);
        if (abs < 0.5 || abs > 240.0) return;

        for (var i = 0; i < BucketCount; i++)
        {
            var next = Math.Clamp(_buckets[i].Value - delta * 0.45, -64.0, 64.0);
            var vel = _buckets[i].Velocity;
            _buckets[i].Snap(next);
            _buckets[i].Target = 0.0;
            _buckets[i].Velocity = vel;
        }
        IsActive = true;
    }

    public bool Advance(double dtSeconds)
    {
        if (!IsActive) return false;
        var clamped = Math.Clamp(dtSeconds, 0.0, 1.0 / 30.0);
        const double subStep = 1.0 / 240.0;
        var anyActive = false;

        for (var i = 0; i < BucketCount; i++)
        {
            var b = _buckets[i];
            var remaining = clamped;
            while (remaining > 1e-6)
            {
                var step = Math.Min(remaining, subStep);
                b.Step(step);
                remaining -= step;
            }
            if (!b.IsSettled) anyActive = true;
            else b.Snap(0.0);
        }

        IsActive = anyActive;
        return anyActive;
    }

    public double OffsetForBucket(int bucket) => _buckets[Math.Clamp(bucket, 0, BucketCount - 1)].Value;
}

/// <summary>
/// Pure math matching Theatre Mode's scroll effects in <c>TheatreGlass.kt</c> and <c>TheatrePages.kt</c>:
/// top-bar smoothstep clearance, band edge fades, 20-step quantized hero parallax fade/drift,
/// and lookahead safe-area scroll reveal offsets.
/// </summary>
public static class TheatreScrollMath
{
    public static double Smoothstep(double edge0, double edge1, double x)
    {
        if (edge1 <= edge0) return x >= edge1 ? 1.0 : 0.0;
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    public static double TopBarClearance(double y, double fullDepth = 16.0, double topBarHeight = 96.0) =>
        Smoothstep(fullDepth, topBarHeight, y);

    public static double BandEdgeClearance(
        double itemCenterY,
        double viewportHeight,
        double topInset = 0.0,
        double bottomInset = 0.0,
        double reach = 36.0)
    {
        if (viewportHeight <= 0 || reach <= 0) return 1.0;
        var topFactor = Smoothstep(topInset, topInset + reach, itemCenterY);
        var bottomFactor = 1.0 - Smoothstep(viewportHeight - bottomInset - reach, viewportHeight - bottomInset, itemCenterY);
        return Math.Clamp(Math.Min(topFactor, bottomFactor), 0.0, 1.0);
    }

    public static (double Alpha, double DriftY) ComputeHeroScrollState(
        double scrollOffset,
        double heroHeight,
        double fadeFraction = 0.50,
        int steps = 20,
        double driftFraction = 0.40)
    {
        var fadeDistance = Math.Max(1.0, heroHeight * fadeFraction);
        var raw = Math.Clamp(scrollOffset / fadeDistance, 0.0, 1.0);
        var quantized = Math.Round(raw * steps) / steps;
        return (1.0 - quantized, -quantized * heroHeight * driftFraction);
    }

    public static double? ComputeLookaheadOffset(
        double targetStart,
        double targetEnd,
        double lookaheadStart,
        double lookaheadEnd,
        double currentOffset,
        double safeStart,
        double safeEnd,
        int direction)
    {
        bool InsideSafe(double start, double end) => start >= safeStart && end <= safeEnd;
        if (InsideSafe(targetStart, targetEnd) && InsideSafe(lookaheadStart, lookaheadEnd)) return null;

        double delta = 0.0;
        if (direction >= 0 && lookaheadEnd > safeEnd)
        {
            delta = lookaheadEnd - safeEnd;
        }
        else if (direction <= 0 && lookaheadStart < safeStart)
        {
            delta = lookaheadStart - safeStart;
        }
        else if (targetStart < safeStart)
        {
            delta = targetStart - safeStart;
        }
        else if (targetEnd > safeEnd)
        {
            delta = targetEnd - safeEnd;
        }

        if (Math.Abs(delta) < 0.5) return null;
        return Math.Max(0.0, currentOffset + delta);
    }
}
