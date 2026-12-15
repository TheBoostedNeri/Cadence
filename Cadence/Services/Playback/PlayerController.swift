import AVFoundation
import Foundation
import Observation
import WebKit
#if os(iOS)
import UIKit
#else
import AppKit
#endif

/// Owns the play queue and routes playback to the right service: the embedded YouTube player or
/// the system Apple Music player. A queue always plays through a single service.
///
/// YouTube's API policies require its player to stay visible while it plays, so by default YouTube
/// playback only runs while Now Playing is on screen and pauses when it is dismissed or the app goes
/// to the background. The experimental (unofficial) background-play setting lifts that for personal
/// use. Apple Music has no such limit and keeps playing.
@Observable
final class PlayerController {
    enum Status: Equatable {
        case idle
        case loading
        case buffering
        case playing
        case paused
        case ended
        case failed(AppError)
    }

    enum RepeatMode {
        case off
        /// Back to the first song after the last.
        case all
        /// The current song over and over.
        case one
    }

    private(set) var queue: [Track] = [] {
        didSet {
            // An album song found its video, or the song was switched to its other version.
            let old = currentIndex.flatMap { oldValue.indices.contains($0) ? oldValue[$0] : nil }
            if old != currentTrack { refreshSystemNowPlaying() }
        }
    }
    private(set) var currentIndex: Int? {
        didSet { if oldValue != currentIndex { refreshSystemNowPlaying() } }
    }
    private(set) var status: Status = .idle {
        didSet { if oldValue != status { refreshSystemNowPlaying() } }
    }
    private(set) var currentTime: TimeInterval = 0
    private(set) var duration: TimeInterval = 0 {
        didSet { if oldValue != duration { refreshSystemNowPlaying() } }
    }
    /// The YouTube player's own volume, from 0 to 1. The Mac sets it from the toolbar; iPhone and
    /// iPad leave it full and use the device volume.
    private(set) var volume = PlaybackPolicy.fullVolume
    private(set) var isShuffled = false
    private(set) var repeatMode = RepeatMode.off
    /// Like Apple Music's Autoplay: when the queue runs out, similar songs follow.
    private(set) var isAutoplayEnabled = false
    /// How many songs at the end of the queue Autoplay added. They wait after everything the
    /// user queued, and Up Next lists them in a section of their own.
    private(set) var autoplayCount = 0
    /// True while Autoplay looks for more songs.
    private(set) var isFindingAutoplayTracks = false
    var isNowPlayingPresented = false
    /// Now Playing's video views on screen, which hold the YouTube player while a music video
    /// plays. With none, the player plays from its hidden spot (see `MainTabView`). Counted from
    /// the views themselves, so the video stays put while Now Playing slides away.
    private var videoViewCount = 0 {
        didSet { applyVideoVisibility() }
    }
    var showsVideoInNowPlaying: Bool { videoViewCount > 0 }

    /// Called the first time each queued track actually starts playing.
    @ObservationIgnored var onTrackStarted: ((Track) -> Void)?
    /// Finds the YouTube video for an album song, which comes from Apple's catalog.
    @ObservationIgnored var matchYouTubeVideo: ((Track) async throws -> Track)?
    /// Finds a YouTube song's music video (`wantsVideo`), or a music video's audio.
    @ObservationIgnored var findOtherVersion: ((_ track: Track, _ wantsVideo: Bool) async throws -> Track)?
    /// True while the Song and Video switch looks for the other version.
    private(set) var isSwitchingVersion = false
    /// Finds catalog songs to play after `track` once the queue runs out: similar songs, and
    /// some more by the same artist.
    @ObservationIgnored var findAutoplayTracks: ((Track) async throws -> [Track])?
    @ObservationIgnored let webView: WKWebView

    @ObservationIgnored private let config: AppConfig
    @ObservationIgnored private let coordinator = PlayerWebViewCoordinator()
    @ObservationIgnored private let appleMusic = AppleMusicPlaybackEngine()
    /// Plays downloaded songs from their files.
    @ObservationIgnored private let localAudio = LocalAudioEngine()
    /// The downloaded audio of a video, when Downloads is on and the song is saved.
    @ObservationIgnored var downloadedAudio: ((String) -> URL?)?
    /// Whether the current YouTube song plays from its download rather than YouTube's player. It
    /// then needs no visible player, plays in the background, and shows its artwork, not video.
    private(set) var isPlayingDownload = false
    #if os(iOS)
    @ObservationIgnored private let systemNowPlaying = SystemNowPlaying()
    #endif
    @ObservationIgnored private var isPlayerReady = false
    @ObservationIgnored private var pageLoadFailed = false
    @ObservationIgnored private var pendingVideoID: String?
    /// Where the pending video starts; non-zero only when the player is rebuilt mid-song.
    @ObservationIgnored private var pendingStartTime: TimeInterval = 0
    @ObservationIgnored private var playWatchdog: Task<Void, Never>?
    /// Finding the current album song's YouTube video, before it can load.
    @ObservationIgnored private var matchTask: Task<Void, Never>?
    @ObservationIgnored private var autoplayTask: Task<Void, Never>?
    @ObservationIgnored private var didReportCurrentTrack = false
    /// The queue in its own order while shuffled, so turning shuffle off can put it back.
    @ObservationIgnored private var unshuffledQueue: [Track]?
    /// Where the user last seeked to, until the player confirms it got there.
    @ObservationIgnored private var pendingSeek: (target: TimeInterval, startedAt: Date)?

