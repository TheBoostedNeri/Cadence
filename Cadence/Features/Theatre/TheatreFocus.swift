#if os(macOS)
import AppKit
import SwiftUI

/// Something in Theatre Mode the glowing focus can rest on.
enum TheatreFocusID: Hashable {
    /// A section in the top bar.
    case screen(TheatreScreen)
    /// The top bar's Settings.
    case settings
    /// The top bar's Back, or Exit on Home, as Esc does.
    case back
    /// An item in one of a page's rows: a tile on a shelf, a song in a list.
    case item(row: String, index: Int)
    /// A named button, like a page's Play or Shuffle, or the search field.
    case action(String)
    /// The stage's progress bar, where ← and → move through the song.
    case progress
    /// The stage's volume, where ← and → turn it down and up.
    case volume
    case control(StageControl)
}

/// The stage's controls.
enum StageControl: Hashable, CaseIterable {
    case previous
    case playPause
    case next
    case shuffle
    case repeatMode
    case lyrics
    case upNext
    case like
    /// The song or its music video.
    case version
    case more
}

/// What sits beside the stage's song, as in the usual window's Now Playing panel.
enum StagePanel: Hashable {
    case lyrics
    case upNext
}

/// Names of Theatre Mode's buttons that more than one view refers to.
enum TheatreActionID {
    static let searchField = "search-field"
}

/// A page or section in Theatre Mode, which remembers where its focus was.
enum TheatrePageKey: Hashable {
    case section(TheatreScreen)
    case page(TheatrePage)
}

/// A row the arrows move along: a shelf's tiles, a song in a list, the stage's controls.
struct TheatreFocusRow: Equatable {
    let id: String
    let items: [TheatreFocusID]
    /// ← and → adjust the row's item (the progress bar, the volume) rather than moving on.
    var adjusts = false
    /// Where ← goes from the row's first item, and → from its last, as from a page's header
    /// across to its list.
    var leadingExit: TheatreFocusID?
    var trailingExit: TheatreFocusID?
    /// Where ↑ and ↓ land coming from a row of a single item, such as the progress bar, which
    /// has no column to keep; nil for the row's first item.
    var entry: TheatreFocusID?
}

extension ScrollViewProxy {
    /// Scrolls just far enough to show the focus, item `index` of `count`, and the item past it
    /// on the way it moved from `previous`. The list holds still while the lens glides and
    /// bounces from item to item across what's in view, and moves on only at its edges.
    func theatreReveal(_ index: Int, from previous: Int?, count: Int) {
        guard count > 0 else { return }
        let step = previous.map { index < $0 ? -1 : 1 } ?? 0
        scrollTo(min(max(index + step, 0), count - 1), anchor: nil)
    }
}

enum TheatreMove {
    case up
    case down
    case left
    case right

    init?(_ key: KeyEquivalent) {
        switch key {
        case .upArrow: self = .up
        case .downArrow: self = .down
        case .leftArrow: self = .left
        case .rightArrow: self = .right
        default: return nil
        }
    }
}

/// ← or → on a row that adjusts its item.
struct TheatreAdjustment {
    let target: TheatreFocusID
    let isForward: Bool
}

/// A request to act on something: Return, a click, ⇧Return or ⌥Return.
struct TheatreActivation: Equatable {
    enum Kind: Equatable {
        /// Return or a click: play, open, press.
        case primary
        /// ⇧Return: shuffle.
        case alternate
        /// ⌥Return: the More menu.
        case more
    }

    let target: TheatreFocusID
    let kind: Kind
    /// Tells repeated activations of the same target apart.
    let serial: Int
}

/// Theatre Mode's state: where the focus is and how it got there, which page is showing, the
/// More menu, and whether the stage has gone quiet. The arrows move the focus with plain grid
/// math, like a console's: along a row, and up or down to the nearest item in the next one.
@Observable
final class TheatreModel {
    private(set) var focus: TheatreFocusID?
    /// The highlight is away: the pointer's in use and resting over nothing that takes the
    /// focus. The focus itself stays, for the keyboard to pick up where it was.
    private(set) var isFocusHidden = false
    @ObservationIgnored private var hoveredItem: TheatreFocusID?
    @ObservationIgnored private var hideTask: Task<Void, Never>?
    /// Keyboard moves scroll the focus into view; the pointer's don't, as that would slide
    /// the content out from under it.
    private(set) var focusMovedByKeyboard = true
    private(set) var activation: TheatreActivation?
    /// The tile that started the song, which the stage's artwork grows out of.
    var launchTile: TheatreFocusID?
    var stagePanel: StagePanel?
    /// Nothing has been pressed or moved for a while.
    private(set) var isIdle = false
    /// Bumped by every key press and pointer move, which restarts the idle countdown.
    private(set) var activity = 0
    /// Set once Theatre Mode has made its entrance, which cascades in from this.
    var hasArrived = false
    /// The artwork drifting behind the pages, following the focus once it rests.
    var ambientURL: URL?

