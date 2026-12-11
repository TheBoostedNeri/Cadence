#if os(macOS)
import SwiftUI

/// Something in Theatre Mode the glowing focus can rest on.
enum TheatreFocusID: Hashable {
    /// The top bar's Home and Now Playing.
    case screen(TheatreScreen)
    /// A tile on a Home shelf.
    case tile(shelf: String, index: Int)
    /// The stage's progress bar, where ← and → move through the song.
    case progress
    case control(StageControl)
}

/// The stage's controls, left to right.
enum StageControl: Hashable, CaseIterable {
    case previous
    case playPause
    case next
    case shuffle
    case repeatMode
    case lyrics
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

/// A request to act on what's focused: Return, or a click.
struct TheatreActivation: Equatable {
    let target: TheatreFocusID
    let isShuffled: Bool
    /// Tells repeated activations of the same target apart.
    let serial: Int
}

/// Theatre Mode's state: where the focus is, how it got there, and whether the stage has gone
/// quiet. The arrows move the focus with plain grid math, like a console's: across a shelf,
/// and up or down to the nearest tile in the next one.
@Observable
final class TheatreModel {
    /// A Home shelf the focus can enter: its ID and how many tiles it has.
    struct ShelfSlot: Equatable {
        let id: String
        let count: Int
    }

    private(set) var focus: TheatreFocusID?
    /// Keyboard moves scroll the focus into view; the pointer's don't, as that would slide
    /// the content out from under it.
    private(set) var focusMovedByKeyboard = true
    private(set) var activation: TheatreActivation?
    /// The tile that started the song, which the stage's artwork grows out of.
    var launchTile: TheatreFocusID?
    var showsLyrics = false
    /// The pointer is near the window's top edge, so the traffic lights show.
    var isChromeRevealed = false
    /// Nothing has been pressed or moved for a while.
    private(set) var isIdle = false
    /// Bumped by every key press and pointer move, which restarts the idle countdown.
    private(set) var activity = 0
    /// Set once Theatre Mode has made its entrance, which cascades in from this.
    var hasArrived = false
    /// The artwork drifting behind Home, following the focus once it rests.
    var homeBackdropURL: URL?

    /// Home's shelves with tiles, top to bottom.
    var shelves: [ShelfSlot] = [] {
        didSet { if shelves != oldValue { validateFocus() } }
    }

    @ObservationIgnored private var lastHomeFocus: TheatreFocusID?
    @ObservationIgnored private var lastPointerMove = Date.distantPast
    @ObservationIgnored private var lastPointerLocation: CGPoint?
    @ObservationIgnored private var activations = 0
    @ObservationIgnored private var lastActivityBump = Date.distantPast

    // MARK: Focus

    func setFocus(_ target: TheatreFocusID?, byKeyboard: Bool = true) {
        focusMovedByKeyboard = byKeyboard
        guard focus != target else { return }
        focus = target
        if case .tile = target { lastHomeFocus = target }
    }

    /// Where the focus lands on arriving at a screen.
    func defaultFocus(on screen: TheatreScreen) -> TheatreFocusID {
        switch screen {
        case .home:
            if let last = lastHomeFocus, isValid(last) { return last }
            return shelves.first.map { .tile(shelf: $0.id, index: 0) } ?? .screen(.home)
        case .stage:
            return .control(.playPause)
        }
    }

    func screenDidChange(to screen: TheatreScreen) {
        if case .screen = focus { return }
        setFocus(defaultFocus(on: screen))
    }