    init(config: AppConfig) {
        self.config = config
        volume = UserDefaults.standard.object(forKey: StorageKey.playerVolume) as? Double ?? PlaybackPolicy.fullVolume
        isAutoplayEnabled = UserDefaults.standard.bool(forKey: StorageKey.autoplay)
        let configuration = WKWebViewConfiguration()
        #if os(iOS)
        configuration.allowsInlineMediaPlayback = true
        configuration.allowsPictureInPictureMediaPlayback = false
        #endif
        configuration.mediaTypesRequiringUserActionForPlayback = []
        #if os(macOS)
        // Closing the Mac window hides it, and WebKit suspends a page whose window is hidden,
        // freezing the song mid-play. The player's page keeps running instead.
        configuration.preferences.inactiveSchedulingPolicy = .none
        #endif
        configuration.userContentController.add(coordinator, name: PlayerBridge.messageHandlerName)
        // Only matters with background play on; in the foreground the page is visible anyway.
        configuration.userContentController.addUserScript(WKUserScript(
            source: PlayerBridge.keepPageVisibleScript,
            injectionTime: .atDocumentStart,
            forMainFrameOnly: false
        ))
        configuration.userContentController.addUserScript(WKUserScript(
            source: PlayerBridge.systemMediaControlsScript,
            injectionTime: .atDocumentStart,
            forMainFrameOnly: false
        ))

        webView = WKWebView(frame: .zero, configuration: configuration)
        #if os(iOS)
        webView.isOpaque = false
        webView.backgroundColor = UIColor(Palette.playerBackground)
        webView.scrollView.isScrollEnabled = false
        webView.scrollView.contentInsetAdjustmentBehavior = .never
        #endif
        webView.navigationDelegate = coordinator
        webView.uiDelegate = coordinator
        #if DEBUG
        webView.isInspectable = true
        #endif

        coordinator.controller = self
        loadPlayerPage()
        #if os(iOS)
        // Music keeps playing with the silent switch on, and in the background when allowed.
        // Cadence never activates this session for YouTube: WebKit plays the video in its own
        // process with its own audio session, and on a real device activating this one interrupts
        // it, pausing the song.
        try? AVAudioSession.sharedInstance().setCategory(.playback, mode: .default)
        #endif
        appleMusic.onEvent = { [weak self] event in
            self?.handleAppleMusic(event)
        }
        localAudio.onEvent = { [weak self] event in
            self?.handleLocalAudio(event)
        }
    }

    // MARK: State

    var currentTrack: Track? {
        guard let currentIndex, queue.indices.contains(currentIndex) else { return nil }
        return queue[currentIndex]
    }

    var isPlaying: Bool { status == .playing || status == .buffering }
    var hasNext: Bool {
        guard let currentIndex else { return false }
        return currentIndex + 1 < queue.count || (repeatMode == .all && supportsShuffleAndRepeat)
    }
    var hasPrevious: Bool { currentIndex != nil }

    private var isAppleMusicQueue: Bool { currentTrack?.source == .appleMusic }

    /// Shuffle and repeat work on YouTube queues; the system Apple Music player keeps its own order.
    var supportsShuffleAndRepeat: Bool { currentTrack != nil && !isAppleMusicQueue }
    /// Up Next can be reordered and trimmed on YouTube queues, for the same reason.
    var canEditQueue: Bool { supportsShuffleAndRepeat }

    /// Experimental and unofficial: keep YouTube playing with the app in the background or the
    /// phone locked. Breaks YouTube's API Terms, so it's off unless turned on in Settings.
    /// (YouTube also plays with Now Playing closed while the app is on screen, which breaks the
    /// same terms' rule that its player stays visible.)
    private var isYouTubeBackgroundPlayEnabled: Bool {
        UserDefaults.standard.bool(forKey: StorageKey.youtubeBackgroundPlay)
    }

    /// Whether the user wants music playing. Unlike `status`, only the user's own play and pause
    /// change it, so a pause iOS forces on the app can be told apart and undone.
    @ObservationIgnored private var isPlaybackIntended = false
    /// When the app went to the background; nil while it's on screen.
    @ObservationIgnored private var backgroundedAt: Date?
    /// When something that makes WebKit pause video last happened: leaving the screen, or the
    /// player moving into its hidden spot.
    @ObservationIgnored private var systemPauseWindowStart: Date?

    /// Where Autoplay's songs start: after the user's songs, and never before the next song.
    private var autoplayStart: Int {
        guard let currentIndex else { return queue.count }
        return max(currentIndex + 1, queue.count - autoplayCount)
    }

    /// The songs the user queued after this one.
    var upcoming: [QueueItem] {
        guard let currentIndex else { return [] }
        return queueItems(in: (currentIndex + 1)..<autoplayStart, limit: PlaybackPolicy.upNextPreviewLimit)
    }

    /// The songs Autoplay will play once the user's run out.
    var autoplayUpcoming: [QueueItem] {
        guard currentIndex != nil else { return [] }
        return queueItems(in: autoplayStart..<queue.count, limit: PlaybackPolicy.autoplayPreviewLimit)
    }

