#if os(macOS)
import SwiftUI

// MARK: - Targets

/// How the lens wraps what it rests on: how round its corners are, and how far past the
/// target's edges it reaches.
struct TheatreLensShape: Equatable {
    /// Nil makes a capsule, as round as the lens is short (a circle around a round control).
    var cornerRadius: CGFloat?
    var outset: CGFloat = 0

    /// A frame of glass just outside a tile's artwork.
    static let tile = TheatreLensShape(
        cornerRadius: Theatre.tileCornerRadius + Theatre.Glass.tileOutset,
        outset: Theatre.Glass.tileOutset
    )
    /// A slab of glass under a row of text.
    static let row = TheatreLensShape(cornerRadius: Radius.large)
    /// A pool of glass around a button or control that has glass of its own.
    static let control = TheatreLensShape(cornerRadius: nil, outset: Theatre.Glass.controlOutset)
    /// A capsule hugging a pill.
    static let pill = TheatreLensShape(cornerRadius: nil)
}

/// The focused view, reported up to where its lens is drawn.
struct TheatreLensTarget {
    let id: AnyHashable
    let bounds: Anchor<CGRect>
    let shape: TheatreLensShape

    /// Where the lens goes, in the space of the view drawing it.
    func resolved(in proxy: GeometryProxy) -> TheatreResolvedLens {
        let rect = proxy[bounds].insetBy(dx: -shape.outset, dy: -shape.outset)
        let roundest = min(rect.width, rect.height) / 2
        return TheatreResolvedLens(id: id, rect: rect, radius: min(shape.cornerRadius ?? roundest, roundest))
    }
}

struct TheatreResolvedLens {
    let id: AnyHashable
    let rect: CGRect
    let radius: CGFloat
}

/// The focus on a page: tiles, rows, buttons and controls.
struct TheatrePageLensKey: PreferenceKey {
    static var defaultValue: TheatreLensTarget? { nil }

    static func reduce(value: inout TheatreLensTarget?, nextValue: () -> TheatreLensTarget?) {
        if let next = nextValue() { value = next }
    }
}

/// The top bar's two drops of liquid: the section picked, and the focus.
struct TheatreTopBarLenses {
    var focus: TheatreLensTarget?
    var selection: TheatreLensTarget?
}

struct TheatreTopBarLensKey: PreferenceKey {
    static var defaultValue: TheatreTopBarLenses { TheatreTopBarLenses() }

    static func reduce(value: inout TheatreTopBarLenses, nextValue: () -> TheatreTopBarLenses) {
        let next = nextValue()
        if let focus = next.focus { value.focus = focus }
        if let selection = next.selection { value.selection = selection }
    }
}

/// The focus in the More menu.
struct TheatreMenuLensKey: PreferenceKey {
    static var defaultValue: TheatreLensTarget? { nil }

    static func reduce(value: inout TheatreLensTarget?, nextValue: () -> TheatreLensTarget?) {
        if let next = nextValue() { value = next }
    }
}

/// The focus on a page that wears the menu's flat sheen rather than the glass lens, as
/// Settings does.
struct TheatreSheenLensKey: PreferenceKey {
    static var defaultValue: TheatreLensTarget? { nil }

    static func reduce(value: inout TheatreLensTarget?, nextValue: () -> TheatreLensTarget?) {
        if let next = nextValue() { value = next }
    }
}

/// The focus in Now Playing's dock, a sheen over the dock's own glass.
struct TheatreDockLensKey: PreferenceKey {
    static var defaultValue: TheatreLensTarget? { nil }

    static func reduce(value: inout TheatreLensTarget?, nextValue: () -> TheatreLensTarget?) {
        if let next = nextValue() { value = next }
    }
}

extension View {
    /// Asks the page's sheen to rest on this view while it has the focus.
    func theatreSheenLens(_ id: TheatreFocusID, shape: TheatreLensShape) -> some View {
        modifier(TheatreFocusLens<TheatreSheenLensKey>(id: id, shape: shape))
    }

    /// Asks the dock's lens to rest on this view while it has the focus.
    func theatreDockLens(_ id: TheatreFocusID, shape: TheatreLensShape) -> some View {
        modifier(TheatreFocusLens<TheatreDockLensKey>(id: id, shape: shape))
    }

