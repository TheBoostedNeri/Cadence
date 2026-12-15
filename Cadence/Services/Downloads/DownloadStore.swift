import Foundation
import Observation
import SwiftData
#if os(iOS)
import UIKit
#endif

/// Where a song stands with Downloads.
nonisolated enum DownloadState: Equatable, Sendable {
    case none
    case queued
    /// The fraction saved so far.
    case downloading(Double)
    case downloaded
    case failed(AppError)
}

/// Experimental and unofficial: saves YouTube songs on this iPhone or iPad for offline
/// listening. YouTube's API Terms don't allow it, so it's off unless turned on in Settings,
/// and it's for personal use only. The Mac app doesn't download.
///
/// Songs download one at a time. The audio and artwork are files in Application Support,
/// excluded from backups; `DownloadedSong` records what's there.
@Observable
final class DownloadStore {
    /// Songs queued, downloading or failed in this session, by the ID they were asked for with.
    private(set) var activity: [Track.ID: DownloadState] = [:]
    /// Video IDs of the downloaded songs.
    private(set) var downloadedVideoIDs: Set<String> = []
    /// Video IDs of downloaded album songs by their Apple catalog song ID.
    private(set) var videoIDsByCatalogID: [String: String] = [:]
    private(set) var totalBytes: Int64 = 0
    /// The first download failure since the last one was shown, for an alert. One is enough:
    /// a playlist's songs usually fail for the same reason.
    var failure: AppError?

    /// Finds the YouTube video for an album song before it downloads.
    @ObservationIgnored var matchYouTubeVideo: ((Track) async throws -> Track)?
    /// Looks up lyrics once while downloading, so they show offline too.
    @ObservationIgnored var findLyrics: ((Track) async -> Lyrics?)?

    @ObservationIgnored private let context: ModelContext
    @ObservationIgnored private var pending: [Track] = []
    @ObservationIgnored private var worker: Task<Void, Never>?

    init(context: ModelContext) {
        self.context = context
        reloadIndex()
    }

    /// Only the iPhone and iPad apps download.
    static var isSupported: Bool {
        #if os(iOS)
        true
        #else
        false
        #endif
    }

    /// Whether Downloads is on in Settings. Views read the setting with `@AppStorage` instead,
    /// so they update when it changes.
    var isEnabled: Bool {
        Self.isSupported && UserDefaults.standard.bool(forKey: StorageKey.downloads)
    }

    /// Only YouTube songs download; Apple Music's are downloaded in the Music app.
    func canDownload(_ track: Track) -> Bool {
        Self.isSupported && track.source == .youtube
    }

    func state(for track: Track) -> DownloadState {
        if let videoID = videoID(for: track), downloadedVideoIDs.contains(videoID) { return .downloaded }
        return activity[track.id] ?? .none
    }

    /// The saved audio of a video, if it's downloaded.
    func audioFile(forVideoID videoID: String) -> URL? {
        guard downloadedVideoIDs.contains(videoID) else { return nil }
        let url = Self.fileURL(named: Self.audioFileName(forVideoID: videoID))
        return FileManager.default.fileExists(atPath: url.path) ? url : nil
    }

    /// A downloaded song ready to play, with its artwork read from the saved image so it shows offline.
    func playableTrack(for song: DownloadedSong) -> Track? {
        guard let track = song.track else { return nil }
        guard let artworkFileName = song.artworkFileName else { return track }
        let artworkURL = Self.fileURL(named: artworkFileName)
        guard FileManager.default.fileExists(atPath: artworkURL.path) else { return track }
        return track.withArtwork(artworkURL)
    }

    /// `track` with its online artwork back, for anything kept beyond this launch such as Recently
    /// Played: the app's container, and so a saved image's path, changes between installs.
    func withOnlineArtwork(_ track: Track) -> Track {
        guard track.artworkURL?.isFileURL == true, let saved = song(forVideoID: track.id)?.track else { return track }
        return track.withArtwork(saved.artworkURL, large: saved.largeArtworkURL)
    }