    /// The More menu, or a confirmation, prompt or notice, over everything.
    private(set) var menu: TheatreMenu?
    var menuIndex = 0
    /// What's typed in the menu's field.
    var menuText = ""
    /// Where the focus lens was as the menu opened, which the menu grows out of.
    private(set) var menuOrigin: CGRect?
    /// Where the focus lens is drawn now, in Theatre Mode's space. Kept up by the lens itself.
    @ObservationIgnored var lensFrame: CGRect?
    /// Where the focused item is, in Theatre Mode's space, kept up by the item itself: what a
    /// menu opened for it grows out of.
    @ObservationIgnored var focusFrame: CGRect?
    /// Where each item with a More menu is, in Theatre Mode's space, for a secondary click.
    @ObservationIgnored var menuItemFrames: [TheatreFocusID: CGRect] = [:]

    /// The item with a More menu under `point`, the smallest where several overlap.
    func menuItem(at point: CGPoint) -> TheatreFocusID? {
        menuItemFrames
            .filter { $0.value.contains(point) }
            .min { $0.value.width * $0.value.height < $1.value.width * $1.value.height }?
            .key
    }

    /// A problem to show, in the menu's pane.
    var error: AppError?

    private(set) var activeKey = TheatrePageKey.section(.home)
    /// Each page's rows, which it reports as it lays out.
    @ObservationIgnored private var rowsByKey: [TheatrePageKey: [TheatreFocusRow]] = [:]
    @ObservationIgnored private var lastFocus: [TheatrePageKey: TheatreFocusID] = [:]
    /// The focus waits in the top bar while the page has nothing to focus, and moves into the
    /// page once it does.
    @ObservationIgnored private var isFocusParked = false
    @ObservationIgnored private var lastPointerMove = Date.distantPast
    @ObservationIgnored private var lastPointerLocation: CGPoint?
    @ObservationIgnored private var activations = 0
    @ObservationIgnored private var lastActivityBump = Date.distantPast

    private var rows: [TheatreFocusRow] { rowsByKey[activeKey] ?? [] }

    private var currentScreen: TheatreScreen {
        if case .section(let screen) = activeKey { return screen }
        return lastSection
    }

    @ObservationIgnored private var lastSection = TheatreScreen.home

    // MARK: Pages

    /// A page reports what can be focused on it, top to bottom.
    func setRows(_ rows: [TheatreFocusRow], for key: TheatrePageKey) {
        guard rowsByKey[key] != rows else { return }
        rowsByKey[key] = rows
        guard key == activeKey else { return }
        if let focus, isValid(focus), !(isFocusParked && !rows.isEmpty) { return }
        restoreFocus()
    }

    /// Another page or section came on screen. The focus stays in the top bar if it's moving
    /// along it; otherwise it goes back to where it last was on that page.
    func show(_ key: TheatrePageKey, section: TheatreScreen) {
        guard key != activeKey else { return }
        if let focus, !isTopBar(focus) { lastFocus[activeKey] = focus }
        lastSection = section
        activeKey = key
        if let focus, isTopBar(focus), !isFocusParked { return }
        restoreFocus()
    }

    private func restoreFocus() {
        if let last = lastFocus[activeKey], isValid(last) {
            isFocusParked = false
            setFocus(last)
        } else if let first = rows.first?.items.first {
            isFocusParked = false
            setFocus(first)
        } else {
            isFocusParked = true
            setFocus(.screen(currentScreen))
        }
    }

    // MARK: Focus

    /// Whether `id` has the focus and it's showing, for drawing it focused.
    func shows(_ id: TheatreFocusID?) -> Bool {
        id != nil && focus == id && !isFocusHidden
    }

    func setFocus(_ target: TheatreFocusID?, byKeyboard: Bool = true) {
        focusMovedByKeyboard = byKeyboard
        if let target, !isTopBar(target) { isFocusParked = false }
        guard focus != target else { return }
        focus = target
    }