    /// Asks the page's lens to rest on this view while it has the focus. Views that
    /// `theatreFocusable` already reports only need this to put the lens on a part of
    /// themselves, as a tile does on its artwork.
    func theatreLens(_ id: TheatreFocusID, shape: TheatreLensShape) -> some View {
        modifier(TheatreFocusLens<TheatrePageLensKey>(id: id, shape: shape))
    }

    /// Tells the top bar's liquid where this view is while it has the focus, or while it's
    /// the section picked.
    /// `reportsFocus` false reports only the picked drop, for a stand-in that carries it
    /// while the item itself is in the bar to take the focus.
    func theatreTopBarLens(_ id: TheatreFocusID, shape: TheatreLensShape, isSelected: Bool = false, reportsFocus: Bool = true) -> some View {
        modifier(TheatreTopBarReporter(id: id, shape: shape, isSelected: isSelected, reportsFocus: reportsFocus))
    }

    /// Draws the top bar's liquid in front of this view: the section picked and the focus as
    /// two drops of one liquid. The focus pulls out of the picked section like a droplet,
    /// stretching a neck of liquid until it snaps, flows along the bar, and merges back in
    /// when it leaves for the page. Picking a section sends the picked drop flowing over to it.
    func theatreTopBarDroplets(pressSerial: Int) -> some View {
        overlayPreferenceValue(TheatreTopBarLensKey.self) { lenses in
            GeometryReader { proxy in
                TheatreDropletLens(
                    focus: lenses.focus?.resolved(in: proxy),
                    selection: lenses.selection?.resolved(in: proxy),
                    pressSerial: pressSerial
                )
            }
        }
    }

    /// Asks the More menu's lens to rest on this row while it's the one chosen.
    func theatreMenuLens(index: Int, isFocused: Bool) -> some View {
        modifier(TheatreLensReporter<TheatreMenuLensKey>(id: index, shape: .row, isFocused: isFocused))
    }

    /// Draws a lens behind this view, resting on whatever inside it reports the focus to `key`.
    func theatreLensHost<Key: PreferenceKey>(
        _ key: Key.Type,
        material: TheatreLensMaterial,
        pressSerial: Int = 0,
        isHidden: Bool = false,
        fadesUnderTopBar: Bool = false,
        onFrame: ((CGRect) -> Void)? = nil
    ) -> some View where Key.Value == TheatreLensTarget? {
        backgroundPreferenceValue(key) { target in
            GeometryReader { proxy in
                TheatreGlassLens(
                    target: target.map { $0.resolved(in: proxy) },
                    material: material,
                    pressSerial: pressSerial,
                    isHidden: isHidden,
                    topInWindow: fadesUnderTopBar ? proxy.frame(in: .global).minY : nil,
                    onFrame: onFrame
                )
            }
        }
    }
}

private struct TheatreTopBarReporter: ViewModifier {
    let id: TheatreFocusID
    let shape: TheatreLensShape
    let isSelected: Bool
    var reportsFocus = true
    @Environment(TheatreModel.self) private var model

    func body(content: Content) -> some View {
        let isFocused = reportsFocus && model.shows(id)
        return content.anchorPreference(key: TheatreTopBarLensKey.self, value: .bounds) { anchor in
            let target = TheatreLensTarget(id: id, bounds: anchor, shape: shape)
            return TheatreTopBarLenses(focus: isFocused ? target : nil, selection: isSelected ? target : nil)
        }
    }
}

private struct TheatreFocusLens<Key: PreferenceKey>: ViewModifier where Key.Value == TheatreLensTarget? {
    let id: TheatreFocusID
    let shape: TheatreLensShape
    @Environment(TheatreModel.self) private var model

    func body(content: Content) -> some View {
        content.modifier(TheatreLensReporter<Key>(id: id, shape: shape, isFocused: model.shows(id)))
    }
}

struct TheatreLensReporter<Key: PreferenceKey>: ViewModifier where Key.Value == TheatreLensTarget? {
    let id: AnyHashable
    let shape: TheatreLensShape
    let isFocused: Bool

    func body(content: Content) -> some View {
        content.anchorPreference(key: Key.self, value: .bounds) { anchor in
            isFocused ? TheatreLensTarget(id: id, bounds: anchor, shape: shape) : nil
        }
    }
}

// MARK: - Ripple

