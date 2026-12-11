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
                guard let track = player.currentTrack else { return }
                leaveTheatre()
                router.showAlbum(for: track)
            }
            .disabled(player.currentTrack == nil)
            Button("Go to Artist") {
                guard let track = player.currentTrack else { return }
                leaveTheatre()
                router.showArtist(for: track)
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
            // Theatre Mode has its own Home, and no tabs to switch between.
            Group {
                Button("Home") { router.selectedTab = .home }
                    .keyboardShortcut("1")
                Button("Discover") { router.selectedTab = .discover }
                    .keyboardShortcut("2")
                Button("Playlists") { router.selectedTab = .playlists }
                    .keyboardShortcut("3")
                Button("Recently Played") { router.selectedTab = .recents }
                    .keyboardShortcut("4")
                Button("Search") { router.selectedTab = .search }
                    .keyboardShortcut("f")
            }
            .disabled(router.isTheatreActive)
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

    /// Album and artist pages live in the usual window, so Theatre Mode makes way for them.
    private func leaveTheatre() {
        if router.isTheatreActive { router.exitTheatre() }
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
