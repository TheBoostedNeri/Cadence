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