extension View {
    /// The ring a click sends out from a control the lens doesn't rest on, as the lens's own
    /// press does: it grows a little past the control and fades.
    func theatreRipple<S: InsettableShape>(trigger: Int, in shape: S) -> some View {
        modifier(TheatreRipple(trigger: trigger, shape: shape))
    }
}

private struct TheatreRipple<S: InsettableShape>: ViewModifier {
    let trigger: Int
    let shape: S
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled

    func body(content: Content) -> some View {
        content.overlay {
            shape
                .strokeBorder(.white, lineWidth: Theatre.Glass.rippleWidth)
                .keyframeAnimator(initialValue: Double(1), trigger: isReduceMotionEnabled ? 0 : trigger) { ring, progress in
                    ring
                        .scaleEffect(1 + (Theatre.Glass.rippleMaxScale - 1) * progress)
                        .opacity(Theatre.Glass.rippleOpacity * (1 - progress))
                } keyframes: { _ in
                    LinearKeyframe(0, duration: 0)
                    CubicKeyframe(1, duration: Theatre.Glass.rippleDuration)
                }
                .allowsHitTesting(false)
        }
    }
}

// MARK: - The lens

enum TheatreLensMaterial {
    /// Liquid glass of its own, over the backdrop.
    case glass
    /// A flat sheen of white, for over glass that's already there.
    case sheen
}

/// A slab of liquid glass that flows to the focus. It springs from where it was to where the
/// focus went, stretching along the way and thinning across it like a drop, wobbles as it
/// settles, and changes its shape as it goes: a frame around artwork, a slab under a row, a
/// pool around a button. A press knocks it in and it ripples back. While its target moves
/// (a shelf scrolling, a tile growing) it holds on exactly, as its springs only carry it from
/// one target to the next.
struct TheatreGlassLens: View {
    let target: TheatreResolvedLens?
    let material: TheatreLensMaterial
    let pressSerial: Int
    let isHidden: Bool
    /// Where the lens's space starts in the window, to fade the lens under the top bar as
    /// what it rests on blurs there; nil to never fade.
    let topInWindow: CGFloat?
    let onFrame: ((CGRect) -> Void)?

    @State private var motion = TheatreLensMotion()
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled

    private var isVisible: Bool { target != nil && !isHidden }

    var body: some View {
        let now = Date.now
        let _ = motion.update(target: target, pressSerial: pressSerial, at: now, isReduceMotionEnabled: isReduceMotionEnabled)
        TimelineView(.animation(minimumInterval: nil, paused: !isVisible || motion.isAtRest(at: now))) { context in
            if let pose = motion.pose(toward: target, at: context.date) {
                lens(pose)
                    .onAppear { onFrame?(pose.rect) }
                    .onChange(of: pose.rect) { _, rect in onFrame?(rect) }
            }
        }
        // The lens's springs move it; nothing else may animate its frame on top of them.
        .transaction { $0.animation = nil }
        .opacity(isVisible ? Opacity.opaque : Opacity.hidden)
        .animation(Theatre.Glass.lensFade, value: isVisible)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }

    private func lens(_ pose: TheatreLensMotion.Pose) -> some View {
        let shape = RoundedRectangle(cornerRadius: pose.radius, style: .continuous)
        return ZStack {
            switch material {
            case .glass:
                Color.clear
                    .glassEffect(.regular.tint(.white.opacity(Theatre.Glass.lensTint)), in: shape)
            case .sheen:
                shape.fill(.white.opacity(Theatre.Glass.sheenOpacity))
            }
            // Only glass catches the light; a sheen stays flat, like a picked section.
            if material == .glass {
                shape.strokeBorder(
                    LinearGradient(
                        colors: [.white.opacity(Theatre.Glass.highlightOpacity), .clear],
                        startPoint: pose.lit,
                        endPoint: pose.shaded
                    ),
                    lineWidth: Theatre.Glass.highlightWidth
                )
            }
            if let ripple = pose.ripple {
                shape
                    .strokeBorder(.white.opacity(Theatre.Glass.rippleOpacity * (1 - ripple)), lineWidth: Theatre.Glass.rippleWidth)
                    .scaleEffect(1 + (Theatre.Glass.rippleMaxScale - 1) * ripple)
            }
        }
        .frame(width: pose.rect.width, height: pose.rect.height)
        .scaleEffect(pose.scale)
        .opacity(topInWindow.map { TheatreTopEdge.clearance(at: $0 + pose.rect.minY) } ?? Opacity.opaque)
        .position(x: pose.rect.midX, y: pose.rect.midY)
    }
}

