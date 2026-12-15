#if os(macOS)
import SwiftUI

/// Springy scrolling for every list in Theatre Mode, as bubbles move in Messages on iOS and in
/// BouncyLayout: as a scroll view moves, each line follows on a spring, looser the further it
/// is from the pointer (or, as the keyboard scrolls, from the focus), so the far ones trail
/// behind and settle after.
///
/// A line is moved by the scroll at once and moved back by the same amount on its spring, so
/// in layout it never moves, and SwiftUI's animation carries it between the scroll's steps.
/// The scroll view moves all its lines itself, in one update for the instant part and one per
/// few spring strengths for the rest, rather than each line on its own.
///
/// A scroll view runs its lines with `theatreScrollTrailSource(_:)`; its lines follow with
/// `theatreTrail(anchor:)`.
final class TheatreScrollTrail {
    /// Where the scroll view's visible part starts along the axis, in the window.
    var origin: CGFloat = 0
    var length: CGFloat = 0
    private var lastOffset: CGFloat?
    private var lines: [UUID: TheatreTrailLine] = [:]
    /// Where the focused line is, which leads while the keyboard scrolls.
    private var focus: CGFloat?
    private var focusOwner: UUID?

    func place(_ line: TheatreTrailLine, id: UUID, at position: CGFloat, isAnchor: Bool) {
        line.position = position
        lines[id] = line
        if isAnchor {
            focusOwner = id
            focus = position
        } else if focusOwner == id {
            focusOwner = nil
            focus = nil
        }
    }

    func remove(_ id: UUID) {
        lines[id] = nil
        if focusOwner == id {
            focusOwner = nil
            focus = nil
        }
    }

    /// The content moved to `offset`: every line goes with it at once, and comes back on a
    /// spring looser the further it is from the leader. A jump rather than a scroll (a page
    /// changing, a row brought into view) moves everything together.
    func scrolled(to offset: CGFloat, pointer: CGFloat?, leadsByFocus: Bool) {
        defer { lastOffset = offset }
        guard let lastOffset else { return }
        let delta = offset - lastOffset
        guard delta != 0, abs(delta) <= Theatre.ScrollTrail.maxStep, !lines.isEmpty else { return }
        let leader = (leadsByFocus ? (focus ?? pointer) : (pointer ?? focus)) ?? length / 2
        let reach = max(length * Theatre.ScrollTrail.resistanceReach, 1)
        let levels = Theatre.ScrollTrail.springLevels
        // Lines grouped by how loose their spring is, a few strengths in all, so each group
        // springs in one update.
        var groups = Array(repeating: [TheatreTrailLine](), count: levels)
        for line in lines.values {
            let resistance = min(abs(leader - line.position) / reach, 1)
            groups[min(Int((resistance * CGFloat(levels - 1)).rounded()), levels - 1)].append(line)
        }
        var instant = Transaction()
        instant.disablesAnimations = true
        withTransaction(instant) {
            for line in lines.values { line.shift += delta }
        }
        for (level, group) in groups.enumerated() where !group.isEmpty {
            withAnimation(Self.spring(level: level, of: levels)) {
                for line in group { line.settle += delta }
            }
        }
    }

    /// The tightest spring right by the leader, never none, so a line passing under the pointer
    /// never snaps out of a spring it's still on; the loosest at the far side.
    private static func spring(level: Int, of levels: Int) -> Animation {
        let resistance = Double(level) / Double(max(levels - 1, 1))
        let tightest = Theatre.ScrollTrail.minResponse
        let response = tightest + (Theatre.ScrollTrail.response - tightest) * resistance
        return .spring(response: response, dampingFraction: Theatre.ScrollTrail.damping)
    }
}

/// One line's place on one axis: how far the scroll has moved it at once, and how far its
/// spring has moved it back. They always end up equal, so in layout it never moves.
@Observable
final class TheatreTrailLine {
    var shift: CGFloat = 0
    var settle: CGFloat = 0
    /// Where it sits along the axis, in the scroll view's visible space, to the nearest few
    /// points: near enough to choose its spring.
    @ObservationIgnored var position: CGFloat = 0
}

extension EnvironmentValues {
    @Entry var theatreVerticalTrail: TheatreScrollTrail?
    @Entry var theatreHorizontalTrail: TheatreScrollTrail?
}