    private func queueItems(in range: Range<Int>, limit: Int) -> [QueueItem] {
        let end = min(range.upperBound, range.lowerBound + limit)
        guard range.lowerBound < end else { return [] }
        // Copies are counted across the whole queue, so the same song in both sections keeps
        // distinct identities.
        var copiesSeen: [Track.ID: Int] = [:]
        for index in queue.indices where index < range.lowerBound {
            copiesSeen[queue[index].id, default: 0] += 1
        }
        return (range.lowerBound..<end).map { index in
            let track = queue[index]
            let copy = copiesSeen[track.id, default: 0]
            copiesSeen[track.id] = copy + 1
            return QueueItem(id: "\(track.id)#\(copy)", index: index, track: track)
        }
    }

    /// Autoplay songs that have started playing become ordinary history, so the count covers
    /// only those still ahead. Edits call this first, keeping Autoplay's songs at the end.
    private func settleAutoplay() {
        guard let currentIndex else { return }
        autoplayCount = min(autoplayCount, queue.count - (currentIndex + 1))
    }

    // MARK: Queue

    /// Replaces the queue and starts playing, leaving Now Playing closed: the song shows in the
    /// mini player. A mixed list (like Recents) is narrowed to songs from the tapped song's service.
    func play(_ tracks: [Track], startingAt index: Int = 0) {
        guard tracks.indices.contains(index) else { return }
        let source = tracks[index].source
        queue = tracks.filter { $0.source == source }
        autoplayCount = 0
        var start = tracks[..<index].filter { $0.source == source }.count
        unshuffledQueue = nil
        if isShuffled && source != .appleMusic {
            // Shuffle carries over, like Apple Music: the chosen song, then the rest in any order.
            unshuffledQueue = queue
            var rest = queue
            let chosen = rest.remove(at: start)
            queue = [chosen] + rest.shuffled()
            start = 0
        }
        if source == .appleMusic {
            cancelMatch()
            evaluate(PlayerBridge.pause)
            if isPlayingDownload {
                isPlayingDownload = false
                localAudio.stop()
            }
            // Let the system Apple Music player own audio.
            releaseAudioSession()
            prepareForTrack(at: start)
            appleMusic.start(queue: queue, at: start)
        } else {
            appleMusic.stop()
            load(index: start)
        }
    }

    func playNext(_ track: Track) {
        guard let currentIndex, currentTrack?.source == track.source else {
            play([track])
            return
        }
        settleAutoplay()
        queue.insert(track, at: currentIndex + 1)
        if isAppleMusicQueue { appleMusic.insertNext(track) }
        // Turning shuffle off keeps it next.
        if let original = unshuffledQueue, let position = indexInUnshuffledQueue(of: queue[currentIndex]) {
            unshuffledQueue?.insert(track, at: min(position + 1, original.count))
        }
    }

    /// Adds `track` after everything queued and before Autoplay's songs, or plays it when
    /// nothing from its service is.
    func playLast(_ track: Track) {
        guard currentIndex != nil, currentTrack?.source == track.source else {
            play([track])
            return
        }
        settleAutoplay()
        let position = queue.count - autoplayCount
        queue.insert(track, at: position)
        if let original = unshuffledQueue {
            unshuffledQueue?.insert(track, at: original.count - autoplayCount)
        }
        if isAppleMusicQueue { appleMusic.insert(track, at: position) }
    }

    /// Reorders the user's songs in Up Next. Offsets count from the song after this one, as
    /// `upcoming` lists them.
    func moveUpNext(fromOffsets offsets: IndexSet, toOffset destination: Int) {
        guard canEditQueue, let currentIndex else { return }
        settleAutoplay()
        let first = currentIndex + 1
        queue.move(fromOffsets: IndexSet(offsets.map { $0 + first }), toOffset: destination + first)
    }

    /// Takes songs out of Up Next. Offsets count from the song after this one.
    func removeUpNext(atOffsets offsets: IndexSet) {
        guard canEditQueue, let currentIndex else { return }
        settleAutoplay()
        for index in offsets.map({ $0 + currentIndex + 1 }).sorted(by: >) where queue.indices.contains(index) {
            if index >= autoplayStart { autoplayCount -= 1 }
            let removed = queue.remove(at: index)
            if let position = indexInUnshuffledQueue(of: removed) {
                unshuffledQueue?.remove(at: position)
            }
        }
    }

    /// Moves a queued song up to play right after this one. An Autoplay song becomes one of the
    /// user's.
    func playNext(queuedAt index: Int) {
        guard canEditQueue, let currentIndex, index > currentIndex else { return }
        settleAutoplay()
        if index >= autoplayStart { autoplayCount -= 1 }
        queue.move(fromOffsets: [index], toOffset: currentIndex + 1)
    }

    /// Empties the user's part of Up Next; the current song plays on, and Autoplay after it.
    func clearUpNext() {
        guard canEditQueue, let currentIndex else { return }
        settleAutoplay()
        let cleared = queue[(currentIndex + 1)..<autoplayStart]
        queue.removeSubrange((currentIndex + 1)..<autoplayStart)
        for track in cleared {
            if let position = indexInUnshuffledQueue(of: track) {
                unshuffledQueue?.remove(at: position)
            }
        }
    }