// MARK: - Droplets

/// The top bar's liquid: the picked section and the focus drawn as one, so they merge where
/// they meet and pull apart with a neck between them, like drops of water. Each drop has the
/// lens's springs, so it stretches as it flows and wobbles as it settles. Where the focus
/// rests on the picked section they're one drop; with no focus in the bar, the focus drop
/// flows home into the picked one.
struct TheatreDropletLens: View {
    let focus: TheatreResolvedLens?
    let selection: TheatreResolvedLens?
    let pressSerial: Int

    @State private var focusMotion = TheatreLensMotion()
    @State private var selectionMotion = TheatreLensMotion()
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled

    var body: some View {
        let now = Date.now
        // The focus drop goes home to the picked section when the focus is down on the page.
        let focusTarget = focus ?? selection
        let _ = selectionMotion.update(target: selection, pressSerial: 0, at: now, isReduceMotionEnabled: isReduceMotionEnabled, condenses: false)
        let _ = focusMotion.update(target: focusTarget, pressSerial: pressSerial, at: now, isReduceMotionEnabled: isReduceMotionEnabled, condenses: false)
        let isAtRest = focusMotion.isAtRest(at: now) && selectionMotion.isAtRest(at: now)
        TimelineView(.animation(minimumInterval: nil, paused: isAtRest)) { context in
            let focusDrop = focusMotion.pose(toward: focusTarget, at: context.date)
            let drops = [
                selectionMotion.pose(toward: selection, at: context.date),
                focusDrop,
            ].compactMap { $0 }
            // A click's ring, from the focus drop, as the page lens sends one.
            let ripple = focusDrop.flatMap { drop in
                drop.ripple.map { progress in
                    let grown = Self.scaled(Self.scaled(drop.rect, by: drop.scale), by: 1 + (Theatre.Glass.rippleMaxScale - 1) * progress)
                    let shape = RoundedRectangle(cornerRadius: drop.radius * drop.scale, style: .continuous).path(in: grown)
                    return (shape, Theatre.Glass.rippleOpacity * (1 - progress))
                }
            }
            // Only drops on the move reach for each other: at rest the blur is too slight to
            // bridge the gap between neighbours, so a neck grows as a drop pulls away and
            // snaps as it slows into place.
            let speed = drops.map(\.speed).max() ?? 0
            let reach = min(speed / Theatre.Glass.dropletSpeed, 1)
            let blur = Theatre.Glass.dropletRestBlur + (Theatre.Glass.dropletBlur - Theatre.Glass.dropletRestBlur) * reach
            let shapes = drops.map { drop in
                RoundedRectangle(cornerRadius: drop.radius * drop.scale, style: .continuous)
                    .path(in: Self.scaled(drop.rect, by: drop.scale))
            }
            let room = Theatre.Glass.dropletRoom
            Canvas { context, _ in
                // The canvas reaches past the bar on every side, so a drop overshooting the
                // first or last item as it bounces isn't cut off at the bar's edge.
                context.translateBy(x: room, y: room)
                // The necks: the drops blurred together, then cut at half strength, so where
                // two come close their blur meets and fills in between them.
                context.drawLayer { goo in
                    // Blurred and cut only around the drops, not across the whole bar.
                    if let area = Self.area(of: shapes, blur: blur) { goo.clip(to: Path(area)) }
                    goo.addFilter(.alphaThreshold(min: 0.5, color: .white))
                    goo.addFilter(.blur(radius: blur))
                    goo.drawLayer { layer in
                        for shape in shapes { layer.fill(shape, with: .color(.white)) }
                    }
                }
                // The drops themselves, crisp over their necks, so the blur never softens a
                // drop that's standing still.
                for shape in shapes { context.fill(shape, with: .color(.white)) }
            }
            .padding(-room)
            .opacity(Theatre.Glass.sheenOpacity)
            .overlay {
                if let (shape, opacity) = ripple {
                    Canvas { context, _ in
                        context.translateBy(x: room, y: room)
                        context.stroke(shape, with: .color(.white.opacity(opacity)), lineWidth: Theatre.Glass.rippleWidth)
                    }
                    .padding(-room)
                }
            }
        }
        .transaction { $0.animation = nil }
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }

