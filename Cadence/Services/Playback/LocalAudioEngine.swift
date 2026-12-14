import Foundation
#if os(iOS)
import AVFoundation

/// Plays downloaded songs from their files, for the experimental Downloads.
///
/// `PlayerController` keeps the queue: this plays one song at a time and reports when it ends.
/// Unlike the YouTube player it needs no visible player and keeps playing in the background.
final class LocalAudioEngine {
    enum Event {
        case status(PlayerController.Status)
        case progress(current: TimeInterval, duration: TimeInterval)
        case ended
    }

    var onEvent: ((Event) -> Void)?

    private let player = AVPlayer()
    private var timeObserver: Any?
    private var interruptionObserver: (any NSObjectProtocol)?
    private var endObserver: (any NSObjectProtocol)?
    private var statusObservation: NSKeyValueObservation?
    private var controlObservation: NSKeyValueObservation?
    private(set) var isActive = false

    init() {
        timeObserver = player.addPeriodicTimeObserver(
            forInterval: CMTime(seconds: PlaybackPolicy.progressInterval, preferredTimescale: 600),
            queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated { self?.reportProgress() }
        }
        controlObservation = player.observe(\.timeControlStatus) { [weak self] _, _ in
            DispatchQueue.main.async { self?.reportControlStatus() }
        }
        interruptionObserver = NotificationCenter.default.addObserver(
            forName: AVAudioSession.interruptionNotification,
            object: nil,
            queue: .main
        ) { [weak self] notification in
            let shouldResume = (notification.userInfo?[AVAudioSessionInterruptionOptionKey] as? UInt)
                .map { AVAudioSession.InterruptionOptions(rawValue: $0).contains(.shouldResume) } ?? false
            let ended = (notification.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt) == AVAudioSession.InterruptionType.ended.rawValue
            MainActor.assumeIsolated {
                // A call or another app's audio paused the song; carry on once it's over.
                if ended && shouldResume { self?.play() }
            }
        }
    }

    // MARK: Transport

    func load(_ url: URL, startingAt startTime: TimeInterval = 0, volume: Double) {
        isActive = true
        // Owning the audio session is what lets the song play in the background and on the Lock Screen.
        try? AVAudioSession.sharedInstance().setActive(true)
        let item = AVPlayerItem(url: url)
        statusObservation = item.observe(\.status) { [weak self] item, _ in
            let failed = item.status == .failed
            DispatchQueue.main.async {
                if failed {
                    self?.onEvent?(.status(.failed(.download(String(localized: "This download can't be played. Remove it and download the song again.")))))
                }
            }
        }
        if let endObserver { NotificationCenter.default.removeObserver(endObserver) }
        endObserver = NotificationCenter.default.addObserver(
            forName: AVPlayerItem.didPlayToEndTimeNotification,
            object: item,
            queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, self.isActive else { return }
                self.onEvent?(.ended)
            }
        }
        player.replaceCurrentItem(with: item)
        player.volume = Float(volume)
        onEvent?(.status(.loading))
        if startTime > 0 {
            player.seek(to: CMTime(seconds: startTime, preferredTimescale: 600))
        }
        player.play()
    }

    func play() {
        guard isActive else { return }
        try? AVAudioSession.sharedInstance().setActive(true)
        player.play()
    }

    func pause() {
        player.pause()
    }

    func seek(to time: TimeInterval) {
        player.seek(to: CMTime(seconds: time, preferredTimescale: 600), toleranceBefore: .zero, toleranceAfter: .zero)
    }

    func setVolume(_ volume: Double) {
        player.volume = Float(volume)
    }

    /// Hands audio back to another player. The audio session stays as it is: the caller decides
    /// whether the next player needs it inactive.
    func stop() {
        guard isActive else { return }
        isActive = false
        player.pause()
        player.replaceCurrentItem(with: nil)
        statusObservation = nil
    }

    // MARK: Reporting

    private func reportControlStatus() {
        guard isActive, player.currentItem != nil else { return }
        switch player.timeControlStatus {
        case .playing:
            onEvent?(.status(.playing))
        case .waitingToPlayAtSpecifiedRate:
            onEvent?(.status(.buffering))
        case .paused:
            // The end of the song reports `.ended` on its own.
            guard !isAtEnd else { return }
            onEvent?(.status(.paused))
            reportProgress()
        @unknown default:
            break
        }
    }

    private var isAtEnd: Bool {
        guard let item = player.currentItem else { return false }
        let duration = item.duration.seconds
        return duration.isFinite && duration > 0 && item.currentTime().seconds >= duration - 0.25
    }

    private func reportProgress() {
        guard isActive, let item = player.currentItem else { return }
        let duration = item.duration.seconds
        onEvent?(.progress(current: player.currentTime().seconds, duration: duration.isFinite ? duration : 0))
    }
}
#else
/// The Mac app doesn't download, so it never plays from files; this stand-in keeps
/// `PlayerController` the same on both platforms.
final class LocalAudioEngine {
    enum Event {
        case status(PlayerController.Status)
        case progress(current: TimeInterval, duration: TimeInterval)
        case ended
    }

    var onEvent: ((Event) -> Void)?
    let isActive = false

    func load(_ url: URL, startingAt startTime: TimeInterval = 0, volume: Double) {}
    func play() {}
    func pause() {}
    func seek(to time: TimeInterval) {}
    func setVolume(_ volume: Double) {}
    func stop() {}
}
#endif