    /// Shuffles the songs after this one, or puts them back in order, carrying on with this song.
    func toggleShuffle() {
        guard supportsShuffleAndRepeat, let currentIndex else { return }
        let current = queue[currentIndex]
        if let original = unshuffledQueue {
            unshuffledQueue = nil
            isShuffled = false
            guard let position = indexInUnshuffledQueue(of: current) else { return }
            queue = original
            // The song may have found its YouTube video since the order was saved.
            queue[position] = current
            self.currentIndex = position
        } else {
            settleAutoplay()
            unshuffledQueue = queue
            isShuffled = true
            // Autoplay's songs stay after the user's, in their own order, like Apple Music.
            queue = Array(queue[...currentIndex]) + queue[(currentIndex + 1)..<autoplayStart].shuffled()
                + queue[autoplayStart...]
        }
    }

    func toggleAutoplay() {
        isAutoplayEnabled.toggle()
        UserDefaults.standard.set(isAutoplayEnabled, forKey: StorageKey.autoplay)
        if isAutoplayEnabled {
            extendQueueForAutoplayIfNeeded()
        } else {
            removeAutoplayTracks()
        }
    }

    /// Keeps a few Autoplay songs waiting after the user's, so Up Next shows what plays once
    /// they run out, and tops them up as they're played. Repeating the queue already keeps it going.
    private func extendQueueForAutoplayIfNeeded() {
        guard isAutoplayEnabled, repeatMode == .off, autoplayTask == nil,
              currentIndex != nil, let seed = queue.last, let findAutoplayTracks
        else { return }
        settleAutoplay()
        guard autoplayCount < PlaybackPolicy.autoplayRefillThreshold else { return }
        isFindingAutoplayTracks = true
        autoplayTask = Task {
            defer {
                autoplayTask = nil
                isFindingAutoplayTracks = false
            }
            guard let found = try? await findAutoplayTracks(seed) else { return }
            appendAutoplayTracks(found, after: seed)
        }
    }

    /// Turning Autoplay off takes out the songs it added that haven't played yet.
    private func removeAutoplayTracks() {
        autoplayTask?.cancel()
        autoplayTask = nil
        isFindingAutoplayTracks = false
        settleAutoplay()
        guard autoplayCount > 0 else { return }
        if isAppleMusicQueue {
            // The system player's queue can't drop songs, so they play on; they're simply no
            // longer marked as Autoplay's.
            autoplayCount = 0
            return
        }
        queue.removeLast(autoplayCount)
        if let original = unshuffledQueue {
            unshuffledQueue = Array(original.dropLast(autoplayCount))
        }
        autoplayCount = 0
    }

    private func appendAutoplayTracks(_ candidates: [Track], after seed: Track) {
        // Something else was queued meanwhile, so the queue no longer ends here.
        guard queue.last == seed else { return }
        let queuedIDs = Set(queue.compactMap(\.catalogSongID))
        let queuedSongs = Set(queue.map(Self.songKey))
        let fresh = candidates
            .filter { !queuedIDs.contains($0.id) && !queuedSongs.contains(Self.songKey($0)) }
            .prefix(PlaybackPolicy.autoplayBatchSize)
        guard !fresh.isEmpty else { return }
        // Apple Music songs play as they are in an Apple Music queue; anywhere else through YouTube.
        let playable = isAppleMusicQueue ? Array(fresh) : fresh.map(\.forYouTubePlayback)
        settleAutoplay()
        queue += playable
        unshuffledQueue? += playable
        autoplayCount += playable.count
        if isAppleMusicQueue { playable.forEach(appleMusic.append) }
    }

    /// The song's name without "(feat. X)" or "(Official Video)", to spot one already queued,
    /// whether it's a catalog song or a YouTube video.
    private static func songKey(_ track: Track) -> String {
        let title = track.catalogSongID == nil ? SongQuery(track: track).title : track.title
        return SongTitle.removingBracketedText(from: title).trimmingCharacters(in: .whitespaces).lowercased()
    }

    /// Off, then the whole queue, then just this song, like Apple Music.
    func cycleRepeatMode() {
        guard supportsShuffleAndRepeat else { return }
        switch repeatMode {
        case .off: repeatMode = .all
        case .all: repeatMode = .one
        case .one: repeatMode = .off
        }
        // Back to playing through once: Autoplay can carry on from the end again.
        if repeatMode == .off { extendQueueForAutoplayIfNeeded() }
    }

    /// Where `track` sits in the unshuffled order; an album song counts once it has its video.
    private func indexInUnshuffledQueue(of track: Track) -> Int? {
        unshuffledQueue?.firstIndex { candidate in
            candidate.id == track.id || (candidate.catalogSongID != nil && candidate.catalogSongID == track.catalogSongID)
        }
    }

    func jump(to index: Int) {
        guard queue.indices.contains(index) else { return }
        if isAppleMusicQueue {
            prepareForTrack(at: index)
            appleMusic.start(queue: queue, at: index)
        } else {
            load(index: index)
        }
    }

    func next() {
        guard let currentIndex, hasNext else { return }
        if isAppleMusicQueue {
            appleMusic.skipToNext()
        } else {
            // Past the last song only when repeating the queue.
            load(index: currentIndex + 1 < queue.count ? currentIndex + 1 : 0)
        }
    }

