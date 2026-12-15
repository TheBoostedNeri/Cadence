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

// MARK: - Feathering

/// One page's or menu's items flying in, or out, one after the other, as on Windows Phone.
/// Each item in view puts itself in the queue as it appears (or as its page leaves); once
/// they've all laid out, the run sorts them and sends each on its way a step after the last:
/// arriving top to bottom, leaving bottom to top, and along each row from the leading edge.
/// They all swing on one hinge, the page's leading edge, so the further an item is from it
/// the wider its arc. Items out of view take no turn: they're simply there, or gone.
@MainActor
final class TheatreFeatherRun {
    enum Kind {
        case arriving
        case leaving
    }

    struct Entry {
        let place: TheatreFeatherPlace
        let index: Int?
        let go: (_ delay: Double?, _ hingeX: CGFloat?) -> Void
    }

    let kind: Kind
    /// Forward, items travel right to left; back, left to right.
    let isForward: Bool
    /// When the first may go.
    private(set) var start: Date
    /// The page, in the window's space: what's in view, and its leading edge the hinge. Nil
    /// for each item to swing on its own leading edge, with every item in view.
    let bounds: CGRect?
    private var queue: [Entry] = []
    private var isFlushing = false

    init(_ kind: Kind, isForward: Bool = true, after delay: Double = 0, bounds: CGRect? = nil) {
        self.kind = kind
        self.isForward = isForward
        self.start = Date.now.addingTimeInterval(delay)
        self.bounds = bounds
    }

    /// How many of the page's spinners and placeholders are showing, standing in for what's
    /// still loading.
    private var loadingCount = 0

    /// Whether an item appearing now is part of the run, rather than scrolled into view later:
    /// it's arriving with the page, or coming in in place of something that was loading.
    var isFresh: Bool {
        loadingCount > 0 || Date.now.timeIntervalSince(start) < Theatre.featherWindow
    }

    /// Something on the page is loading, a spinner or placeholders in its place.
    func beginLoading() {
        loadingCount += 1
    }

    /// What was loading has come in: what appears now arrives as the page did, rather than
    /// just showing as though it had been scrolled into view.
    func endLoading() {
        loadingCount = max(loadingCount - 1, 0)
        start = .now
    }

    func enqueue(_ place: TheatreFeatherPlace, index: Int?, go: @escaping (Double?, CGFloat?) -> Void) {
        queue.append(Entry(place: place, index: index, go: go))
        guard !isFlushing else { return }
        isFlushing = true
        // Once everything that's appearing has, and has been laid out.
        Task { @MainActor in self.flush() }
    }

    private func flush() {
        let entries = queue
        queue = []
        isFlushing = false
        var inView: [Entry] = []
        for entry in entries {
            if let bounds, let frame = entry.place.frame, !frame.intersects(bounds) {
                entry.go(nil, nil)
            } else {
                inView.append(entry)
            }
        }
        let isArriving = kind == .arriving
        let step = isArriving ? Theatre.featherInStep : Theatre.featherOutStep
        let maxSteps = isArriving ? Theatre.featherInMaxSteps : Theatre.featherOutMaxSteps
        let wait = max(start.timeIntervalSinceNow, 0)
        for (entry, order) in Self.turns(of: inView, isArriving: isArriving) {
            // The hinge, as a share of the item's width from its own leading edge.
            let hingeX: CGFloat? = bounds.flatMap { bounds in
                entry.place.frame.flatMap { frame in
                    frame.width > 0 ? (bounds.minX - frame.minX) / frame.width : nil
                }
            }
            // Past the last step, the rest go together, so a long page never drags.
            entry.go(wait + Double(min(order, maxSteps)) * step, hingeX)
        }
    }
}

extension TheatreFeatherRun {
    /// Each item's turn, in steps. Rows in order go one after the other. Otherwise the items
    /// go in a diagonal wave, as Windows Phone's tiles do: an item's turn is its row plus its
    /// place along that row, so each row runs from its leading edge, a step behind the row
    /// before it. Arriving, the rows go from the top down; leaving, from the bottom up.
    fileprivate static func turns(of entries: [Entry], isArriving: Bool) -> [(Entry, Int)] {
        if entries.allSatisfy({ $0.index != nil }) {
            let sorted = entries.sorted { isArriving ? $0.index! < $1.index! : $0.index! > $1.index! }
            return sorted.enumerated().map { ($1, $0) }
        }
        let byTop = entries.sorted { ($0.place.frame?.minY ?? 0) < ($1.place.frame?.minY ?? 0) }
        var rows: [[Entry]] = []
        for entry in byTop {
            let top = entry.place.frame?.minY ?? 0
            if let rowTop = rows.last?.first?.place.frame?.minY, abs(top - rowTop) <= Theatre.featherRowTolerance {
                rows[rows.count - 1].append(entry)
            } else {
                rows.append([entry])
            }
        }
        if !isArriving { rows.reverse() }
        var turns: [(Entry, Int)] = []
        for (row, entries) in rows.enumerated() {
            let alongRow = entries.sorted { ($0.place.frame?.minX ?? 0) < ($1.place.frame?.minX ?? 0) }
            for (column, entry) in alongRow.enumerated() {
                turns.append((entry, row + column))
            }
        }
        return turns
    }
}