extension View {
    /// Has this scroll view's lines follow it on springs as it moves along `axis`.
    func theatreScrollTrailSource(_ axis: Axis) -> some View {
        modifier(TheatreScrollTrailSource(axis: axis))
    }

    /// Follows the scroll views around it on a spring. `anchor` is the item whose focus makes
    /// this the line that leads as the keyboard scrolls.
    func theatreTrail(anchor: TheatreTrailAnchor? = nil) -> some View {
        modifier(TheatreTrailing(anchor: anchor))
    }
}

/// What makes a line the one holding the focus: an item, or any item in a row.
enum TheatreTrailAnchor: Equatable {
    case item(TheatreFocusID)
    case row(String)
    /// A line the trail doesn't measure from, like a menu row, which says so itself.
    case fixed(Bool)
}

private struct TheatreScrollTrailSource: ViewModifier {
    let axis: Axis
    @State private var trail = TheatreScrollTrail()
    @Environment(TheatreModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled

    func body(content: Content) -> some View {
        content
            .onScrollGeometryChange(for: CGFloat.self) { geometry in
                axis == .vertical ? geometry.contentOffset.y : geometry.contentOffset.x
            } action: { _, offset in
                model.noteScroll()
                guard !isReduceMotionEnabled else { return }
                // The pointer, from the window's own tracking rather than hover tracking of
                // this scroll view's own.
                let pointer = model.pointerLocation.map { (axis == .vertical ? $0.y : $0.x) - trail.origin }
                let isOver = pointer.map { (0...trail.length).contains($0) } ?? false
                trail.scrolled(to: offset, pointer: isOver ? pointer : nil, leadsByFocus: model.focusMovedByKeyboard)
            }
            .onGeometryChange(for: CGRect.self) { proxy in
                proxy.frame(in: .global)
            } action: { frame in
                trail.origin = axis == .vertical ? frame.minY : frame.minX
                trail.length = axis == .vertical ? frame.height : frame.width
            }
            // A line inside a scroll view in another (a tile in a Home shelf) follows both.
            .environment(axis == .vertical ? \.theatreVerticalTrail : \.theatreHorizontalTrail, trail)
    }
}

private struct TheatreTrailing: ViewModifier {
    let anchor: TheatreTrailAnchor?

    @Environment(TheatreModel.self) private var model

    @Environment(\.theatreVerticalTrail) private var vertical
    @Environment(\.theatreHorizontalTrail) private var horizontal
    @State private var id = UUID()
    @State private var verticalLine = TheatreTrailLine()
    @State private var horizontalLine = TheatreTrailLine()

    /// Read here rather than by the list, so the focus moving redraws only the lines it moves
    /// between.
    private var isAnchor: Bool {
        switch anchor {
        case .item(let id): model.hasFocus(id)
        case .row(let row): model.rowFocus(row).isFocused
        case .fixed(let isAnchor): isAnchor
        case nil: false
        }
    }

    func body(content: Content) -> some View {
        let isAnchor = isAnchor
        let v = vertical == nil ? nil : verticalLine
        let h = horizontal == nil ? nil : horizontalLine
        return content
            .offset(x: h?.shift ?? 0, y: v?.shift ?? 0)
            .offset(x: -(h?.settle ?? 0), y: -(v?.settle ?? 0))
            // Rounded, so scrolling past only reports a line when it has moved a few points,
            // not every frame.
            .onGeometryChange(for: CGPoint.self) { proxy in
                let step = Theatre.ScrollTrail.positionStep
                return CGPoint(
                    x: (proxy.frame(in: .scrollView(axis: .horizontal)).midX / step).rounded() * step,
                    y: (proxy.frame(in: .scrollView(axis: .vertical)).midY / step).rounded() * step
                )
            } action: { center in
                vertical?.place(verticalLine, id: id, at: center.y, isAnchor: isAnchor)
                horizontal?.place(horizontalLine, id: id, at: center.x, isAnchor: isAnchor)
            }
            .onChange(of: isAnchor) {
                vertical?.place(verticalLine, id: id, at: verticalLine.position, isAnchor: isAnchor)
                horizontal?.place(horizontalLine, id: id, at: horizontalLine.position, isAnchor: isAnchor)
            }
            .onDisappear {
                vertical?.remove(id)
                horizontal?.remove(id)
            }
    }
}
#endif
