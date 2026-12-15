#if os(macOS)
import SwiftUI

/// Springy scrolling for every list in Theatre Mode, as bubbles move in Messages on iOS and in
/// BouncyLayout: as a scroll view moves, each line follows on a spring, looser the further it
/// is from the pointer (or, as the keyboard scrolls, from the focus), so the far ones trail
/// behind and settle after.
///
/// A line is moved by the scroll at once and moved back by the same amount on its spring, so
/// in layout it never moves, and SwiftUI's animation carries it between the scroll's steps.
///
/// A scroll view reports its scrolling with `theatreScrollTrailSource(_:)`; its lines follow
/// with `theatreTrail(isAnchor:)`.
@Observable
final class TheatreScrollTrail {
    /// How far the content is scrolled along the axis.
    private(set) var offset: CGFloat = 0
    /// Where the pointer is along the axis, in the scroll view's visible space, while it's over it.
    @ObservationIgnored var pointer: CGFloat?
    /// Where the focused line is, which leads while the keyboard scrolls.
    @ObservationIgnored private(set) var focus: CGFloat?
    @ObservationIgnored private var focusOwner: UUID?
    @ObservationIgnored var leadsByFocus = false
    @ObservationIgnored var length: CGFloat = 0

    func scrolled(to offset: CGFloat) {
        if offset != self.offset { self.offset = offset }
    }

    /// The point lines are measured from: the focus as the keyboard scrolls, the pointer as it
    /// does, and the middle without either.
    var leader: CGFloat {
        (leadsByFocus ? (focus ?? pointer) : (pointer ?? focus)) ?? length / 2
    }

    func setFocus(_ position: CGFloat?, owner: UUID) {
        if let position {
            focusOwner = owner
            focus = position
        } else if focusOwner == owner {
            focusOwner = nil
            focus = nil
        }
    }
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

    /// Follows the scroll views around it on a spring. `isAnchor` marks the line holding the
    /// focus, which leads as the keyboard scrolls.
    func theatreTrail(isAnchor: Bool = false) -> some View {
        modifier(TheatreTrailing(isAnchor: isAnchor))
    }
}

private struct TheatreScrollTrailSource: ViewModifier {
    let axis: Axis
    @State private var trail = TheatreScrollTrail()
    @Environment(TheatreModel.self) private var model

    func body(content: Content) -> some View {
        content
            .onScrollGeometryChange(for: CGFloat.self) { geometry in
                axis == .vertical ? geometry.contentOffset.y : geometry.contentOffset.x
            } action: { _, offset in
                trail.leadsByFocus = model.focusMovedByKeyboard
                trail.scrolled(to: offset)
            }
            .onGeometryChange(for: CGFloat.self) { proxy in
                axis == .vertical ? proxy.size.height : proxy.size.width
            } action: { trail.length = $0 }
            .onContinuousHover { phase in
                switch phase {
                case .active(let location):
                    trail.pointer = axis == .vertical ? location.y : location.x
                case .ended:
                    trail.pointer = nil
                }
            }
            // A line inside a scroll view in another (a tile in a Home shelf) follows both.
            .environment(axis == .vertical ? \.theatreVerticalTrail : \.theatreHorizontalTrail, trail)
    }
}

/// Where a line sits, kept without redrawing it.
private final class TheatreTrailPlace {
    var center: CGPoint = .zero
}

private struct TheatreTrailing: ViewModifier {
    let isAnchor: Bool

    @Environment(\.theatreVerticalTrail) private var vertical
    @Environment(\.theatreHorizontalTrail) private var horizontal
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled
    @State private var id = UUID()
    @State private var place = TheatreTrailPlace()
    /// How far the scroll has moved the line at once, and how far its spring has moved it
    /// back. They always end up equal, so in layout the line never moves.
    @State private var shift = CGSize.zero
    @State private var settle = CGSize.zero

    func body(content: Content) -> some View {
        content
            .offset(shift)
            .offset(x: -settle.width, y: -settle.height)
            .onChange(of: horizontal?.offset ?? 0) { old, new in
                follow(CGSize(width: new - old, height: 0))
            }
            .onChange(of: vertical?.offset ?? 0) { old, new in
                follow(CGSize(width: 0, height: new - old))
            }
            .onGeometryChange(for: CGPoint.self) { proxy in
                CGPoint(
                    x: proxy.frame(in: .scrollView(axis: .horizontal)).midX,
                    y: proxy.frame(in: .scrollView(axis: .vertical)).midY
                )
            } action: { center in
                place.center = center
                vertical?.setFocus(isAnchor ? center.y : nil, owner: id)
                horizontal?.setFocus(isAnchor ? center.x : nil, owner: id)
            }
            .onChange(of: isAnchor) {
                if !isAnchor {
                    vertical?.setFocus(nil, owner: id)
                    horizontal?.setFocus(nil, owner: id)
                }
            }
            .onDisappear {
                vertical?.setFocus(nil, owner: id)
                horizontal?.setFocus(nil, owner: id)
            }
    }

    /// The scroll moved the content by `delta`: the line goes with it at once, and comes back
    /// on its spring, so it trails behind and settles where it belongs.
    private func follow(_ delta: CGSize) {
        var instant = Transaction()
        instant.disablesAnimations = true
        withTransaction(instant) {
            shift.width += delta.width
            shift.height += delta.height
        }
        let distance = delta.width != 0
            ? horizontal.map { abs($0.leader - place.center.x) } ?? 0
            : vertical.map { abs($0.leader - place.center.y) } ?? 0
        guard !isReduceMotionEnabled else {
            withTransaction(instant) { settle = shift }
            return
        }
        withAnimation(spring(distance: distance)) {
            settle.width += delta.width
            settle.height += delta.height
        }
    }

    /// Looser the further from the leader, as a line in BouncyLayout resists the scroll by its
    /// distance from the finger; tightest right by it, but never none, so a line passing under
    /// the pointer never snaps out of a spring it's still on.
    private func spring(distance: CGFloat) -> Animation {
        let resistance = min(distance / Theatre.ScrollTrail.resistanceDistance, 1)
        let tightest = Theatre.ScrollTrail.minResponse
        let response = tightest + (Theatre.ScrollTrail.response - tightest) * resistance
        return .spring(response: response, dampingFraction: Theatre.ScrollTrail.damping)
    }
}
#endif