    /// Moves the focus one step. Returns the adjustment when ← or → land on a row that adjusts
    /// its item, like the progress bar.
    func move(_ direction: TheatreMove) -> TheatreAdjustment? {
        guard let focus, isValid(focus) else {
            restoreFocus()
            return nil
        }
        isFocusParked = false
        if isTopBar(focus) {
            moveInTopBar(from: focus, direction)
            return nil
        }
        guard let (rowIndex, index) = position(of: focus) else { return nil }
        let row = rows[rowIndex]
        switch direction {
        case .left, .right:
            let isForward = direction == .right
            if row.adjusts { return TheatreAdjustment(target: focus, isForward: isForward) }
            let next = index + (isForward ? 1 : -1)
            if row.items.indices.contains(next) {
                setFocus(row.items[next])
            } else if let exit = isForward ? row.trailingExit : row.leadingExit {
                setFocus(exit)
            }
        case .up:
            if rowIndex == 0 {
                setFocus(.screen(currentScreen))
            } else {
                setFocus(nearest(index, in: rows[rowIndex - 1], from: row))
            }
        case .down:
            if rowIndex < rows.count - 1 {
                setFocus(nearest(index, in: rows[rowIndex + 1], from: row))
            }
        }
        return nil
    }

    private func moveInTopBar(from focus: TheatreFocusID, _ direction: TheatreMove) {
        // Left to right as they sit: Back, the sections, then Settings.
        let items = [.back] + TheatreScreen.allCases.map(TheatreFocusID.screen) + [.settings]
        let index = items.firstIndex(of: focus) ?? 0
        switch direction {
        case .left where index > 0: setFocus(items[index - 1])
        case .right where index < items.count - 1: setFocus(items[index + 1])
        case .down:
            if let last = lastFocus[activeKey], isValid(last) {
                setFocus(last)
            } else if let first = rows.first?.items.first {
                setFocus(first)
            }
        default: break
        }
    }

    /// The first item of the row past `focus` on the way the focus moved up or down from
    /// `previous`, for a list to scroll just far enough to show what's coming; `focus` itself
    /// when it moved along its row, or has nothing beyond it.
    func lookahead(for focus: TheatreFocusID, from previous: TheatreFocusID?) -> TheatreFocusID {
        guard let (rowIndex, _) = position(of: focus),
              let previous, let (previousRow, _) = position(of: previous), previousRow != rowIndex else { return focus }
        let next = rowIndex + (previousRow < rowIndex ? 1 : -1)
        guard rows.indices.contains(next), let item = rows[next].items.first else { return focus }
        return item
    }

    private func nearest(_ index: Int, in row: TheatreFocusRow, from origin: TheatreFocusRow) -> TheatreFocusID {
        if origin.items.count == 1, let entry = row.entry, row.items.contains(entry) { return entry }
        return row.items[min(index, row.items.count - 1)]
    }

    private func position(of focus: TheatreFocusID) -> (Int, Int)? {
        for (rowIndex, row) in rows.enumerated() {
            if let index = row.items.firstIndex(of: focus) { return (rowIndex, index) }
        }
        return nil
    }

    private func isTopBar(_ focus: TheatreFocusID) -> Bool {
        switch focus {
        case .screen, .settings, .back: true
        default: false
        }
    }

    private func isValid(_ focus: TheatreFocusID) -> Bool {
        isTopBar(focus) || position(of: focus) != nil
    }

    /// Remembers where the focus is on the page on screen, so coming back finds it there.
    func rememberFocus() {
        if let focus, !isTopBar(focus) { lastFocus[activeKey] = focus }
    }

    // MARK: Activation

    /// Acts on the focus, as Return, ⇧Return and ⌥Return do.
    func activate(_ kind: TheatreActivation.Kind = .primary) {
        guard let focus else { return }
        activate(focus, kind)
    }

    /// Acts on `target`, as a click does, focusing it first.
    func activate(_ target: TheatreFocusID, _ kind: TheatreActivation.Kind = .primary) {
        setFocus(target, byKeyboard: false)
        activations += 1
        activation = TheatreActivation(target: target, kind: kind, serial: activations)
    }

    // MARK: More menu