    func previous() {
        guard let currentIndex else { return }
        if isAppleMusicQueue {
            appleMusic.skipToPrevious()
        } else if currentTime > PlaybackPolicy.restartThreshold || currentIndex == 0 {
            seek(to: 0)
        } else {
            load(index: currentIndex - 1)
        }
    }

    // MARK: Transport

    func togglePlayPause() {
        isPlaying ? pause() : resume()
    }

    /// Resumes, replays or retries the current track.
    func resume() {
        guard let currentIndex else { return }
        if isAppleMusicQueue {
            switch status {
            case .ended, .failed, .idle:
                appleMusic.start(queue: queue, at: currentIndex)
            default:
                appleMusic.play()
            }
            return
        }
        isPlaybackIntended = true
        switch status {
        case .ended, .failed, .idle:
            load(index: currentIndex)
        default:
            if isPlayingDownload {
                localAudio.play()
            } else {
                requestPlay()
            }
        }
    }

    /// Stops and clears what's playing: the song, the rest of the queue and Autoplay's songs,
    /// so nothing shows as playing until something's played again.
    func stop() {
        isPlaybackIntended = false
        cancelMatch()
        autoplayTask?.cancel()
        autoplayTask = nil
        isFindingAutoplayTracks = false
        playWatchdog?.cancel()
        playWatchdog = nil
        if isAppleMusicQueue {
            appleMusic.stop()
        } else {
            evaluate(PlayerBridge.pause)
        }
        stopDownloadPlayback()
        pendingVideoID = nil
        pendingStartTime = 0
        unshuffledQueue = nil
        autoplayCount = 0
        didReportCurrentTrack = false
        currentIndex = nil
        queue = []
        status = .idle
        currentTime = 0
        duration = 0
    }

    func pause() {
        isPlaybackIntended = false
        if isAppleMusicQueue {
            appleMusic.pause()
            return
        }
        if isPlayingDownload {
            localAudio.pause()
            return
        }
        switch status {
        case .playing, .buffering, .loading:
            evaluate(PlayerBridge.pause)
        default:
            break
        }
    }

    /// Swaps the song for its music video, or the video for the song, like YouTube Music's Song
    /// and Video switch. It takes the song's place in the queue and carries on from the same
    /// moment. Throws `noOtherVersion` when YouTube has no such version.
    func switchVersion(toVideo wantsVideo: Bool) async throws {
        guard let index = currentIndex, let track = currentTrack, track.hasOtherVersions,
              let findOtherVersion, !isSwitchingVersion
        else { return }
        isSwitchingVersion = true
        defer { isSwitchingVersion = false }
        let version = try await findOtherVersion(track, wantsVideo)
        // Another song may have started while it was found.
        guard currentIndex == index, queue.indices.contains(index), queue[index] == track else { return }
        let position = min(currentTime, version.duration ?? currentTime)
        queue[index] = version
        if let unshuffledIndex = indexInUnshuffledQueue(of: track) {
            unshuffledQueue?[unshuffledIndex] = version
        }
        load(index: index, startingAt: position)
        // The same play carries on, so history keeps just the version the user picked.
        didReportCurrentTrack = true
    }

    func seek(to time: TimeInterval) {
        currentTime = time
        pendingSeek = (time, .now)
        refreshSystemNowPlaying()
        if isAppleMusicQueue {
            appleMusic.seek(to: time)
        } else if isPlayingDownload {
            localAudio.seek(to: time)
        } else {
            evaluate(PlayerBridge.seek(to: time))
        }
    }

    func presentNowPlaying() {
        guard currentTrack != nil else { return }
        isNowPlayingPresented = true
    }

    func videoViewDidAppear() {
        videoViewCount += 1
    }

    func videoViewDidDisappear() {
        videoViewCount = max(videoViewCount - 1, 0)
    }

    /// The video only renders while Now Playing shows it.
    private func applyVideoVisibility() {
        let hidden = !showsVideoInNowPlaying
        #if os(macOS)
        guard !hidden, isPlayerReady else {
            evaluate(PlayerBridge.setVideoHidden(hidden))
            return
        }
        webView.evaluateJavaScript(PlayerBridge.setVideoHidden(false)) { [weak self] _, _ in
            self?.redrawVideo()
        }
        #else
        evaluate(PlayerBridge.setVideoHidden(hidden))
        #endif
    }

    #if os(macOS)
    /// On the Mac, a video shown again after being hidden or moved, as when a song switches to
    /// its music video, stays black until WebKit redraws it, which otherwise only happens when
    /// the window is minimized and restored. Briefly resizing the player makes it redraw now.
    private func redrawVideo() {
        guard webView.window != nil, let superview = webView.superview else { return }
        let bounds = superview.bounds
        guard bounds.width > 1, bounds.height > 1 else { return }
        webView.frame = bounds.insetBy(dx: 0, dy: 0.5)
        DispatchQueue.main.async { [weak self] in
            guard let self, self.webView.superview === superview else { return }
            self.webView.frame = superview.bounds
        }
    }
    #endif

    func setVolume(_ newVolume: Double) {
        volume = newVolume
        UserDefaults.standard.set(newVolume, forKey: StorageKey.playerVolume)
        evaluate(PlayerBridge.setVolume(newVolume))
        localAudio.setVolume(newVolume)
    }