    /// The lyrics saved with a downloaded song, if it has any.
    func savedLyrics(forVideoID videoID: String) -> Lyrics? {
        guard downloadedVideoIDs.contains(videoID) else { return nil }
        return song(forVideoID: videoID)?.lyrics
    }

    // MARK: Downloading

    /// Queues the songs that aren't downloaded or on their way yet.
    func download(_ tracks: [Track]) {
        guard isEnabled else { return }
        for track in tracks where canDownload(track) {
            switch state(for: track) {
            case .none, .failed:
                activity[track.id] = .queued
                pending.append(track)
            case .queued, .downloading, .downloaded:
                continue
            }
        }
        startIfNeeded()
    }

    /// Takes a song off the queue before it starts downloading.
    func cancel(_ track: Track) {
        guard activity[track.id] == .queued else { return }
        pending.removeAll { $0.id == track.id }
        activity[track.id] = nil
    }

    private func startIfNeeded() {
        #if os(iOS)
        guard worker == nil, !pending.isEmpty else { return }
        worker = Task {
            while !pending.isEmpty, !Task.isCancelled {
                await save(pending.removeFirst())
            }
            // `removeAll` cancels this task and lets the next one start straight away.
            if !Task.isCancelled { worker = nil }
        }
        #endif
    }

    #if os(iOS)
    private func save(_ requested: Track) async {
        // Lets a download in progress finish when the app leaves the screen.
        let backgroundTask = UIApplication.shared.beginBackgroundTask(expirationHandler: nil)
        defer { UIApplication.shared.endBackgroundTask(backgroundTask) }
        let requestedID = requested.id
        activity[requestedID] = .downloading(0)
        var partialFile: URL?
        do {
            var track = requested
            if track.needsYouTubeMatch {
                guard let matchYouTubeVideo else { throw AppError.playback(.noYouTubeMatch) }
                track = try await matchYouTubeVideo(track)
            }
            guard PlayerBridge.isValidVideoID(track.id) else { throw AppError.playback(.invalidVideo) }
            if downloadedVideoIDs.contains(track.id) {
                // The same video, downloaded from another list.
                activity[requestedID] = nil
                return
            }

            try Self.makeFolder()
            let streamURL = try await AudioStreamResolver.audioStream(forVideoID: track.id)
            let audioFileName = Self.audioFileName(forVideoID: track.id)
            let partial = Self.fileURL(named: audioFileName + ".partial")
            partialFile = partial
            let bytes = try await AudioStreamResolver.fetch(streamURL, to: partial) { [weak self] fraction in
                Task { @MainActor in self?.updateProgress(fraction, for: requestedID) }
            }
            let audioURL = Self.fileURL(named: audioFileName)
            try? FileManager.default.removeItem(at: audioURL)
            try FileManager.default.moveItem(at: partial, to: audioURL)
            partialFile = nil

            let artworkFileName = await saveArtwork(for: track)
            let lyrics = await findLyrics?(track)
            try Task.checkCancellation()
            guard !downloadedVideoIDs.contains(track.id) else {
                activity[requestedID] = nil
                return
            }
            context.insert(DownloadedSong(
                track: track,
                audioFileName: audioFileName,
                artworkFileName: artworkFileName,
                bytes: bytes,
                lyrics: lyrics
            ))
            try context.save()
            reloadIndex()
            activity[requestedID] = nil
        } catch {
            if let partialFile { try? FileManager.default.removeItem(at: partialFile) }
            if error.isCancellation {
                activity[requestedID] = nil
            } else {
                activity[requestedID] = .failed(AppError(error))
                if failure == nil { failure = AppError(error) }
            }
        }
    }

    private func updateProgress(_ fraction: Double, for trackID: Track.ID) {
        guard case .downloading = activity[trackID] else { return }
        activity[trackID] = .downloading(fraction)
    }