    /// Shows `menu`, growing out of `origin`, or out of the focused item when it's the first
    /// one up; one opening from a menu (a confirmation, a prompt) grows where the menu did.
    func present(_ menu: TheatreMenu, from origin: CGRect? = nil) {
        rememberFocus()
        if let origin {
            menuOrigin = origin
        } else if self.menu == nil {
            menuOrigin = focusFrame ?? lensFrame
        }
        self.menu = menu
        menuText = menu.field?.text ?? ""
        menuIndex = menu.items.firstIndex { $0.isEnabled } ?? 0
    }

    var trimmedMenuText: String { menuText.trimmingCharacters(in: .whitespacesAndNewlines) }

    /// Whether the menu's item at `index` can be chosen: it's enabled, and one that takes the
    /// field's name has a name there that fits.
    func canChooseMenuItem(at index: Int) -> Bool {
        guard let menu, menu.items.indices.contains(index) else { return false }
        let item = menu.items[index]
        guard item.isEnabled else { return false }
        guard item.needsText, let field = menu.field else { return true }
        return !trimmedMenuText.isEmpty && trimmedMenuText.count <= field.maxLength
    }

    func dismissMenu() {
        menu = nil
    }

    func moveInMenu(_ direction: TheatreMove) {
        guard let menu else { return }
        let step = direction == .down || direction == .right ? 1 : -1
        var index = menuIndex + step
        while menu.items.indices.contains(index), !menu.items[index].isEnabled {
            index += step
        }
        if menu.items.indices.contains(index) { menuIndex = index }
    }

    /// Closes the menu first, so an item that shows a sheet (Add to Playlist) can.
    func chooseMenuItem(at index: Int? = nil) {
        guard let menu else { return }
        let index = index ?? menuIndex
        guard canChooseMenuItem(at: index) else { return }
        let action = menu.items[index].action
        self.menu = nil
        action()
    }

    // MARK: Pointer and idling

    /// The pointer moved inside the window. Its position is in the window's own space, so
    /// content scrolling under a still pointer never counts as moving it.
    func pointerMoved(to location: CGPoint) {
        guard location != lastPointerLocation else { return }
        lastPointerLocation = location
        lastPointerMove = .now
        noteActivity()
        if hoveredItem == nil { hideFocusSoon() }
    }

    /// The pointer is over `id`, which takes the focus: the highlight shows.
    func pointerEntered(_ id: TheatreFocusID) {
        hoveredItem = id
        hideTask?.cancel()
        hideTask = nil
        if isFocusHidden { isFocusHidden = false }
    }

    func pointerExited(_ id: TheatreFocusID) {
        guard hoveredItem == id else { return }
        hoveredItem = nil
        hideFocusSoon()
    }

    /// Puts the highlight away once the pointer has rested over nothing for a moment, so
    /// crossing the gap between two tiles doesn't blink it.
    private func hideFocusSoon() {
        guard !isFocusHidden, hideTask == nil else { return }
        hideTask = Task { [weak self] in
            try? await Task.sleep(for: Theatre.focusHideDelay)
            guard let self, !Task.isCancelled else { return }
            hideTask = nil
            if hoveredItem == nil, isPointing, menu == nil { isFocusHidden = true }
        }
    }

    func pointerLeft() {
        lastPointerLocation = nil
    }

    /// Whether the pointer is what's being used right now, so hovering may move the focus.
    var isPointing: Bool {
        Date.now.timeIntervalSince(lastPointerMove) < Theatre.pointerGrace
    }

    /// A key was pressed: the keyboard takes over from the pointer.
    func keyPressed() {
        lastPointerMove = .distantPast
        hideTask?.cancel()
        hideTask = nil
        if isFocusHidden { isFocusHidden = false }
        noteActivity()
    }

    func noteActivity() {
        // Pointer moves come many times a second; the countdown only needs restarting now and then.
        guard isIdle || Date.now.timeIntervalSince(lastActivityBump) > Theatre.pointerGrace else { return }
        lastActivityBump = .now
        isIdle = false
        activity += 1
    }

    func becameIdle() {
        isIdle = true
    }
}

// MARK: - Focusable

extension View {
    /// Makes this something Theatre Mode's focus can rest on: hovering focuses it, clicking or
    /// Return acts on it, and ⌥Return or a secondary click opens its More menu. Focused, the
    /// page's glass lens flows to it in `lens`'s shape; nil leaves the lens for the view to
    /// place on a part of itself with `theatreLens`.
    func theatreFocusable(
        _ id: TheatreFocusID,
        menu: TheatreMenuSource? = nil,
        lens: TheatreLensShape? = .row,
        perform: @escaping (TheatreActivation.Kind) -> Void
    ) -> some View {
        modifier(TheatreFocusable(id: id, menu: menu, lens: lens, perform: perform))
    }