    /// A fresh player page starts at full volume with the video showing.
    private func configureNewPlayer() {
        isPlayerReady = true
        applyVideoVisibility()
        evaluate(PlayerBridge.setVolume(volume))
    }

    func handleAppDidEnterBackground() {
        backgroundedAt = .now
        systemPauseWindowStart = .now
        guard usesWebPlayer else { return }
        guard isYouTubeBackgroundPlayEnabled else {
            pause()
            return
        }
        // iOS may already have paused the video before the app was reported as backgrounded.
        if isPlaybackIntended && !isPlaying {
            resumeAfterSystemPause()
        }
    }

    /// The player moved between Now Playing's video and its hidden spot, as a music video's
    /// Now Playing opens or closes, or a song and a video take turns. WebKit pauses video that
    /// briefly leaves the screen, so treat a pause right after this as WebKit's, not the user's.
    func webViewDidMove() {
        applyVideoVisibility()
        guard usesWebPlayer, isPlaybackAllowed else { return }
        systemPauseWindowStart = .now
        if isPlaybackIntended && status == .paused {
            resumeAfterSystemPause()
        }
    }

    func handleAppDidBecomeActive() {
        backgroundedAt = nil
        // Pauses from Control Center while the app was on screen count as the user's.
        if usesWebPlayer {
            isPlaybackIntended = isPlaying || status == .loading
        }
    }

    /// Whether the current song plays in YouTube's player, with its rules on staying visible.
    private var usesWebPlayer: Bool {
        currentTrack?.requiresVisiblePlayer == true && !isPlayingDownload
    }

    /// YouTube plays while the app is on screen, Now Playing open or not, and in the background
    /// only under background play.
    private var isPlaybackAllowed: Bool { backgroundedAt == nil || isYouTubeBackgroundPlayEnabled }

    /// A pause this soon after leaving the screen or moving the player comes from WebKit, not the user.
    private var isInSystemPauseWindow: Bool {
        guard let systemPauseWindowStart else { return false }
        return Date.now.timeIntervalSince(systemPauseWindowStart) < PlaybackPolicy.backgroundPauseWindow
    }

    /// WebKit pauses web video when it leaves the screen. With background play on, start it again,
    /// retrying briefly in case the first attempt lands before WebKit has finished pausing.
    /// The background task keeps the app awake until WebKit's playback takes over.
    private func resumeAfterSystemPause() {
        let backgroundTask = AppActivity.beginBackgroundTask()
        Task {
            for attempt in 0..<PlaybackPolicy.backgroundResumeAttempts {
                // The first try goes out at once to keep the silence short.
                if attempt > 0 {
                    try? await Task.sleep(for: PlaybackPolicy.backgroundResumeDelay)
                }
                guard isPlaybackIntended, !isPlaying else { break }
                evaluate(PlayerBridge.play)
            }
            AppActivity.endBackgroundTask(backgroundTask)
        }
    }

    /// Plays, and with background play on, rebuilds the player if WebKit ignores the request.
    private func requestPlay() {
        evaluate(PlayerBridge.play)
        guard isYouTubeBackgroundPlayEnabled else { return }
        playWatchdog?.cancel()
        playWatchdog = Task {
            try? await Task.sleep(for: PlaybackPolicy.playStartTimeout)
            guard !Task.isCancelled else { return }
            rebuildPlayerIfStalled()
        }
    }

    /// Background play can leave WebKit believing iOS still has the video paused. It then ignores
    /// the app's requests to play, though the system's own controls still work. A fresh player
    /// page starts clean, and the song carries on from the same moment.
    private func rebuildPlayerIfStalled() {
        guard isPlaybackIntended, status == .paused, AppActivity.isActive, usesWebPlayer,
              let currentTrack,
              PlayerBridge.isValidVideoID(currentTrack.id) else { return }
        pendingVideoID = currentTrack.id
        pendingStartTime = currentTime
        status = .loading
        loadPlayerPage()
    }

    // MARK: Apple Music

    private func prepareForTrack(at index: Int) {
        currentIndex = index
        currentTime = 0
        pendingSeek = nil
        duration = queue[index].duration ?? 0
        didReportCurrentTrack = false
    }

    private func handleAppleMusic(_ event: AppleMusicPlaybackEngine.Event) {
        switch event {
        case .status(let newStatus):
            status = newStatus
            if newStatus == .playing { reportTrackStartIfNeeded() }
        case .progress(let current, let total):
            applyReportedPosition(current, duration: total)
        case .currentIndex(let index):
            guard index != currentIndex, queue.indices.contains(index) else { return }
            prepareForTrack(at: index)
            if status == .playing { reportTrackStartIfNeeded() }
        }
    }

    /// Players keep reporting the old position for a moment after a seek; accepting those would
    /// snap the scrubber and lyrics back before they jump forward. Reports are ignored until the
    /// player reaches the seek target, or a short timeout passes.
    private func applyReportedPosition(_ position: TimeInterval, duration total: TimeInterval) {
        if total.isFinite && total > 0 { duration = total }
        guard position.isFinite, position >= 0 else { return }
        if let pendingSeek {
            let hasCaughtUp = abs(position - pendingSeek.target) <= PlaybackPolicy.seekTolerance
            let hasTimedOut = Date.now.timeIntervalSince(pendingSeek.startedAt) > PlaybackPolicy.seekSettleTimeout
            guard hasCaughtUp || hasTimedOut else { return }
            self.pendingSeek = nil
        }
        currentTime = position
        #if os(iOS)
        if systemNowPlaying.playerReported(elapsed: position) { refreshSystemNowPlaying() }
        #endif
    }

