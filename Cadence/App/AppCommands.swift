import SwiftUI

/// Menu bar items and keyboard shortcuts for iPad with a hardware keyboard.
struct AppCommands: Commands {
    let player: PlayerController
    let router: AppRouter
    #if os(macOS)
    let updater: MacUpdater
    #endif

    var body: some Commands {
        #if os(iOS)
        // ⌘, opens Settings on iPad with a keyboard, as in a Mac app; the Mac has its own
        // Settings window.
        CommandGroup(replacing: .appSettings) {
            Button("Settings…") { router.isAccountPresented = true }
                .keyboardShortcut(",")
        }
        #else
        // In Theatre Mode Settings opens inside it, as its gear does; otherwise in its window.
        CommandGroup(replacing: .appSettings) {
            if router.isTheatreActive {
                Button("Settings…") { router.showTheatrePage(.settings) }
                    .keyboardShortcut(",")
                    .disabled(router.theatrePath.last == .settings && router.theatreScreen != .stage)
            } else {
                SettingsLink {
                    Text("Settings…")
                }
                .keyboardShortcut(",")
            }
        }
        CommandGroup(after: .appInfo) {
            Button("Check for Updates…") { updater.checkForUpdates() }
                .disabled(!updater.canCheckForUpdates)
        }
        #endif
        CommandMenu("Playback") {
            // Text fields still get the space bar while someone is typing.
            Button(player.isPlaying ? "Pause" : "Play") { player.togglePlayPause() }
                .keyboardShortcut(.space, modifiers: [])
            Button("Next Song") { player.next() }
                .keyboardShortcut(.rightArrow)
            Button("Previous Song") { player.previous() }
                .keyboardShortcut(.leftArrow)
            Divider()
            Button(player.isShuffled ? "Turn Off Shuffle" : "Shuffle") { player.toggleShuffle() }
                .disabled(!player.supportsShuffleAndRepeat)
            Button(repeatTitle) { player.cycleRepeatMode() }
                .disabled(!player.supportsShuffleAndRepeat)
            Button(player.isAutoplayEnabled ? "Turn Off Autoplay" : "Autoplay") { player.toggleAutoplay() }
            Divider()
            Button("Show Now Playing") { showNowPlaying() }
                .keyboardShortcut("l")
            Button("Go to Album") {
                if let track = player.currentTrack { router.showAlbum(for: track) }
            }
            .disabled(player.currentTrack == nil)
            Button("Go to Artist") {
                if let track = player.currentTrack { router.showArtist(for: track) }
            }
            .disabled(player.currentTrack == nil)
        }
        CommandGroup(before: .sidebar) {
            #if os(macOS)
            Button(router.isTheatreActive ? "Exit Theatre Mode" : "Enter Theatre Mode") {
                router.toggleTheatre()
            }
            .keyboardShortcut("t", modifiers: [.control, .command])
            Divider()
            #endif
            // In Theatre Mode these pick its matching sections.
            Button("Home") { router.select(.home) }
                .keyboardShortcut("1")
            Button("Discover") { router.select(.discover) }
                .keyboardShortcut("2")
            Button("Playlists") { router.select(.playlists) }
                .keyboardShortcut("3")
            Button("Recently Played") { router.select(.recents) }
                .keyboardShortcut("4")
            Button("Search") { router.select(.search) }
                .keyboardShortcut("f")
            Divider()
        }
    }

    /// In Theatre Mode, Now Playing is its stage rather than the panel beside the app.
    private func showNowPlaying() {
        if router.isTheatreActive {
            if player.currentTrack != nil { router.theatreScreen = .stage }
        } else {
            player.presentNowPlaying()
        }
    }

    /// Names what choosing it does next: off, then the whole queue, then one song.
    private var repeatTitle: LocalizedStringKey {
        switch player.repeatMode {
        case .off: "Repeat All"
        case .all: "Repeat One"
        case .one: "Turn Off Repeat"
        }
    }
}
