#include <metal_stdlib>
#include <SwiftUI/SwiftUI_Metal.h>
using namespace metal;

/// How many samples each side of a pixel one pass takes. More is smoother and slower.
constant int kTapsPerSide = 16;

/// One pass of a Gaussian blur whose radius grows down the view, for a progressive blur.
/// Run it twice, across then down (`direction` (1, 0), then (0, 1)): the two passes together
/// make a full blur in far fewer samples than one two-dimensional pass.
///
/// - `size`: the view's size.
/// - `start`, `end`: where the blur begins and reaches `maxRadius`, as fractions of the height.
/// - `saturationBoost`: extra saturation at full blur (0 for none), rising with the blur, so the
///   blurred part reads as a wash of the artwork's colors. Only the second pass should pass it.
[[ stitchable ]] half4 variableBlur(
    float2 position,
    SwiftUI::Layer layer,
    float2 size,
    float start,
    float end,
    float maxRadius,
    float2 direction,
    float saturationBoost
) {
    float progress = smoothstep(start, end, position.y / max(size.y, 1.0));
    float radius = maxRadius * progress;
    if (radius < 0.5) {
        return layer.sample(position);
    }

    half4 total = half4(0.0);
    float weightTotal = 0.0;
    for (int i = -kTapsPerSide; i <= kTapsPerSide; i++) {
        float t = float(i) / float(kTapsPerSide);
        // Weights fall to about 2% at the edge of the radius.
        float weight = exp(-4.0 * t * t);
        // Clamped to the view, so the edges don't fade toward transparent.
        float2 samplePosition = clamp(position + direction * (t * radius), float2(0.5), size - 0.5);
        total += layer.sample(samplePosition) * half(weight);
        weightTotal += weight;
    }
    half4 color = total / half(weightTotal);

    if (saturationBoost > 0.0) {
        half luminance = dot(color.rgb, half3(0.2126, 0.7152, 0.0722));
        half amount = half(1.0 + saturationBoost * progress);
        color.rgb = clamp(mix(half3(luminance), color.rgb, amount), half3(0.0), half3(color.a));
    }
    return color;
}
