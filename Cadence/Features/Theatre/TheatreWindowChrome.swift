#if os(macOS)
import AppKit
import SwiftUI

/// Clears the window's title bar for Theatre Mode, so the picture runs to the window's top
/// edge, and brings the traffic lights down into the top bar, at its start, in line with
/// its glass. They fade out only while `showsButtons` is off, as the stage goes quiet.
/// Everything goes back the way it was when Theatre Mode ends.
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
        let containerFrame: NSRect?
        let buttonOrigins: [NSPoint]
    }

    private weak var managedWindow: NSWindow?
    private var saved: SavedTitleBar?
    private var observers: [NSObjectProtocol] = []
    private var isPlacing = false

    /// Where the lights go, from the window's top-leading corner: the middle of the top bar's
    /// glass, and its start.
    private static var lightsCenterY: CGFloat {
        Theatre.topBarInset + Theatre.topBarPillHeight / 2 + Theatre.topBarItemSpacing
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        if let window, window !== managedWindow {
            restore()
            takeOver(window)
        }
    }

    private func takeOver(_ window: NSWindow) {
        managedWindow = window
        let buttons = buttons(of: window)
        saved = SavedTitleBar(
            appearsTransparent: window.titlebarAppearsTransparent,
            titleVisibility: window.titleVisibility,
            hadFullSizeContent: window.styleMask.contains(.fullSizeContentView),
            containerFrame: titlebarContainer(of: window)?.frame,
            buttonOrigins: buttons.map(\.frame.origin)
        )
        window.titlebarAppearsTransparent = true
        window.titleVisibility = .hidden
        window.styleMask.insert(.fullSizeContentView)
        applyButtons(animated: false)
        placeButtons()
        // The window lays its title bar out again as it resizes or leaves full screen,
        // putting the lights back in their corner: they're brought back down each time.
        let center = NotificationCenter.default
        let names: [Notification.Name] = [
            NSWindow.didResizeNotification,
            NSWindow.didEndLiveResizeNotification,
            NSWindow.didExitFullScreenNotification,
            NSWindow.didBecomeKeyNotification,
        ]
        observers = names.map { name in
            center.addObserver(forName: name, object: window, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.placeButtons() }
            }
        }
        if let container = titlebarContainer(of: window) {
            container.postsFrameChangedNotifications = true
            observers.append(center.addObserver(forName: NSView.frameDidChangeNotification, object: container, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.placeButtons() }
            })
        }
    }

    func restore() {
        guard let window = managedWindow, let saved else { return }
        observers.forEach(NotificationCenter.default.removeObserver)
        observers = []
        window.titlebarAppearsTransparent = saved.appearsTransparent
        window.titleVisibility = saved.titleVisibility
        if !saved.hadFullSizeContent { window.styleMask.remove(.fullSizeContentView) }
        if let container = titlebarContainer(of: window), let frame = saved.containerFrame {
            container.frame = frame
            container.superview?.needsLayout = true
        }
        for (button, origin) in zip(buttons(of: window), saved.buttonOrigins) {
            button.alphaValue = 1
            button.setFrameOrigin(origin)
        }
        self.saved = nil
        managedWindow = nil
    }

    /// Brings the lights down into the top bar: the title bar's container is made tall enough
    /// to hold them there, so they're still drawn and still take clicks, and they're spaced
    /// along it from the bar's start.
    private func placeButtons() {
        guard !isPlacing, let window = managedWindow, !window.styleMask.contains(.fullScreen),
              let container = titlebarContainer(of: window) else { return }
        isPlacing = true
        defer { isPlacing = false }
        let height = Self.lightsCenterY * 2
        var frame = container.frame
        frame.size.height = height
        frame.origin.y = window.frame.height - height
        if container.frame != frame { container.frame = frame }
        for (index, button) in buttons(of: window).enumerated() {
            let origin = NSPoint(
                x: Theatre.topBarEdgeMargin + CGFloat(index) * Theatre.windowButtonPitch,
                y: (height - button.frame.height) / 2
            )
            if button.frame.origin != origin { button.setFrameOrigin(origin) }
        }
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

    /// The view holding the title bar, the lights' row inside it.
    private func titlebarContainer(of window: NSWindow) -> NSView? {
        window.standardWindowButton(.closeButton)?.superview?.superview
    }
}
#endif
