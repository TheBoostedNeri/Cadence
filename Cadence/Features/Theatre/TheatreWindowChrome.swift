#if os(macOS)
import AppKit
import SwiftUI

/// Clears the window's title bar for Theatre Mode, so the picture runs to the window's top
/// edge, while the traffic lights stay where they always are. They fade out only while
/// `showsButtons` is off, as the stage goes quiet. Everything goes back the way it was when
/// Theatre Mode ends.
struct TheatreWindowChrome: NSViewRepresentable {
    let showsButtons: Bool

    func makeNSView(context: Context) -> TheatreChromeView {
        TheatreChromeView()
    }

    func updateNSView(_ view: TheatreChromeView, context: Context) {
        view.showsButtons = showsButtons
    }

    static func dismantleNSView(_ view: TheatreChromeView, coordinator: ()) {
        view.restore()
    }
}

final class TheatreChromeView: NSView {
    var showsButtons = false {
        didSet {
            if showsButtons != oldValue { applyButtons(animated: true) }
        }
    }

    /// The window's title bar as Theatre Mode found it.
    private struct SavedTitleBar {
        let appearsTransparent: Bool
        let titleVisibility: NSWindow.TitleVisibility
        let hadFullSizeContent: Bool
    }

    private weak var managedWindow: NSWindow?
    private var saved: SavedTitleBar?

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        if let window, window !== managedWindow {
            restore()
            takeOver(window)
        }
    }

    private func takeOver(_ window: NSWindow) {
        managedWindow = window
        saved = SavedTitleBar(
            appearsTransparent: window.titlebarAppearsTransparent,
            titleVisibility: window.titleVisibility,
            hadFullSizeContent: window.styleMask.contains(.fullSizeContentView)
        )
        window.titlebarAppearsTransparent = true
        window.titleVisibility = .hidden
        window.styleMask.insert(.fullSizeContentView)
        applyButtons(animated: false)
    }

    func restore() {
        guard let window = managedWindow, let saved else { return }
        window.titlebarAppearsTransparent = saved.appearsTransparent
        window.titleVisibility = saved.titleVisibility
        if !saved.hadFullSizeContent { window.styleMask.remove(.fullSizeContentView) }
        for button in buttons(of: window) {
            button.alphaValue = 1
        }
        self.saved = nil
        managedWindow = nil
    }

    private func applyButtons(animated: Bool) {
        guard let window = managedWindow else { return }
        let alpha: CGFloat = showsButtons ? 1 : 0
        // The window can hide its buttons on its own as the toolbar changes around Theatre
        // Mode; fading is only ever done with alpha, so they're never hidden outright.
        for button in buttons(of: window) {
            button.isHidden = false
            button.superview?.isHidden = false
        }
        guard animated else {
            for button in buttons(of: window) { button.alphaValue = alpha }
            return
        }
        NSAnimationContext.runAnimationGroup { context in
            context.duration = Theatre.chromeFade
            for button in buttons(of: window) {
                button.animator().alphaValue = alpha
            }
        }
    }

    private func buttons(of window: NSWindow) -> [NSButton] {
        [.closeButton, .miniaturizeButton, .zoomButton].compactMap { window.standardWindowButton($0) }
    }
}
#endif
