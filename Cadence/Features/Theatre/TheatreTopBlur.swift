#if os(macOS)
import SwiftUI

/// The darkening along the window's top edge, under Theatre Mode's top bar, so the bar reads
/// over bright artwork. What scrolls up under the bar blurs itself (see `theatreEdgeBlur()`).
struct TheatreTopDim: View {
    var body: some View {
        LinearGradient(
            colors: [.black.opacity(Theatre.topBlurDim), .clear],
            startPoint: .top,
            endPoint: .bottom
        )
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

/// The strip under the top bar where content blurs away.
enum TheatreTopEdge {
    /// How clear of the blur something whose top is at `y` in the window is: 0 at the window's
    /// top edge, easing to 1 below the bar, as `edgeBlur` eases.
    static func clearance(at y: CGFloat) -> CGFloat {
        let depth = Theatre.topBarHeight - Theatre.topBlurFullDepth
        let progress = min(max((y - Theatre.topBlurFullDepth) / depth, 0), 1)
        return progress * progress * (3 - 2 * progress)
    }
}

extension View {
    /// A progressive blur for content scrolling up under Theatre Mode's top bar: the view blurs
    /// itself by where it is in the window, more and more toward the top edge, with the same
    /// kind of Metal shader as Home's artwork (`edgeBlur` in VariableBlur.metal). A shader only
    /// sees the view it's on, and on the Mac a scroll view can't take one at all, so each tile,
    /// row and heading carries its own. Below the bar it's switched off and costs nothing.
    func theatreEdgeBlur() -> some View {
        let blur = TheatreEdgeBlur(
            fullAt: Theatre.topBlurFullDepth,
            clearAt: Theatre.topBarHeight,
            radius: Theatre.topBlurRadius
        )
        return visualEffect { content, proxy in
            content.edgeBlur(blur, top: proxy.frame(in: .global).minY)
        }
    }
}

extension View {
    /// A progressive blur for a row scrolling behind what sits in its scroll view's safe area
    /// at the top and bottom, as the More menu's rows pass behind its header and hints: sharp in
    /// the open part between them, blurring and dimming more and more the further it goes
    /// behind. Like `theatreEdgeBlur()`, each row carries its own; in the open it costs nothing.
    func theatreScrollEdgeBlur() -> some View {
        let blur = TheatreBandBlur(
            clearInset: Theatre.scrollEdgeClearInset,
            reach: Theatre.scrollEdgeBlurReach,
            radius: Theatre.topBlurRadius,
            dim: Theatre.scrollEdgeDim
        )
        return visualEffect { content, proxy in
            // The scroll view's space starts at the top of its open part, below its safe area.
            content.bandBlur(
                blur,
                frame: proxy.frame(in: .scrollView),
                openHeight: proxy.bounds(of: .scrollView)?.height ?? 0
            )
        }
    }
}

private nonisolated struct TheatreBandBlur: Sendable {
    /// How far inside the open part a row starts to blur and fade, so it's mostly gone by the
    /// time it reaches the header or hints, as on iOS.
    let clearInset: CGFloat
    /// How far behind them it's gone altogether.
    let reach: CGFloat
    let radius: CGFloat
    let dim: CGFloat
}

private extension VisualEffect {
    /// Two passes of `bandBlur`, across then down. They stay on for every row within a screen of
    /// the open part, sharp ones passing straight through: switched on only near an edge, a row
    /// scrolled fast across that line would turn them on and off every few frames, and blink
    /// each time it did. Rows further away, in a long menu, are off, and switch well out of sight.
    nonisolated func bandBlur(_ blur: TheatreBandBlur, frame: CGRect, openHeight: CGFloat) -> some VisualEffect {
        func pass(direction: CGPoint, dim: CGFloat) -> Shader {
            ShaderLibrary.bandBlur(
                .float(frame.minY),
                .float(-blur.reach),
                .float(blur.clearInset),
                .float(openHeight - blur.clearInset),
                .float(openHeight + blur.reach),
                .float(blur.radius),
                .float(dim),
                .float2(direction)
            )
        }
        let isNear = openHeight > 0
            && frame.maxY > -openHeight && frame.minY < openHeight * 2
        let reach = CGSize(width: blur.radius, height: blur.radius)
        return layerEffect(pass(direction: CGPoint(x: 1, y: 0), dim: 0), maxSampleOffset: reach, isEnabled: isNear)
            .layerEffect(pass(direction: CGPoint(x: 0, y: 1), dim: blur.dim), maxSampleOffset: reach, isEnabled: isNear)
    }
}

private nonisolated struct TheatreEdgeBlur: Sendable {
    let fullAt: CGFloat
    let clearAt: CGFloat
    let radius: CGFloat
}

private extension VisualEffect {
    /// Two passes of `edgeBlur`, across then down, only while the view reaches up under the bar.
    nonisolated func edgeBlur(_ blur: TheatreEdgeBlur, top: CGFloat) -> some VisualEffect {
        func pass(direction: CGPoint) -> Shader {
            ShaderLibrary.edgeBlur(
                .float(top),
                .float(blur.fullAt),
                .float(blur.clearAt),
                .float(blur.radius),
                .float2(direction)
            )
        }
        let isUnderBar = top < blur.clearAt
        let reach = CGSize(width: blur.radius, height: blur.radius)
        return layerEffect(pass(direction: CGPoint(x: 1, y: 0)), maxSampleOffset: reach, isEnabled: isUnderBar)
            .layerEffect(pass(direction: CGPoint(x: 0, y: 1)), maxSampleOffset: reach, isEnabled: isUnderBar)
    }
}
#endif
