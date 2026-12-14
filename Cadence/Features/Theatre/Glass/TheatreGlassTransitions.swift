#if os(macOS)
import SwiftUI

// MARK: - Budding

/// Glass growing out of what opened it: from a speck at its source, blurred and clear, to
/// full size on a spring that overshoots a little, like a drop swelling. Leaving, it shrinks
/// back into its source.
struct TheatreGlassBud: ViewModifier {
    let scale: CGFloat
    let anchor: UnitPoint
    let offset: CGSize
    let blur: CGFloat
    let opacity: Double

    func body(content: Content) -> some View {
        content
            .scaleEffect(scale, anchor: anchor)
            .blur(radius: blur)
            .opacity(opacity)
            .offset(offset)
    }
}

extension AnyTransition {
    /// A pane centered in a space of `size`, budding from `origin` in that space, or from its
    /// own center when there's no origin.
    static func theatreBud(from origin: CGRect?, paneWidth: CGFloat, in size: CGSize) -> AnyTransition {
        let scale = origin.map { max($0.width / paneWidth, Theatre.Glass.budMinScale) } ?? Theatre.Glass.budMinScale
        let offset = origin.map { CGSize(width: $0.midX - size.width / 2, height: $0.midY - size.height / 2) } ?? .zero
        return .modifier(
            active: TheatreGlassBud(scale: min(scale, 1), anchor: .center, offset: offset, blur: Theatre.Glass.budBlur, opacity: Opacity.hidden),
            identity: TheatreGlassBud(scale: 1, anchor: .center, offset: .zero, blur: 0, opacity: Opacity.opaque)
        )
    }

    /// Budding from the side of the view at `anchor`, such as a panel from the button beside it.
    static func theatreBud(anchor: UnitPoint) -> AnyTransition {
        .modifier(
            active: TheatreGlassBud(scale: Theatre.Glass.budMinScale, anchor: anchor, offset: .zero, blur: Theatre.Glass.budBlur, opacity: Opacity.hidden),
            identity: TheatreGlassBud(scale: 1, anchor: anchor, offset: .zero, blur: 0, opacity: Opacity.opaque)
        )
    }
}

// MARK: - Sweeping

/// One crossing of the glass pane, and which way it goes: forward (a page opening, or a
/// section further along) from the trailing edge, back from the leading one.
struct TheatreSweepRun: Equatable {
    var serial = 0
    var isForward = true
}

/// A tall pane of liquid glass crossing the window as pages change. The page leaving sinks
/// behind it and the next rises in its wake. On its way the pane stretches and leans into
/// its travel, then straightens as it leaves.
struct TheatreGlassSweep: View {
    let run: TheatreSweepRun
    let size: CGSize

    private struct Phase {
        var progress: CGFloat = 0
        var opacity: Double = 0
    }

    var body: some View {
        let width = size.width * Theatre.Glass.sweepWidthFraction
        let travel = size.width / 2 + width
        let direction: CGFloat = run.isForward ? -1 : 1
        Color.clear
            .frame(width: width, height: size.height + Theatre.Glass.budBlur * 2)
            .glassEffect(.regular, in: .rect(cornerRadius: Radius.xLarge))
            .keyframeAnimator(initialValue: Phase(), trigger: run.serial) { pane, phase in
                // 0 at either edge, 1 halfway across.
                let swell = sin(phase.progress * .pi)
                pane
                    .scaleEffect(x: 1 + Theatre.Glass.sweepStretch * swell, y: 1)
                    .transformEffect(CGAffineTransform(a: 1, b: 0, c: Theatre.Glass.sweepSkew * swell * -direction, d: 1, tx: 0, ty: 0))
                    .offset(x: travel * -direction + 2 * travel * direction * phase.progress)
                    .opacity(phase.opacity)
            } keyframes: { _ in
                KeyframeTrack(\.progress) {
                    LinearKeyframe(0, duration: 0)
                    CubicKeyframe(1, duration: Theatre.Glass.sweepDuration)
                }
                KeyframeTrack(\.opacity) {
                    LinearKeyframe(Opacity.opaque, duration: Theatre.Glass.sweepFade)
                    LinearKeyframe(Opacity.opaque, duration: Theatre.Glass.sweepDuration - Theatre.Glass.sweepFade * 2)
                    LinearKeyframe(Opacity.hidden, duration: Theatre.Glass.sweepFade)
                }
            }
            .frame(width: size.width, height: size.height)
            .clipped()
            .allowsHitTesting(false)
            .accessibilityHidden(true)
    }
}
#endif