final class TheatreFeatherPlace {
    var frame: CGRect?
}

extension EnvironmentValues {
    /// The run an item arriving joins: its page's, or its menu's.
    @Entry var theatreFeatherArrival: TheatreFeatherRun?
    /// Set as the item's page leaves, the run it leaves in.
    @Entry var theatreFeatherLeaving: TheatreFeatherRun?
}

extension View {
    /// Flies this item in, and out, on its own, one after the other with the rest of its page
    /// or menu: `index` for rows in order, or by where it is without one. What's inside it
    /// moves with it, rather than flying again on its own.
    func theatreFeather(index: Int? = nil) -> some View {
        modifier(TheatreFeather(index: index))
    }
}

private struct TheatreFeather: ViewModifier {
    let index: Int?

    private enum Phase {
        case waiting
        case shown
        case gone
    }

    @Environment(\.theatreFeatherArrival) private var arrival
    @Environment(\.theatreFeatherLeaving) private var leaving
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled
    @State private var phase = Phase.waiting
    /// Arriving, it's in place: set on a slower animation than `phase`, so it swings round
    /// quickly and then glides the last of the way.
    @State private var isSettled = false
    /// Whether it shows: on at once as its turn to arrive comes, and off as it finishes leaving.
    @State private var isVisible = false
    /// Whether it's there to point at and click: only once its turn to arrive has come, and
    /// not once it's leaving.
    @State private var isLive = false
    /// Where it swings from, as a share of its width: the page's leading edge.
    @State private var hingeX: CGFloat = 0
    @State private var place = TheatreFeatherPlace()
    /// Which way it went: forward, in from the trailing side and off to the leading one.
    @State private var isForward = true

    /// It only keeps track of where it is while it's waiting its turn or leaving, so scrolling
    /// a page that's arrived does no work for it.
    private var isTracking: Bool { phase == .waiting || leaving != nil }

    func body(content: Content) -> some View {
        let direction: CGFloat = isForward ? 1 : -1
        let angle: Double = switch phase {
        case .waiting: -Theatre.featherInAngle * direction
        case .shown: 0
        case .gone: Theatre.featherOutAngle * direction
        }
        let shift: CGFloat = switch phase {
        case .gone: -(leaving?.bounds?.width ?? 0) * Theatre.featherOutSlide * direction
        // Arriving, always from the trailing side, sliding toward the leading edge into
        // place, whichever way the pages are going.
        default: isSettled ? 0 : Theatre.featherDistance
        }
        return content
            // Anything inside that flies too goes with this instead.
            .environment(\.theatreFeatherArrival, nil)
            .environment(\.theatreFeatherLeaving, nil)
            .onGeometryChange(for: CGRect?.self) { [isTracking] proxy in
                isTracking ? proxy.frame(in: .global) : nil
            } action: { frame in
                if let frame { place.frame = frame }
            }
            .rotation3DEffect(
                .degrees(angle),
                axis: (x: 0, y: 1, z: 0),
                anchor: UnitPoint(x: hingeX, y: 0.5),
                perspective: Theatre.featherPerspective
            )
            // Turned away from the light, it darkens.
            .brightness(phase == .shown ? 0 : -Theatre.featherShade)
            .offset(x: shift)
            .opacity(isVisible ? Opacity.opaque : Opacity.hidden)
            .allowsHitTesting(isLive)
            .onAppear(perform: arrive)
            .onChange(of: leaving != nil) { _, isLeaving in
                if isLeaving { leave() }
            }
    }

    private func showAtOnce() {
        phase = .shown
        isSettled = true
        isVisible = true
        isLive = true
    }

    private func arrive() {
        guard phase == .waiting else { return }
        guard !isReduceMotionEnabled, let arrival, arrival.isFresh else {
            // Scrolled into view later, or no motion: there at once, before it's drawn.
            showAtOnce()
            return
        }
        isForward = arrival.isForward
        arrival.enqueue(place, index: index) { delay, hinge in
            guard let delay else {
                showAtOnce()
                return
            }
            hingeX = hinge ?? 0
            withAnimation(Theatre.featherIn.delay(delay)) { phase = .shown }
            withAnimation(Theatre.featherSettle.delay(delay)) { isSettled = true }
            // A quick fade as its swing starts, so it doesn't pop in part-way round.
            withAnimation(Theatre.featherFadeIn.delay(delay)) { isVisible = true }
            // Only once it's swung most of the way in: a pointer already resting where it lands,
            // as one does over a menu opened right there, would otherwise take it mid-swing,
            // growing it and pulling the highlight onto it as it turns.
            Task { @MainActor in
                try? await Task.sleep(for: .seconds(delay + Theatre.featherLiveAfter))
                if phase == .shown { isLive = true }
            }
        }
    }

    private func leave() {
        guard let leaving, !isReduceMotionEnabled else { return }
        isLive = false
        isForward = leaving.isForward
        leaving.enqueue(place, index: index) { delay, hinge in
            guard let delay else { return }
            hingeX = hinge ?? 0
            withAnimation(Theatre.featherOut.delay(delay)) {
                phase = .gone
                // Fading as it swings, gone once it's edge-on.
                isVisible = false
            }
        }
    }
}
#endif