    /// Reports a page's rows to Theatre Mode's focus as they change.
    func theatreRows(_ rows: [TheatreFocusRow], for key: TheatrePageKey) -> some View {
        modifier(TheatreRowsReporter(rows: rows, key: key))
    }
}

private struct TheatreFocusable: ViewModifier {
    let id: TheatreFocusID
    let menu: TheatreMenuSource?
    let lens: TheatreLensShape?
    let perform: (TheatreActivation.Kind) -> Void

    @Environment(TheatreModel.self) private var model
    @Environment(TheatreMenuContext.self) private var menus
    /// Where this item is, kept in a box so scrolling past doesn't redraw it.
    @State private var frame = TheatreFrameBox()

    func body(content: Content) -> some View {
        content
            .onGeometryChange(for: CGRect.self) { proxy in
                proxy.frame(in: .named(TheatreSpace.root))
            } action: { rect in
                frame.rect = rect
                if model.focus == id { model.focusFrame = rect }
                // Where a secondary click finds it, to open its menu.
                if menu != nil { model.menuItemFrames[id] = rect }
            }
            .onChange(of: model.focus == id) { _, isFocused in
                if isFocused, let rect = frame.rect { model.focusFrame = rect }
            }
            .modifier(TheatreLensReporter<TheatrePageLensKey>(
                id: id,
                shape: lens ?? .row,
                isFocused: lens != nil && model.shows(id)
            ))
            .contentShape(.rect)
            .onContinuousHover { phase in
                switch phase {
                case .active:
                    model.pointerEntered(id)
                    if model.isPointing, model.menu == nil { model.setFocus(id, byKeyboard: false) }
                case .ended:
                    model.pointerExited(id)
                }
            }
            .onTapGesture { model.activate(id) }
            .onChange(of: model.activation) { _, activation in
                guard let activation, activation.target == id else { return }
                if activation.kind == .more {
                    // The menu grows out of this item, wherever the lens still is.
                    if let menu { model.present(menus.menu(for: menu), from: frame.rect) }
                } else {
                    perform(activation.kind)
                }
            }
            .onDisappear {
                if model.menuItemFrames[id] == frame.rect { model.menuItemFrames[id] = nil }
            }
            .accessibilityAddTraits(.isButton)
            .accessibilityAction { model.activate(id) }
    }
}

/// Theatre Mode's own coordinate space, filling its window.
nonisolated enum TheatreSpace {
    static let root = "theatre"
}

/// An item's frame, held by reference so updating it as the page scrolls redraws nothing.
final class TheatreFrameBox {
    var rect: CGRect?
}

/// Opens the More menu of whatever's under a secondary click (a right click, or a
/// Control-click) anywhere in Theatre Mode's window, in place of the system's menu. One
/// listener for the window, finding the item from where items say they are, so nothing of
/// AppKit's sits in the pages, where Metal effects like the edge blur can't draw it.
struct TheatreSecondaryClicks: ViewModifier {
    @Environment(TheatreModel.self) private var model
    @State private var monitor: Any?

    func body(content: Content) -> some View {
        content
            .onAppear {
                let model = model
                monitor = NSEvent.addLocalMonitorForEvents(matching: [.rightMouseDown, .leftMouseDown]) { event in
                    guard event.type == .rightMouseDown || event.modifierFlags.contains(.control),
                          let height = event.window?.contentView?.bounds.height else { return event }
                    // The window counts up from its bottom; Theatre Mode counts down from its top.
                    let point = CGPoint(x: event.locationInWindow.x, y: height - event.locationInWindow.y)
                    let isHandled = MainActor.assumeIsolated {
                        guard model.menu == nil, let target = model.menuItem(at: point) else { return false }
                        model.activate(target, .more)
                        return true
                    }
                    return isHandled ? nil : event
                }
            }
            .onDisappear {
                if let monitor { NSEvent.removeMonitor(monitor) }
                monitor = nil
            }
    }
}

private struct TheatreRowsReporter: ViewModifier {
    let rows: [TheatreFocusRow]
    let key: TheatrePageKey
    @Environment(TheatreModel.self) private var model

    func body(content: Content) -> some View {
        content.onChange(of: rows, initial: true) { _, rows in
            model.setRows(rows, for: key)
        }
    }
}
#endif