    // MARK: System Now Playing

    /// Keeps the Lock Screen, Dynamic Island and Control Center on the current song.
    private func refreshSystemNowPlaying() {
        #if os(iOS)
        systemNowPlaying.update(
            track: currentTrack,
            isPlaying: isPlaying,
            elapsed: currentTime,
            duration: duration,
            commands: SystemNowPlaying.Commands(
                play: { [weak self] in self?.resume() },
                pause: { [weak self] in self?.pause() },
                togglePlayPause: { [weak self] in self?.togglePlayPause() },
                next: { [weak self] in self?.next() },
                previous: { [weak self] in self?.previous() },
                seek: { [weak self] in self?.seek(to: $0) }
            )
        )
        #endif
    }

    private func reportTrackStartIfNeeded() {
        guard !didReportCurrentTrack, let currentTrack else { return }
        didReportCurrentTrack = true
        onTrackStarted?(currentTrack)
        extendQueueForAutoplayIfNeeded()
    }

    // MARK: Loading

    private func load(index: Int, startingAt startTime: TimeInterval = 0) {
        prepareForTrack(at: index)
        if startTime > 0 {
            // Like a seek, so the new video's first reports from zero don't snap the lyrics back.
            currentTime = startTime
            pendingSeek = (startTime, .now)
        }
        cancelMatch()

        let track = queue[index]
        if track.needsYouTubeMatch {
            // The previous download stops while the video is found; the YouTube player's
            // previous video carries on as before.
            if isPlayingDownload { localAudio.pause() }
            status = .loading
            isPlaybackIntended = true
            pendingVideoID = nil
            matchTask = Task { await loadMatch(for: track, at: index) }
            return
        }
        let videoID = track.id
        guard PlayerBridge.isValidVideoID(videoID) else {
            status = .failed(.playback(.invalidVideo))
            return
        }
        if let file = downloadedAudio?(videoID) {
            evaluate(PlayerBridge.pause)
            pendingVideoID = nil
            isPlayingDownload = true
            status = .loading
            isPlaybackIntended = true
            localAudio.load(file, startingAt: startTime, volume: volume)
            return
        }
        stopDownloadPlayback()
        status = .loading
        isPlaybackIntended = true
        if isPlayerReady {
            evaluate(PlayerBridge.load(
                videoID: videoID,
                autoplay: isPlaybackAllowed,
                startingAt: startTime
            ))
        } else {
            pendingVideoID = videoID
            pendingStartTime = startTime
            if pageLoadFailed { loadPlayerPage() }
        }
    }

    /// Album songs come from Apple's catalog, so their YouTube video is found first. The match
    /// takes the song's place in the queue, so it's only looked up once.
    private func loadMatch(for track: Track, at index: Int) async {
        // Keeps the app awake between album songs while it plays in the background.
        let backgroundTask = AppActivity.beginBackgroundTask()
        defer { AppActivity.endBackgroundTask(backgroundTask) }
        let match: Track
        do {
            guard let matchYouTubeVideo else { throw AppError.playback(.noYouTubeMatch) }
            match = try await matchYouTubeVideo(track)
        } catch {
            // A cancelled search means another song took over.
            guard !Task.isCancelled else { return }
            matchTask = nil
            status = .failed(AppError(error))
            return
        }
        guard !Task.isCancelled else { return }
        matchTask = nil
        guard currentIndex == index, queue.indices.contains(index), queue[index] == track else { return }
        queue[index] = match
        load(index: index)
    }

    private func cancelMatch() {
        matchTask?.cancel()
        matchTask = nil
    }

    /// While the next song's video is being found, the previous video's events are stale.
    private var isFindingVideo: Bool { matchTask != nil }

    private func loadPlayerPage() {
        isPlayerReady = false
        pageLoadFailed = false
        webView.loadHTMLString(PlayerBridge.html(origin: config.playerOrigin), baseURL: config.playerOrigin)
    }

    private func evaluate(_ script: String) {
        guard isPlayerReady else { return }
        webView.evaluateJavaScript(script, completionHandler: nil)
    }

    // MARK: Player events

    fileprivate func handleMessage(_ body: Any) {
        guard let message = PlayerBridge.Message(body: body) else { return }
        // While Apple Music or a download plays, the idle YouTube player's events must not touch
        // shared state.
        if isAppleMusicQueue || isPlayingDownload {
            if case .ready = message {
                configureNewPlayer()
            }
            return
        }
        switch message {
        case .ready:
            configureNewPlayer()
            if let pendingVideoID {
                self.pendingVideoID = nil
                evaluate(PlayerBridge.load(
                    videoID: pendingVideoID,
                    autoplay: isPlaybackAllowed,
                    startingAt: pendingStartTime
                ))
                pendingStartTime = 0
            }
        case .stateChange(let state):
            guard !isFindingVideo else { return }
            handle(state)
        case .progress(let current, let total):
            guard !isFindingVideo else { return }
            applyReportedPosition(current, duration: total)
        case .error(let code):
            guard !isFindingVideo else { return }
            status = .failed(.playback(PlaybackFailure(youtubeErrorCode: code)))
        case .apiLoadFailed:
            markPageFailed(with: .offline)
        case .previousTrack:
            previous()
        case .nextTrack:
            next()
        }
    }

