// iPhone and iPad only: the Mac app doesn't link YouTubeKit.
#if os(iOS)
import Foundation
import YouTubeKit

/// Finds the audio of a YouTube video and saves it to a file, for the experimental Downloads.
///
/// Unofficial and for personal use only: YouTube's API has no downloads, so YouTubeKit reads
/// the stream addresses YouTube's own apps use, on this device. Its remote mode, which asks the
/// package author's server instead, is never used, so video IDs never leave for a third party.
nonisolated enum AudioStreamResolver {
    /// The best audio-only stream AVPlayer can play (AAC in an .m4a), ready to request.
    /// Extraction runs JavaScript, so it stays off the main actor.
    @concurrent static func audioStream(forVideoID videoID: String) async throws -> URL {
        let streams: [YouTubeKit.Stream]
        do {
            streams = try await YouTube(videoID: videoID, methods: [.local]).streams
        } catch let error as YouTubeKitError {
            throw AppError.download(message(for: error))
        } catch {
            if error.isCancellation { throw error }
            if let urlError = error as? URLError { throw AppError(urlError) }
            throw AppError.download(extractionFailedMessage)
        }
        let candidates = streams.filter { !$0.includesVideoTrack && $0.includesAudioTrack && $0.isNativelyPlayable }
        // M4A first: AVPlayer reads it everywhere, while other natively playable audio may need a newer system.
        guard let stream = candidates.max(by: { rank($0) < rank($1) }) else {
            throw AppError.download(String(localized: "YouTube didn't offer audio for this song that the iPhone can play."))
        }
        try await stream.waitUntilAvailable()
        return stream.url
    }

    private static func rank(_ stream: YouTubeKit.Stream) -> (Int, Int) {
        (stream.fileExtension == .m4a ? 1 : 0, stream.bitrate ?? stream.averageBitrate ?? 0)
    }

    private static func message(for error: YouTubeKitError) -> String {
        switch error {
        case .videoUnavailable, .recordingUnavailable:
            String(localized: "This video was removed or made private.")
        case .videoPrivate:
            String(localized: "This video is private.")
        case .videoAgeRestricted:
            String(localized: "Age-restricted videos can't be downloaded.")
        case .membersOnly:
            String(localized: "This video is for channel members only.")
        case .videoRegionBlocked:
            String(localized: "This video isn't available in your region.")
        case .liveStreamError:
            String(localized: "Live streams can't be downloaded.")
        case .maxRetriesExceeded, .htmlParseError, .extractError, .regexMatchError:
            extractionFailedMessage
        }
    }

    private static var extractionFailedMessage: String {
        String(localized: "Cadence couldn't read this song's audio from YouTube. YouTube may have changed how it serves songs; an update to Cadence fixes that.")
    }

    // MARK: Saving

    /// Fetches `url` into `destination` in `DownloadPolicy.chunkSize` pieces and returns its size
    /// in bytes. `progress` gets the fraction done after each piece. Runs off the main actor,
    /// which would otherwise write each piece to disk.
    @concurrent static func fetch(
        _ url: URL,
        to destination: URL,
        session: URLSession = .shared,
        progress: @escaping @Sendable (Double) -> Void
    ) async throws -> Int64 {
        let fileManager = FileManager.default
        try? fileManager.removeItem(at: destination)
        guard fileManager.createFile(atPath: destination.path, contents: nil) else {
            throw AppError.download(String(localized: "Cadence couldn't save the song on this device."))
        }
        let handle = try FileHandle(forWritingTo: destination)
        defer { try? handle.close() }

        var received: Int64 = 0
        var total: Int64?
        while true {
            try Task.checkCancellation()
            var request = URLRequest(url: url)
            request.setValue("bytes=\(received)-\(received + DownloadPolicy.chunkSize - 1)", forHTTPHeaderField: "Range")
            let (data, response) = try await session.data(for: request)
            guard let http = response as? HTTPURLResponse, HTTPStatus.success.contains(http.statusCode) else {
                throw AppError.download(extractionFailedMessage)
            }
            try handle.write(contentsOf: data)
            received += Int64(data.count)
            // 206 carries "bytes 0-1023/52341"; a server that ignores Range sends it all with 200.
            if total == nil {
                total = http.statusCode == HTTPStatus.partialContent
                    ? totalLength(fromContentRange: http.value(forHTTPHeaderField: "Content-Range"))
                    : received
            }
            if data.isEmpty { break }
            if let total {
                progress(min(Double(received) / Double(total), 1))
                if received >= total { break }
            } else if data.count < DownloadPolicy.chunkSize {
                // No total given: a short piece is the last one.
                break
            }
        }

        guard received > 0 else {
            throw AppError.download(extractionFailedMessage)
        }
        return received
    }

    private static func totalLength(fromContentRange header: String?) -> Int64? {
        header?.split(separator: "/").last.flatMap { Int64($0) }
    }
}
#endif