    /// Around the drops, as far as their blur reaches.
    private static func area(of shapes: [Path], blur: CGFloat) -> CGRect? {
        guard var area = shapes.first?.boundingRect else { return nil }
        for shape in shapes.dropFirst() { area = area.union(shape.boundingRect) }
        return area.insetBy(dx: -blur * 3, dy: -blur * 3)
    }

    private static func scaled(_ rect: CGRect, by scale: CGFloat) -> CGRect {
        rect.insetBy(dx: rect.width * (1 - scale) / 2, dy: rect.height * (1 - scale) / 2)
    }
}

// MARK: - Motion

/// The lens's springs, stepped a frame at a time. The lens is drawn at its target plus an
/// offset, and the springs pull that offset to nothing: moving to a new target starts the
/// offset at the distance between them, so the lens leaves from where it was.
final class TheatreLensMotion {
    struct Pose {
        var rect: CGRect
        var radius: CGFloat
        var scale: CGFloat
        /// The edges the light catches and leaves: the way the lens is heading, or the top
        /// leading corner at rest.
        var lit: UnitPoint
        var shaded: UnitPoint
        /// How far through its ripple a press is, 0 to 1.
        var ripple: Double?
        /// How fast the lens is moving, in points a second.
        var speed: CGFloat = 0
    }

    private struct Spring {
        var value: CGFloat = 0
        var velocity: CGFloat = 0

        mutating func step(_ time: Double, stiffness: CGFloat, damping: CGFloat) {
            let acceleration = -stiffness * value - damping * velocity
            velocity += acceleration * time
            value += velocity * time
        }

        /// Close enough to rest for one measured in points.
        var isAtRest: Bool {
            abs(value) < Theatre.Glass.restDistance && abs(velocity) < Theatre.Glass.restSpeed
        }

        /// Close enough to rest for one measured as a share of full size, like the lens's
        /// scale, where a point's worth of rest would count a lens still a fifth too small.
        var isAtRestAsScale: Bool {
            abs(value) < Theatre.Glass.restScale && abs(velocity) < Theatre.Glass.restScaleSpeed
        }

        mutating func settle() {
            value = 0
            velocity = 0
        }
    }

    private var x = Spring()
    private var y = Spring()
    private var width = Spring()
    private var height = Spring()
    private var radius = Spring()
    /// How far the lens's scale is from full size: condensing, or knocked by a press.
    private var pulse = Spring()

    private var targetID: AnyHashable?
    private var pressSerial: Int?
    private var rippleStart: Date?
    private var lastStep: Date?
    private var lastPose: Pose?

    /// Points the springs at a new target, from wherever the lens is drawn now.
    func update(
        target: TheatreResolvedLens?,
        pressSerial: Int,
        at now: Date,
        isReduceMotionEnabled: Bool,
        condenses: Bool = true
    ) {
        defer { self.pressSerial = pressSerial }
        guard let target else {
            // Gone (the focus went up to the top bar, say): next time, condense in place.
            targetID = nil
            return
        }
        if target.id != targetID {
            if targetID != nil, let last = lastPose, !isReduceMotionEnabled {
                x.value = last.rect.midX - target.rect.midX
                y.value = last.rect.midY - target.rect.midY
                width.value = last.rect.width - target.rect.width
                height.value = last.rect.height - target.rect.height
                radius.value = last.radius - target.radius
            } else {
                x.settle()
                y.settle()
                width.settle()
                height.settle()
                radius.settle()
                pulse.settle()
                if condenses, !isReduceMotionEnabled { pulse.value = Theatre.Glass.condenseScale - 1 }
            }
            targetID = target.id
            lastStep = now
        }
        if let previous = self.pressSerial, previous != pressSerial, !isReduceMotionEnabled {
            pulse.velocity += Theatre.Glass.pressKick
            rippleStart = now
        }
    }

    func isAtRest(at now: Date) -> Bool {
        let isRippling = rippleStart.map { now.timeIntervalSince($0) < Theatre.Glass.rippleDuration } ?? false
        return !isRippling && x.isAtRest && y.isAtRest && width.isAtRest && height.isAtRest && radius.isAtRest && pulse.isAtRestAsScale
    }