    /// Saves the song's cover beside it; a song without one still downloads.
    private func saveArtwork(for track: Track) async -> String? {
        guard let url = track.largeArtworkURL ?? track.artworkURL,
              let (data, response) = try? await URLSession.shared.data(from: url),
              let http = response as? HTTPURLResponse, HTTPStatus.success.contains(http.statusCode)
        else { return nil }
        let name = "\(track.id).\(DownloadPolicy.artworkExtension)"
        do {
            try data.write(to: Self.fileURL(named: name), options: .atomic)
            return name
        } catch {
            return nil
        }
    }
    #endif

    // MARK: Removing

    func remove(_ track: Track) {
        guard let videoID = videoID(for: track) else { return }
        remove(videoIDs: [videoID])
    }

    func remove(_ tracks: [Track]) {
        remove(videoIDs: Set(tracks.compactMap(videoID(for:))))
    }

    /// Deletes every downloaded song and stops any downloads under way.
    func removeAll() {
        worker?.cancel()
        worker = nil
        pending.removeAll()
        activity = [:]
        failure = nil
        try? context.delete(model: DownloadedSong.self)
        try? context.save()
        try? FileManager.default.removeItem(at: Self.folder)
        reloadIndex()
    }

    private func remove(videoIDs: Set<String>) {
        guard !videoIDs.isEmpty else { return }
        let descriptor = FetchDescriptor<DownloadedSong>(predicate: #Predicate { videoIDs.contains($0.videoID) })
        for song in (try? context.fetch(descriptor)) ?? [] {
            try? FileManager.default.removeItem(at: Self.fileURL(named: song.audioFileName))
            if let artworkFileName = song.artworkFileName {
                try? FileManager.default.removeItem(at: Self.fileURL(named: artworkFileName))
            }
            context.delete(song)
        }
        try? context.save()
        reloadIndex()
    }

    // MARK: Index

    private func videoID(for track: Track) -> String? {
        guard track.needsYouTubeMatch else { return track.id }
        return track.catalogSongID.flatMap { videoIDsByCatalogID[$0] }
    }

    private func song(forVideoID videoID: String) -> DownloadedSong? {
        var descriptor = FetchDescriptor<DownloadedSong>(predicate: #Predicate { $0.videoID == videoID })
        descriptor.fetchLimit = 1
        return try? context.fetch(descriptor).first
    }

    private func reloadIndex() {
        let songs = (try? context.fetch(FetchDescriptor<DownloadedSong>())) ?? []
        downloadedVideoIDs = Set(songs.map(\.videoID))
        videoIDsByCatalogID = Dictionary(
            songs.compactMap { song in song.appleCatalogID.map { ($0, song.videoID) } },
            uniquingKeysWith: { first, _ in first }
        )
        totalBytes = songs.reduce(0) { $0 + $1.bytes }
    }

    // MARK: Files

    private static var folder: URL {
        URL.applicationSupportDirectory.appending(path: DownloadPolicy.folderName, directoryHint: .isDirectory)
    }

    private static func fileURL(named name: String) -> URL {
        folder.appending(path: name, directoryHint: .notDirectory)
    }

    private static func audioFileName(forVideoID videoID: String) -> String {
        "\(videoID).\(DownloadPolicy.audioExtension)"
    }

    /// Songs can be downloaded again, so they stay out of backups.
    private static func makeFolder() throws {
        var folder = folder
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        try folder.setResourceValues(values)
    }
}

private extension Track {
    /// The same song with other artwork.
    func withArtwork(_ url: URL?, large largeURL: URL? = nil) -> Track {
        var track = Track(
            id: id,
            title: title,
            artist: artist,
            artworkURL: url,
            largeArtworkURL: largeURL ?? url,
            duration: duration,
            source: source,
            albumTitle: albumTitle,
            releaseYear: releaseYear
        )
        track.appleCatalogID = appleCatalogID
        track.needsYouTubeMatch = needsYouTubeMatch
        track.videoKind = videoKind
        return track
    }
}
