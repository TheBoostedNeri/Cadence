#if os(iOS)
import Foundation
import MediaPlayer
import UIKit

/// Shows the YouTube song on the Lock Screen, in the Dynamic Island and in Control Center, and
/// takes their play, pause, skip and scrub commands.
///
/// WebKit only publishes a page's media as Now Playing when it looks like the page's main
/// content, and Cadence plays songs from a 1-point, hidden player, so iOS never saw them. The app
/// publishes them itself instead. Apple Music songs play through the system player, which
/// publishes its own, so this stays out of the way then.
final class SystemNowPlaying {
    struct Commands {
        var play: @MainActor @Sendable () -> Void
        var pause: @MainActor @Sendable () -> Void
        var togglePlayPause: @MainActor @Sendable () -> Void
        var next: @MainActor @Sendable () -> Void
        var previous: @MainActor @Sendable () -> Void
        var seek: @MainActor @Sendable (TimeInterval) -> Void
    }

    /// How far the player's reported position may drift from where iOS thinks it is (it counts
    /// on from the last update at the playback rate) before iOS is corrected.
    private static let driftTolerance: TimeInterval = 1.5

    private let center = MPNowPlayingInfoCenter.default()
    private var commandTargets: [(MPRemoteCommand, Any)] = []
    private var trackID: String?
    private var artworkURL: URL?
    private var artwork: MPMediaItemArtwork?
    private var artworkTask: Task<Void, Never>?
    private var publishedElapsed: TimeInterval = 0
    private var publishedRate: Double = 0
    private var publishedAt = Date.now

    func enableCommands(_ commands: Commands) {
        guard commandTargets.isEmpty else { return }
        let remote = MPRemoteCommandCenter.shared()
        // iOS calls these on the main thread, but the closures are made off the main actor so a
        // call from elsewhere hops over instead of trapping.
        func add(_ command: MPRemoteCommand, _ action: @escaping @MainActor @Sendable () -> Void) {
            command.isEnabled = true
            let target = command.addTarget(handler: Self.handler(action))
            commandTargets.append((command, target))
        }
        add(remote.playCommand, commands.play)
        add(remote.pauseCommand, commands.pause)
        add(remote.togglePlayPauseCommand, commands.togglePlayPause)
        add(remote.nextTrackCommand, commands.next)
        add(remote.previousTrackCommand, commands.previous)
        remote.changePlaybackPositionCommand.isEnabled = true
        let seekTarget = remote.changePlaybackPositionCommand.addTarget(handler: Self.seekHandler(commands.seek))
        commandTargets.append((remote.changePlaybackPositionCommand, seekTarget))
    }

    private func disableCommands() {
        for (command, target) in commandTargets {
            command.removeTarget(target)
            command.isEnabled = false
        }
        commandTargets = []
    }

    private nonisolated static func handler(
        _ action: @escaping @MainActor @Sendable () -> Void
    ) -> @Sendable (MPRemoteCommandEvent) -> MPRemoteCommandHandlerStatus {
        { _ in
            Task { @MainActor in action() }
            return .success
        }
    }

    private nonisolated static func seekHandler(
        _ seek: @escaping @MainActor @Sendable (TimeInterval) -> Void
    ) -> @Sendable (MPRemoteCommandEvent) -> MPRemoteCommandHandlerStatus {
        { event in
            guard let event = event as? MPChangePlaybackPositionCommandEvent else { return .commandFailed }
            let position = event.positionTime
            Task { @MainActor in seek(position) }
            return .success
        }
    }

    /// Publishes `track` and where it is, or clears Now Playing when there's nothing to show.
    func update(track: Track?, isPlaying: Bool, elapsed: TimeInterval, duration: TimeInterval, commands: Commands) {
        guard let track, track.source != .appleMusic else {
            clear()
            return
        }
        enableCommands(commands)
        if track.id != trackID {
            trackID = track.id
            loadArtwork(for: track)
        }
        let rate: Double = isPlaying ? 1 : 0
        var info: [String: Any] = [
            MPMediaItemPropertyTitle: track.title,
            MPMediaItemPropertyArtist: track.artist,
            MPNowPlayingInfoPropertyElapsedPlaybackTime: elapsed,
            MPNowPlayingInfoPropertyPlaybackRate: rate,
            MPNowPlayingInfoPropertyDefaultPlaybackRate: 1.0,
            MPNowPlayingInfoPropertyMediaType: MPNowPlayingInfoMediaType.audio.rawValue,
        ]
        let length = duration > 0 ? duration : (track.duration ?? 0)
        if length > 0 { info[MPMediaItemPropertyPlaybackDuration] = length }
        if let album = track.albumTitle { info[MPMediaItemPropertyAlbumTitle] = album }
        if let artwork { info[MPMediaItemPropertyArtwork] = artwork }
        center.nowPlayingInfo = info
        center.playbackState = isPlaying ? .playing : .paused
        publishedElapsed = elapsed
        publishedRate = rate
        publishedAt = .now
    }

    /// Corrects iOS's position only when the player has drifted from where iOS expects it.
    func playerReported(elapsed: TimeInterval) -> Bool {
        guard trackID != nil else { return false }
        let expected = publishedElapsed + Date.now.timeIntervalSince(publishedAt) * publishedRate
        return abs(expected - elapsed) > Self.driftTolerance
    }

    private func clear() {
        guard trackID != nil || !commandTargets.isEmpty else { return }
        trackID = nil
        artworkURL = nil
        artwork = nil
        artworkTask?.cancel()
        artworkTask = nil
        center.nowPlayingInfo = nil
        center.playbackState = .stopped
        disableCommands()
    }

    private func loadArtwork(for track: Track) {
        let url = track.largeArtworkURL ?? track.artworkURL
        guard url != artworkURL else { return }
        artworkURL = url
        artwork = nil
        artworkTask?.cancel()
        guard let url else { return }
        artworkTask = Task {
            guard let (data, _) = try? await URLSession.shared.data(from: url),
                  !Task.isCancelled, artworkURL == url,
                  let image = UIImage(data: data)
            else { return }
            let artwork = Self.makeArtwork(image)
            self.artwork = artwork
            guard var info = center.nowPlayingInfo else { return }
            // iOS counts on from when the info was set, so the position moves on with it.
            let elapsed = publishedElapsed + Date.now.timeIntervalSince(publishedAt) * publishedRate
            info[MPMediaItemPropertyArtwork] = artwork
            info[MPNowPlayingInfoPropertyElapsedPlaybackTime] = elapsed
            center.nowPlayingInfo = info
            publishedElapsed = elapsed
            publishedAt = .now
        }
    }

    /// iOS asks for the artwork off the main thread, so its closure must not be main-actor
    /// isolated (which it would be if made inside this class).
    private nonisolated static func makeArtwork(_ image: UIImage) -> MPMediaItemArtwork {
        MPMediaItemArtwork(boundsSize: image.size) { _ in image }
    }
}
#endif
