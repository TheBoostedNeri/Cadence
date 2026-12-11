import SwiftUI

/// The artwork's colors, blurred and deepened, slowly moving like Apple Music's background: two
/// copies of the artwork turn against each other and the front one wanders, so the colors drift
/// and blend, and the whole background breathes. It moves only while `isMoving` (Now Playing
/// passes whether music plays), and holds still where it is otherwise, picking up from there;
/// with Reduce Motion it stays still.
struct LivingArtworkBackdrop: View {
    let url: URL?
    var isMoving: Bool = true

    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled
    /// Moving time the background has gone through before the current stretch of moving.
    @State private var elapsedBeforeResume: TimeInterval = 0
    /// When the current stretch of moving started; nil while still.
    @State private var resumedAt: Date?

    private var isAnimating: Bool { isMoving && !isReduceMotionEnabled }

    var body: some View {
        TimelineView(.animation(minimumInterval: LivingBackdrop.frameInterval, paused: !isAnimating)) { context in
            layers(at: elapsed(at: context.date))
        }
        .onAppear { if isAnimating { resumedAt = .now } }
        .onChange(of: isAnimating) { _, isAnimating in
            if isAnimating {
                resumedAt = .now
            } else {
                elapsedBeforeResume = elapsed(at: .now)
                resumedAt = nil
            }
        }
    }

    private func elapsed(at date: Date) -> TimeInterval {
        elapsedBeforeResume + (resumedAt.map { date.timeIntervalSince($0) } ?? 0)
    }

    private func layers(at time: TimeInterval) -> some View {
        let breath = 1 + LivingBackdrop.breath * (1 - cos(phase(time, LivingBackdrop.breathPeriod))) / 2
        let wander = phase(time, LivingBackdrop.wanderPeriod)
        return GeometryReader { proxy in
            let size = proxy.size
            let side = max(size.width, size.height) * LivingBackdrop.baseScale
            ZStack {
                artwork
                    .frame(width: side, height: side)
                    .rotationEffect(.radians(phase(time, LivingBackdrop.backTurn)))
                artwork
                    .frame(width: side, height: side)
                    .scaleEffect(x: -1, y: 1)
                    .rotationEffect(.radians(-phase(time, LivingBackdrop.frontTurn)))
                    .offset(
                        x: size.width * LivingBackdrop.wander * cos(wander),
                        y: size.height * LivingBackdrop.wander * sin(2 * wander)
                    )
                    .opacity(LivingBackdrop.frontOpacity)
            }
            .frame(width: size.width, height: size.height)
            .scaleEffect(breath)
        }
        .blur(radius: BlurRadius.backdrop, opaque: true)
        .saturation(ColorAdjustment.backdropSaturation)
    }

    private var artwork: some View {
        ArtworkView(url: url, cornerRadius: Radius.none)
    }

    /// Where `time` is in a cycle `period` seconds long, as an angle.
    private func phase(_ time: TimeInterval, _ period: TimeInterval) -> Double {
        time.truncatingRemainder(dividingBy: period) / period * 2 * .pi
    }
}