    fileprivate func handlePageFailure() {
        markPageFailed(with: .playback(.playerStopped))
    }

    private func markPageFailed(with error: AppError) {
        isPlayerReady = false
        pageLoadFailed = true
        if currentIndex != nil {
            pendingVideoID = nil
            status = .failed(error)
        }
    }

    private func handle(_ state: PlayerBridge.State) {
        switch state {
        case .unstarted:
            break
        case .buffering:
            status = .buffering
        case .playing:
            guard isPlaybackAllowed else {
                // Without background play, never keep playing once the app has left the screen.
                evaluate(PlayerBridge.pause)
                return
            }
            isPlaybackIntended = true
            let wasPlaying = status == .playing
            status = .playing
            reportTrackStartIfNeeded()
            #if os(macOS)
            // The video's first frames come after it was shown, and can stay black too.
            if !wasPlaying && showsVideoInNowPlaying { redrawVideo() }
            #endif
        case .paused, .cued:
            status = .paused
            if isPlaybackIntended && isInSystemPauseWindow && isPlaybackAllowed {
                resumeAfterSystemPause()
            } else if isYouTubeBackgroundPlayEnabled && backgroundedAt != nil {
                // Paused later from the Lock Screen or Control Center: respect it.
                isPlaybackIntended = false
            }
        case .ended:
            trackDidEnd()
        }
    }

    /// Plays the song again under Repeat One, or moves on.
    private func trackDidEnd() {
        status = .ended
        if repeatMode == .one, let currentIndex {
            load(index: currentIndex)
        } else if hasNext {
            next()
        }
    }

    // MARK: Downloads

    private func handleLocalAudio(_ event: LocalAudioEngine.Event) {
        guard isPlayingDownload, !isFindingVideo else { return }
        switch event {
        case .status(let newStatus):
            status = newStatus
            if newStatus == .playing { reportTrackStartIfNeeded() }
        case .progress(let current, let total):
            applyReportedPosition(current, duration: total)
        case .ended:
            trackDidEnd()
        }
    }

    /// Hands audio back from a download to YouTube's player.
    private func stopDownloadPlayback() {
        guard isPlayingDownload else { return }
        isPlayingDownload = false
        localAudio.stop()
        // WebKit plays video with its own audio session, and an active one here interrupts it.
        releaseAudioSession()
    }

    /// Lets another player own audio: the system Apple Music player, or WebKit's.
    private func releaseAudioSession() {
        #if os(iOS)
        if #available(iOS 27.0, *) {
            AVAudioSession.sharedInstance().deactivate(options: .notifyOthersOnDeactivation) { _, _ in }
        } else {
            // The synchronous call can block, so keep it off the main thread.
            Task.detached {
                try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation)
            }
        }
        #endif
    }
}

/// Bridges WebKit callbacks without the user content controller retaining `PlayerController`.
private final class PlayerWebViewCoordinator: NSObject, WKScriptMessageHandler, WKNavigationDelegate, WKUIDelegate {
    weak var controller: PlayerController?

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        controller?.handleMessage(message.body)
    }

    /// Keeps the player page in place; links inside the player (e.g. the YouTube logo) open in YouTube.
    func webView(_ webView: WKWebView, decidePolicyFor navigationAction: WKNavigationAction) async -> WKNavigationActionPolicy {
        guard navigationAction.targetFrame?.isMainFrame == true,
              navigationAction.navigationType == .linkActivated,
              let url = navigationAction.request.url
        else { return .allow }
        await AppActivity.open(url)
        return .cancel
    }

    func webView(
        _ webView: WKWebView,
        createWebViewWith configuration: WKWebViewConfiguration,
        for navigationAction: WKNavigationAction,
        windowFeatures: WKWindowFeatures
    ) -> WKWebView? {
        if let url = navigationAction.request.url {
            Task { await AppActivity.open(url) }
        }
        return nil
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: any Error) {
        controller?.handlePageFailure()
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        controller?.handlePageFailure()
    }
}

/// The app-level calls the player needs, which differ between UIKit and AppKit.
private enum AppActivity {
    #if os(iOS)
    typealias BackgroundTask = UIBackgroundTaskIdentifier

    static var isActive: Bool { UIApplication.shared.applicationState == .active }

    static func beginBackgroundTask() -> BackgroundTask { UIApplication.shared.beginBackgroundTask() }

    static func endBackgroundTask(_ task: BackgroundTask) { UIApplication.shared.endBackgroundTask(task) }

    static func open(_ url: URL) async { await UIApplication.shared.open(url) }
    #else
    /// Mac apps keep running in the background, so there's nothing to hold open.
    struct BackgroundTask {}

    static var isActive: Bool { NSApplication.shared.isActive }

    static func beginBackgroundTask() -> BackgroundTask { BackgroundTask() }

    static func endBackgroundTask(_ task: BackgroundTask) {}

    static func open(_ url: URL) async { NSWorkspace.shared.open(url) }
    #endif
}
