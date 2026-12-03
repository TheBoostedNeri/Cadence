#if os(macOS)
import Sparkle
import SwiftUI

/// Keeps the Mac app up to date with Sparkle, from the feed and key in Info-macOS.plist.
/// Sparkle asks on the second launch whether to check automatically, and installs an update
/// when the app quits or right away if the user chooses.
@Observable
final class MacUpdater {
    @ObservationIgnored private let controller: SPUStandardUpdaterController
    @ObservationIgnored private var canCheckObservation: NSKeyValueObservation?
    /// False while a check is already running.
    private(set) var canCheckForUpdates = false

    init() {
        controller = SPUStandardUpdaterController(
            startingUpdater: true,
            updaterDelegate: nil,
            userDriverDelegate: nil
        )
        canCheckObservation = controller.updater.observe(\.canCheckForUpdates, options: [.initial, .new]) {
            [weak self] updater, _ in
            // Sparkle changes it on the main thread.
            MainActor.assumeIsolated { self?.canCheckForUpdates = updater.canCheckForUpdates }
        }
    }

    func checkForUpdates() {
        controller.checkForUpdates(nil)
    }
}
#endif