    /// Moves the focus one step. Returns the direction to seek in when ← or → land on the
    /// progress bar, which moves through the song instead of moving the focus.
    func move(_ direction: TheatreMove, on screen: TheatreScreen) -> TheatreMove? {
        guard let focus, isValid(focus) else {
            setFocus(defaultFocus(on: screen))
            return nil
        }
        switch focus {
        case .screen:
            switch direction {
            case .left: setFocus(.screen(.home))
            case .right: setFocus(.screen(.stage))
            case .down:
                if screen == .home {
                    if let first = shelves.first { setFocus(.tile(shelf: first.id, index: nearestIndex(0, in: first))) }
                } else {
                    setFocus(.progress)
                }
            case .up: break
            }
        case .tile(let shelfID, let index):
            guard let row = shelves.firstIndex(where: { $0.id == shelfID }) else { return nil }
            switch direction {
            case .left where index > 0:
                setFocus(.tile(shelf: shelfID, index: index - 1))
            case .right where index < shelves[row].count - 1:
                setFocus(.tile(shelf: shelfID, index: index + 1))
            case .up where row == 0:
                setFocus(.screen(.home))
            case .up:
                let above = shelves[row - 1]
                setFocus(.tile(shelf: above.id, index: nearestIndex(index, in: above)))
            case .down where row < shelves.count - 1:
                let below = shelves[row + 1]
                setFocus(.tile(shelf: below.id, index: nearestIndex(index, in: below)))
            default: break
            }
        case .progress:
            switch direction {
            case .left, .right: return direction
            case .up: setFocus(.screen(.stage))
            case .down: setFocus(.control(.playPause))
            }
        case .control(let control):
            let controls = StageControl.allCases
            let index = controls.firstIndex(of: control) ?? 0
            switch direction {
            case .left where index > 0: setFocus(.control(controls[index - 1]))
            case .right where index < controls.count - 1: setFocus(.control(controls[index + 1]))
            case .up: setFocus(.progress)
            default: break
            }
        }
        return nil
    }

    private func nearestIndex(_ index: Int, in shelf: ShelfSlot) -> Int {
        min(index, max(shelf.count - 1, 0))
    }

    private func isValid(_ target: TheatreFocusID) -> Bool {
        guard case .tile(let shelfID, let index) = target else { return true }
        guard let shelf = shelves.first(where: { $0.id == shelfID }) else { return false }
        return shelf.count > index
    }

    /// Shelves come and go as they load; a focus left on one that's gone finds the nearest
    /// tile that's still there, and Home's first tile takes the focus once there is one.
    private func validateFocus() {
        switch focus {
        case .tile(let shelfID, let index):
            guard !isValid(.tile(shelf: shelfID, index: index)) else { return }
            if let shelf = shelves.first(where: { $0.id == shelfID }), shelf.count > 0 {
                setFocus(.tile(shelf: shelfID, index: shelf.count - 1))
            } else {
                setFocus(shelves.first.map { .tile(shelf: $0.id, index: 0) } ?? .screen(.home))
            }
        case nil:
            if let first = shelves.first { setFocus(.tile(shelf: first.id, index: 0)) }
        default:
            break
        }
    }

    // MARK: Activation

    /// Acts on the focus, as Return does.
    func activate(isShuffled: Bool = false) {
        guard let focus else { return }
        activate(focus, isShuffled: isShuffled)
    }

    /// Acts on `target`, as a click does, focusing it first.
    func activate(_ target: TheatreFocusID, isShuffled: Bool = false) {
        setFocus(target, byKeyboard: false)
        activations += 1
        activation = TheatreActivation(target: target, isShuffled: isShuffled, serial: activations)
    }

    // MARK: Pointer and idling

    /// The pointer moved inside the window. Its position is in the window's own space, so
    /// content scrolling under a still pointer never counts as moving it.
    func pointerMoved(to location: CGPoint) {
        guard location != lastPointerLocation else { return }
        lastPointerLocation = location
        lastPointerMove = .now
        isChromeRevealed = location.y < Theatre.chromeRevealHeight
        noteActivity()
    }

    func pointerLeft() {
        lastPointerLocation = nil
        isChromeRevealed = false
    }

    /// Whether the pointer is what's being used right now, so hovering may move the focus.
    var isPointing: Bool {
        Date.now.timeIntervalSince(lastPointerMove) < Theatre.pointerGrace
    }

    /// A key was pressed: the keyboard takes over from the pointer.
    func keyPressed() {
        lastPointerMove = .distantPast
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
#endif