    /// Moves the springs on to `now` and says where to draw the lens. With no target, the
    /// lens stays where it was last, to fade out there.
    func pose(toward target: TheatreResolvedLens?, at now: Date) -> Pose? {
        guard let target else { return lastPose }
        advance(to: now)

        let speed = CGVector(dx: x.velocity, dy: y.velocity)
        let stretchX = min(abs(speed.dx) * Theatre.Glass.stretchPerSpeed, Theatre.Glass.stretchMax)
        let stretchY = min(abs(speed.dy) * Theatre.Glass.stretchPerSpeed, Theatre.Glass.stretchMax)
        let size = CGSize(
            width: max(target.rect.width + width.value, 1) * (1 + stretchX - stretchY / 2),
            height: max(target.rect.height + height.value, 1) * (1 + stretchY - stretchX / 2)
        )
        let center = CGPoint(x: target.rect.midX + x.value, y: target.rect.midY + y.value)
        let rect = CGRect(x: center.x - size.width / 2, y: center.y - size.height / 2, width: size.width, height: size.height)

        let (lit, shaded) = light(for: speed)
        let ripple = rippleStart.map { now.timeIntervalSince($0) / Theatre.Glass.rippleDuration }
        let pose = Pose(
            rect: rect,
            radius: min(max(target.radius + radius.value, 0), min(size.width, size.height) / 2),
            scale: max(1 + pulse.value, 0),
            lit: lit,
            shaded: shaded,
            ripple: ripple.flatMap { (0..<1).contains($0) ? $0 : nil },
            speed: (speed.dx * speed.dx + speed.dy * speed.dy).squareRoot()
        )
        lastPose = pose
        return pose
    }

    private func advance(to now: Date) {
        let elapsed = min(max(now.timeIntervalSince(lastStep ?? now), 0), Theatre.Glass.maxFrameStep)
        lastStep = max(lastStep ?? now, now)
        guard elapsed > 0 else { return }
        let steps = max(Int((elapsed / Theatre.Glass.springStep).rounded(.up)), 1)
        let step = elapsed / Double(steps)
        let lens = Self.coefficients(response: Theatre.Glass.lensResponse, damping: Theatre.Glass.lensDamping)
        let press = Self.coefficients(response: Theatre.Glass.pressResponse, damping: Theatre.Glass.pressDamping)
        for _ in 0..<steps {
            x.step(step, stiffness: lens.stiffness, damping: lens.damping)
            y.step(step, stiffness: lens.stiffness, damping: lens.damping)
            width.step(step, stiffness: lens.stiffness, damping: lens.damping)
            height.step(step, stiffness: lens.stiffness, damping: lens.damping)
            radius.step(step, stiffness: lens.stiffness, damping: lens.damping)
            pulse.step(step, stiffness: press.stiffness, damping: press.damping)
        }
    }

    /// A spring that takes `response` seconds to swing, damped by the `damping` fraction.
    private static func coefficients(response: Double, damping: Double) -> (stiffness: CGFloat, damping: CGFloat) {
        let angular = 2 * Double.pi / response
        return (CGFloat(angular * angular), CGFloat(2 * damping * angular))
    }

    /// The light leans from the top leading corner toward the way the lens is moving.
    private func light(for speed: CGVector) -> (UnitPoint, UnitPoint) {
        let magnitude = (speed.dx * speed.dx + speed.dy * speed.dy).squareRoot()
        let weight = min(magnitude / Theatre.Glass.highlightSpeed, 1)
        let rest = CGVector(dx: -1, dy: -1)
        let heading = magnitude > 0 ? CGVector(dx: speed.dx / magnitude, dy: speed.dy / magnitude) : rest
        var direction = CGVector(
            dx: rest.dx * (1 - weight) + heading.dx * weight,
            dy: rest.dy * (1 - weight) + heading.dy * weight
        )
        let length = max((direction.dx * direction.dx + direction.dy * direction.dy).squareRoot(), .ulpOfOne)
        direction = CGVector(dx: direction.dx / length / 2, dy: direction.dy / length / 2)
        return (
            UnitPoint(x: 0.5 + direction.dx, y: 0.5 + direction.dy),
            UnitPoint(x: 0.5 - direction.dx, y: 0.5 - direction.dy)
        )
    }
}
#endif
